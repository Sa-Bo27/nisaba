using ChangeIntelligence.Application.Digests;
using ChangeIntelligence.Application.Maintenance;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Application.ReadModels;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Digests;
using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Domain.Rules;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace ChangeIntelligence.Infrastructure.Persistence.Tests;

public sealed class RetentionStorageTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly string Alpha = Path.Combine(Path.GetTempPath(), "repos", "ret-alpha");
    private static readonly string Beta = Path.Combine(Path.GetTempPath(), "repos", "ret-beta");

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ci-tests", "retention-" + Guid.NewGuid().ToString("N"));
    private SqliteChangeStore _store = null!;

    private string DatabasePath => Path.Combine(_directory, "changes.db");

    public async Task InitializeAsync() => _store = await SqliteChangeStore.OpenAsync(DatabasePath);

    public Task DisposeAsync()
    {
        SqliteChangeStore.ReleaseAllConnections();
        Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }

    private static ChangeEvent Modified(string repo, DateTimeOffset at, string file = "a.txt", string summary = "Modifié") =>
        new(repo, at, EventType.FileModified, summary, null, "Modified", file);

    private static RuleAlert Alert(string repo, DateTimeOffset at, string file) =>
        new(repo, at, RuleCodes.SensitiveFile, AlertSeverity.Critical, file,
            new Dictionary<string, string> { ["file"] = file, ["change"] = "FileModified", ["pattern"] = file }, 0);

    private static RepositorySnapshot Snapshot(string repo, DateTimeOffset at) => new()
    {
        RepositoryPath = repo,
        CapturedAtUtc = at,
        Branch = "main",
        HeadCommit = "abc",
        Entries = [],
    };

    private async Task<IReadOnlyList<AlertRecord>> AlertsAsync() => (await _store.GetAlertPageAsync(new AlertQuery(), CancellationToken.None)).Items;

    private async Task<long> CountAsync(string table)
    {
        return (await _store.GetTableSizesAsync(CancellationToken.None)).Single(t => t.Table == table).Rows;
    }

    [Fact]
    public async Task Events_OlderThanLimit_ArePruned_ExceptThoseOfOpenAlerts()
    {
        var old = Now.AddDays(-400);
        await _store.SaveObservationAsync(Alpha, null, [Modified(Alpha, old)], CancellationToken.None);
        await _store.SaveObservationAsync(Alpha, null, [Modified(Alpha, old, ".env")], CancellationToken.None, [Alert(Alpha, old, ".env")]);
        await _store.SaveObservationAsync(Alpha, null, [Modified(Alpha, old, "id_rsa")], CancellationToken.None, [Alert(Alpha, old, "id_rsa")]);
        await _store.SaveObservationAsync(Alpha, null, [Modified(Alpha, Now.AddDays(-10))], CancellationToken.None);

        var acknowledged = (await AlertsAsync()).Single(a => a.Key == "id_rsa");
        await _store.AcknowledgeAlertAsync(acknowledged.Id, old, CancellationToken.None);

        Assert.Equal(2, await _store.PruneEventsAsync(Now.AddDays(-365), batchSize: 1, CancellationToken.None));

        var events = (await _store.GetEventPageAsync(new EventQuery(), CancellationToken.None)).Items;
        Assert.Equal([".env", "a.txt"], events.Select(e => e.FilePath).Order());
        // L'alerte acquittée reste, sans son événement (clé étrangère ON DELETE SET NULL).
        Assert.Null((await AlertsAsync()).Single(a => a.Key == "id_rsa").EventId);
        Assert.NotNull((await AlertsAsync()).Single(a => a.Key == ".env").EventId);
    }

    [Fact]
    public async Task Snapshots_KeepTheLatestOfEachRepository_EvenWhenOld()
    {
        for (var i = 0; i < 5; i++)
        {
            await _store.SaveObservationAsync(Alpha, Snapshot(Alpha, Now.AddDays(-100 + i)), [], CancellationToken.None);
        }

        await _store.SaveObservationAsync(Beta, Snapshot(Beta, Now.AddDays(-200)), [], CancellationToken.None);
        await _store.SaveObservationAsync(Beta, Snapshot(Beta, Now.AddDays(-1)), [], CancellationToken.None);

        Assert.Equal(5, await _store.PruneSnapshotsAsync(Now.AddDays(-30), batchSize: 2, CancellationToken.None));

        var latest = await _store.LoadLatestSnapshotsAsync(CancellationToken.None);
        Assert.Equal(Now.AddDays(-96), latest[Alpha].CapturedAtUtc);
        Assert.Equal(Now.AddDays(-1), latest[Beta].CapturedAtUtc);
        Assert.Equal(2, await CountAsync("RepositorySnapshot"));
    }

    [Fact]
    public async Task AcknowledgedAlerts_ArePruned_OpenOnesNever()
    {
        var old = Now.AddDays(-400);
        await _store.SaveObservationAsync(Alpha, null, [Modified(Alpha, old, ".env")], CancellationToken.None, [Alert(Alpha, old, ".env")]);
        await _store.SaveObservationAsync(Alpha, null, [Modified(Alpha, old, "id_rsa")], CancellationToken.None, [Alert(Alpha, old, "id_rsa")]);
        await _store.SaveObservationAsync(Alpha, null, [Modified(Alpha, old, "key.pem")], CancellationToken.None, [Alert(Alpha, old, "key.pem")]);
        var alerts = await AlertsAsync();
        await _store.AcknowledgeAlertAsync(alerts.Single(a => a.Key == "id_rsa").Id, Now.AddDays(-200), CancellationToken.None);
        await _store.AcknowledgeAlertAsync(alerts.Single(a => a.Key == "key.pem").Id, Now.AddDays(-5), CancellationToken.None);

        Assert.Equal(1, await _store.PruneAcknowledgedAlertsAsync(Now.AddDays(-180), 100, CancellationToken.None));
        Assert.Equal([".env", "key.pem"], (await AlertsAsync()).Select(a => a.Key).Order());
    }

    [Fact]
    public async Task Vacuum_IsConvertedOnce_AndPurgedSpaceIsGivenBack()
    {
        Assert.True(await _store.EnsureIncrementalVacuumAsync(CancellationToken.None));
        Assert.False(await _store.EnsureIncrementalVacuumAsync(CancellationToken.None));

        var filler = new string('x', 2_000);
        await _store.SaveObservationAsync(Alpha, null,
            [.. Enumerable.Range(0, 2_000).Select(i => Modified(Alpha, Now.AddDays(-400).AddSeconds(i), $"f{i}.txt", filler))], CancellationToken.None);
        await _store.ReclaimSpaceAsync(CancellationToken.None);
        var before = new FileInfo(DatabasePath).Length;

        Assert.Equal(2_000, await _store.PruneEventsAsync(Now.AddDays(-365), 500, CancellationToken.None));
        await _store.ReclaimSpaceAsync(CancellationToken.None);

        Assert.True(new FileInfo(DatabasePath).Length < before / 2, $"{new FileInfo(DatabasePath).Length} octets, avant {before}");
    }

    [Fact]
    public async Task Service_AppliesThePolicyToEveryKindOfData()
    {
        var old = Now.AddDays(-400);
        await _store.SaveRepositoriesAsync([new RepositoryIdentity(Alpha, "ret-alpha")], old, CancellationToken.None);
        await _store.SaveObservationAsync(Alpha, Snapshot(Alpha, old), [Modified(Alpha, old)], CancellationToken.None);
        await _store.SaveObservationAsync(Alpha, Snapshot(Alpha, Now), [], CancellationToken.None);
        await _store.SaveRunAsync(new AgentRun(old, old.AddSeconds(1), AgentRunStatus.Succeeded, 1, 0, 0), CancellationToken.None);
        var session = await _store.StartSessionAsync("0.5.0", old, CancellationToken.None);
        await _store.EndSessionAsync(session, old, CancellationToken.None);
        var repositoryId = (await _store.GetRepositoriesAsync(CancellationToken.None)).Single().Id;
        await _store.SaveDigestAsync(new DigestRecord(
            0, old, new DigestPeriod(old.AddDays(-7), old), [repositoryId], DigestLanguage.Fr, "m", false, "h", 1,
            DigestStatus.Draft, new DigestDraft("Objet", "Synthèse", []), null, 1), CancellationToken.None);

        var service = new RetentionService(_store, _store, _store, _store, RetentionPolicy.Default, new FixedTime(Now), NullLogger<RetentionService>.Instance);
        var result = await service.RunAsync(CancellationToken.None);

        Assert.False(result.Failed);
        Assert.Equal(
            new Dictionary<string, int> { ["events"] = 1, ["snapshots"] = 1, ["alerts"] = 0, ["runs"] = 1, ["digests"] = 1, ["reliability"] = 1 },
            result.Deleted);
        Assert.Same(result, service.LastResult);
        Assert.Equal(1, await CountAsync("RepositorySnapshot"));
        Assert.Equal(0, await CountAsync("Digest"));
    }

    [Fact]
    public async Task Service_KeepsGoing_WhenOnePurgeFails()
    {
        // Table supprimée : la purge des événements échoue, les autres s'appliquent quand même.
        await using (var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE StorageSample;";
            await command.ExecuteNonQueryAsync();
        }

        await _store.SaveRunAsync(new AgentRun(Now.AddDays(-60), Now.AddDays(-60), AgentRunStatus.Succeeded, 1, 0, 0), CancellationToken.None);
        var service = new RetentionService(_store, _store, _store, _store, RetentionPolicy.Default, new FixedTime(Now), NullLogger<RetentionService>.Instance);

        var result = await service.RunAsync(CancellationToken.None);

        Assert.True(result.Failed);
        Assert.Equal(1, result.Deleted["runs"]);
        Assert.Equal(0, result.Deleted["reliability"]);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
