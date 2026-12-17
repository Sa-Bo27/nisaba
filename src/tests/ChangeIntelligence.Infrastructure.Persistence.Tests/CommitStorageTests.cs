using ChangeIntelligence.Application.ReadModels;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Repositories;
using Microsoft.Data.Sqlite;

namespace ChangeIntelligence.Infrastructure.Persistence.Tests;

public sealed class CommitStorageTests : IAsyncLifetime
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 30, 9, 0, 0, TimeSpan.Zero);
    private static readonly string Repo = Path.Combine(Path.GetTempPath(), "repos", "alpha");

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ci-tests", "commits-" + Guid.NewGuid().ToString("N"));
    private SqliteChangeStore _store = null!;

    private string DatabasePath => Path.Combine(_directory, "changes.db");

    private static readonly CommitLog Log = new(
        [
            new CommitInfo("b2", "Zoé Dupré", T0, "Ajoute l'ingestion des sources\n\nDétail : café, « guillemets », 100%_fait."),
            new CommitInfo("b1", "Bob", T0.AddMinutes(-5), "Corrige le build"),
        ],
        Truncated: true);

    public async Task InitializeAsync() => _store = await SqliteChangeStore.OpenAsync(DatabasePath);

    public Task DisposeAsync()
    {
        SqliteChangeStore.ReleaseAllConnections();
        Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }

    private Task SaveCommitEvent() => _store.SaveObservationAsync(Repo, null,
        [new ChangeEvent(Repo, T0, EventType.NewCommit, "HEAD : a → b2", "a", "b2", Commits: Log)], CancellationToken.None);

    [Fact]
    public async Task Commits_RoundTrip_ThroughBothReadPaths()
    {
        await SaveCommitEvent();

        var recent = Assert.Single(await _store.GetRecentEventsAsync(10, CancellationToken.None));
        var page = Assert.Single((await _store.GetEventPageAsync(new EventQuery(), CancellationToken.None)).Items);

        foreach (var commits in new[] { recent.Commits, page.Commits })
        {
            Assert.NotNull(commits);
            Assert.True(commits.Truncated);
            Assert.Equal(Log.Commits, commits.Commits);
        }
    }

    [Fact]
    public async Task OtherEvents_HaveNoCommits()
    {
        await _store.SaveObservationAsync(Repo, null, [new ChangeEvent(Repo, T0, EventType.FileModified, "Modifié : a.cs", FilePath: "a.cs")], CancellationToken.None);

        Assert.Null(Assert.Single(await _store.GetRecentEventsAsync(10, CancellationToken.None)).Commits);
    }

    [Theory]
    [InlineData("café")]
    [InlineData("Zoé")]
    [InlineData("ingestion")]
    [InlineData("100%_fait")]
    public async Task Search_FindsCommitMessagesAndAuthors_WithAccents(string term)
    {
        await SaveCommitEvent();

        var page = await _store.GetEventPageAsync(new EventQuery(Search: term), CancellationToken.None);

        Assert.Single(page.Items);
    }

    [Fact]
    public async Task ExistingVersion1Database_IsUpgraded_AndKeepsItsHistory()
    {
        await _store.SaveObservationAsync(Repo, null, [new ChangeEvent(Repo, T0, EventType.FirstObserved, "Première observation")], CancellationToken.None);
        SqliteChangeStore.ReleaseAllConnections();

        // Ramène la base à l'état d'un agent v0.1.0 : sans la colonne des commits, schéma v1.
        await using (var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            // Tout ce que les migrations 002 à 008 ont ajouté disparaît : la base redevient une v1.
            command.CommandText = """
                ALTER TABLE Repository DROP COLUMN HistoryImportedAtUtc;
                DROP TABLE StorageSample;
                DROP TABLE RepositoryHealthHour;
                DROP TABLE AgentSession;
                DROP TABLE DigestJob;
                DROP TABLE RecipientRepository;
                DROP TABLE Recipient;
                DROP TABLE DigestStep;
                DROP TABLE Digest;
                ALTER TABLE RepositorySnapshot DROP COLUMN RiskJson;
                ALTER TABLE ChangeEvent DROP COLUMN RiskJson;
                DROP TABLE Alert;
                ALTER TABLE ChangeEvent DROP COLUMN CommitsJson;
                PRAGMA user_version = 1;
                """;
            await command.ExecuteNonQueryAsync();
        }

        var upgraded = await SqliteChangeStore.OpenAsync(DatabasePath);
        await upgraded.SaveObservationAsync(Repo, null,
            [new ChangeEvent(Repo, T0.AddMinutes(1), EventType.NewCommit, "HEAD", "a", "b2", Commits: Log)], CancellationToken.None);

        Assert.Equal(SqliteChangeStore.LatestSchemaVersion, (await upgraded.GetStatisticsAsync(CancellationToken.None)).SchemaVersion);
        var events = await upgraded.GetRecentEventsAsync(10, CancellationToken.None);
        Assert.Equal([EventType.NewCommit, EventType.FirstObserved], events.Select(e => e.Type));
        Assert.Null(events[1].Commits);
    }
}
