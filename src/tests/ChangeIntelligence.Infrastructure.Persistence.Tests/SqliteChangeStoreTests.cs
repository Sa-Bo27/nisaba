using ChangeIntelligence.Application.ReadModels;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Domain.Repositories;
using Microsoft.Data.Sqlite;

namespace ChangeIntelligence.Infrastructure.Persistence.Tests;

public sealed class SqliteChangeStoreTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 22, 8, 0, 0, 123, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ci-tests", "db-" + Guid.NewGuid().ToString("N"));

    private string DatabasePath => Path.Combine(_directory, "data", "changes.db");

    private static readonly string RepoA = Path.Combine(Path.GetTempPath(), "repos", "alpha");
    private static readonly string RepoB = Path.Combine(Path.GetTempPath(), "repos", "beta");

    public void Dispose()
    {
        // Sous Windows, le fichier reste verrouillé tant que des connexions sont dans le pool.
        SqliteChangeStore.ReleaseAllConnections();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private Task<SqliteChangeStore> Open() => SqliteChangeStore.OpenAsync(DatabasePath);

    private static RepositorySnapshot Snapshot(string repo, DateTimeOffset at, string? head = "aaaa", params StatusEntry[] entries) => new()
    {
        RepositoryPath = repo,
        CapturedAtUtc = at,
        Branch = "main",
        HeadCommit = head,
        Entries = entries,
    };

    [Fact]
    public async Task Open_CreatesDatabaseWithLatestSchema_AndIsIdempotent()
    {
        var store = await Open();
        var reopened = await Open();

        Assert.True(File.Exists(DatabasePath));
        var stats = await reopened.GetStatisticsAsync(CancellationToken.None);
        Assert.Equal(SqliteChangeStore.LatestSchemaVersion, stats.SchemaVersion);
        Assert.Equal(new StoreStatistics(SqliteChangeStore.LatestSchemaVersion, 0, 0, 0, 0), await store.GetStatisticsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Open_UsesWriteAheadLogging()
    {
        await Open();

        await using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode;";
        Assert.Equal("wal", (string?)await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Open_RejectsDatabaseFromNewerAgent()
    {
        await Open();
        await using (var connection = new SqliteConnection($"Data Source={DatabasePath}"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 99;";
            await command.ExecuteNonQueryAsync();
        }

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(Open);
        Assert.Contains("plus récente", ex.Message);
    }

    [Fact]
    public async Task SaveRepositories_UpsertsWithoutDuplicates_KeepingFirstSeen()
    {
        var store = await Open();
        await store.SaveRepositoriesAsync([new RepositoryIdentity(RepoA, "alpha")], T0, CancellationToken.None);
        await store.SaveRepositoriesAsync([new RepositoryIdentity(RepoA, "alpha"), new RepositoryIdentity(RepoB, "beta")], T0.AddHours(1), CancellationToken.None);

        Assert.Equal(2, (await store.GetStatisticsAsync(CancellationToken.None)).Repositories);

        await using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT FirstSeenUtc, LastSeenUtc FROM Repository WHERE Path = $p;";
        command.Parameters.AddWithValue("$p", RepoA);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal("2026-10-22T08:00:00.1230000Z", reader.GetString(0));
        Assert.Equal("2026-10-22T09:00:00.1230000Z", reader.GetString(1));
    }

    [Fact]
    public async Task Snapshot_RoundTripsExactly_IncludingEntriesAndFingerprints()
    {
        var store = await Open();
        var original = Snapshot(RepoA, T0, entries:
        [
            new StatusEntry("src/é à.cs", FileChangeKind.Modified, Fingerprint: new FileFingerprint(42, new DateTimeOffset(2026, 10, 22, 7, 59, 58, TimeSpan.Zero).AddTicks(1234567))),
            new StatusEntry("new.cs", FileChangeKind.Renamed, "old.cs", new FileFingerprint(7, T0)),
            new StatusEntry("gone.cs", FileChangeKind.Deleted),
        ]);

        await store.SaveObservationAsync(RepoA, original, [], CancellationToken.None);
        var loaded = (await (await Open()).LoadLatestSnapshotsAsync(CancellationToken.None))[RepoA];

        Assert.Equal(original.CapturedAtUtc, loaded.CapturedAtUtc);
        Assert.Equal(original.Branch, loaded.Branch);
        Assert.Equal(original.HeadCommit, loaded.HeadCommit);
        Assert.Equal(original.Entries, loaded.Entries);
        Assert.Equal(original.StatusHash, loaded.StatusHash);
        // Aucun événement fantôme après rechargement : c'est ce qui garantit l'absence de doublons au redémarrage.
        Assert.Empty(SnapshotComparer.Compare(loaded, original with { CapturedAtUtc = T0.AddSeconds(20) }));
    }

    [Fact]
    public async Task LoadLatest_ReturnsMostRecentSnapshotPerRepository()
    {
        var store = await Open();
        await store.SaveObservationAsync(RepoA, Snapshot(RepoA, T0, head: "a1"), [], CancellationToken.None);
        await store.SaveObservationAsync(RepoB, Snapshot(RepoB, T0, head: "b1"), [], CancellationToken.None);
        await store.SaveObservationAsync(RepoA, Snapshot(RepoA, T0.AddMinutes(1), head: "a2"), [], CancellationToken.None);

        var latest = await store.LoadLatestSnapshotsAsync(CancellationToken.None);

        Assert.Equal(2, latest.Count);
        Assert.Equal("a2", latest[RepoA].HeadCommit);
        Assert.Equal("b1", latest[RepoB].HeadCommit);
    }

    [Fact]
    public async Task Events_ArePersistedWithAllFields_NewestFirst()
    {
        var store = await Open();
        var first = new ChangeEvent(RepoA, T0, EventType.FirstObserved, "Première observation", null, "aaaa");
        var second = new ChangeEvent(RepoA, T0.AddSeconds(20), EventType.FileRenamed, "Renommé", "old.cs", "new.cs", "new.cs");

        await store.SaveObservationAsync(RepoA, Snapshot(RepoA, T0), [first], CancellationToken.None);
        await store.SaveObservationAsync(RepoA, Snapshot(RepoA, T0.AddSeconds(20)), [second], CancellationToken.None);

        Assert.Equal([second, first], await store.GetRecentEventsAsync(10, CancellationToken.None));
    }

    [Fact]
    public async Task FailureEvent_WithoutSnapshot_CreatesRepositoryIfUnknown()
    {
        var store = await Open();
        var failure = new ChangeEvent(RepoB, T0, EventType.ProbeFailed, "Collecte impossible : timeout", AfterValue: "timeout");

        await store.SaveObservationAsync(RepoB, null, [failure], CancellationToken.None);

        var stats = await store.GetStatisticsAsync(CancellationToken.None);
        Assert.Equal((1L, 0L, 1L), (stats.Repositories, stats.Snapshots, stats.Events));
        Assert.Empty(await store.LoadLatestSnapshotsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Runs_ArePersisted_AndPrunedByDate()
    {
        var store = await Open();
        var old = new AgentRun(T0.AddDays(-40), T0.AddDays(-40).AddSeconds(1), AgentRunStatus.Succeeded, 3, 0, 0);
        var recent = new AgentRun(T0, T0.AddSeconds(2), AgentRunStatus.PartialFailure, 3, 1, 2, "beta: timeout");
        await store.SaveRunAsync(old, CancellationToken.None);
        await store.SaveRunAsync(recent, CancellationToken.None);

        var pruned = await store.PruneRunsAsync(T0.AddDays(-30), CancellationToken.None);

        Assert.Equal(1, pruned);
        Assert.Equal([recent], await store.GetRecentRunsAsync(10, CancellationToken.None));
    }

    [Fact]
    public async Task ConcurrentWrites_AreAllPersisted()
    {
        var store = await Open();
        var repos = Enumerable.Range(0, 8).Select(i => Path.Combine(Path.GetTempPath(), "repos", $"r{i}")).ToList();

        await Parallel.ForEachAsync(Enumerable.Range(0, 80), new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (i, ct) =>
        {
            var repo = repos[i % repos.Count];
            var at = T0.AddSeconds(i);
            await store.SaveObservationAsync(repo, Snapshot(repo, at, head: $"h{i}"),
                [new ChangeEvent(repo, at, EventType.NewCommit, $"commit {i}")], ct);
        });

        var stats = await store.GetStatisticsAsync(CancellationToken.None);
        Assert.Equal((8L, 80L, 80L), (stats.Repositories, stats.Snapshots, stats.Events));
    }

    [Fact]
    public async Task NothingToSave_DoesNotTouchDatabase()
    {
        var store = await Open();

        await store.SaveObservationAsync(RepoA, null, [], CancellationToken.None);

        Assert.Equal(0, (await store.GetStatisticsAsync(CancellationToken.None)).Repositories);
    }
}
