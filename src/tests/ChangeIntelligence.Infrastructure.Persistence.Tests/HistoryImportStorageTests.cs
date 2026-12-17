using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Repositories;

namespace ChangeIntelligence.Infrastructure.Persistence.Tests;

public sealed class HistoryImportStorageTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly string Alpha = Path.Combine(Path.GetTempPath(), "repos", "hist-alpha");
    private static readonly string Beta = Path.Combine(Path.GetTempPath(), "repos", "hist-beta");

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ci-tests", "history-" + Guid.NewGuid().ToString("N"));
    private SqliteChangeStore _store = null!;

    public async Task InitializeAsync() => _store = await SqliteChangeStore.OpenAsync(Path.Combine(_directory, "changes.db"));

    public Task DisposeAsync()
    {
        SqliteChangeStore.ReleaseAllConnections();
        Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }

    private static ChangeEvent CommitEvent(string repo, DateTimeOffset at, params string[] shas) =>
        new(repo, at, EventType.NewCommit, "HEAD", null, shas[0],
            Commits: new CommitLog([.. shas.Select(s => new CommitInfo(s, "Alice", at, "Travail"))], false));

    [Fact]
    public async Task DiscoveredRepositories_AwaitImport_UntilMarked()
    {
        await _store.SaveRepositoriesAsync([new RepositoryIdentity(Alpha, "alpha"), new RepositoryIdentity(Beta, "beta")], Now, CancellationToken.None);

        Assert.Equal([Alpha, Beta], await _store.GetRepositoriesAwaitingHistoryImportAsync(CancellationToken.None));

        await _store.MarkHistoryImportedAsync(Alpha, Now, CancellationToken.None);

        Assert.Equal([Beta], await _store.GetRepositoriesAwaitingHistoryImportAsync(CancellationToken.None));
    }

    [Fact]
    public async Task KnownCommits_ComeFromTheRepositoryCommitEvents_SinceTheDate()
    {
        await _store.SaveObservationAsync(Alpha, null, [CommitEvent(Alpha, Now.AddDays(-200), "old1")], CancellationToken.None);
        await _store.SaveObservationAsync(Alpha, null, [CommitEvent(Alpha, Now.AddDays(-5), "aaa1", "aaa2")], CancellationToken.None);
        await _store.SaveObservationAsync(Beta, null, [CommitEvent(Beta, Now.AddDays(-1), "bbb1")], CancellationToken.None);

        var known = await _store.GetKnownCommitShasAsync(Alpha, Now.AddDays(-90), CancellationToken.None);

        Assert.Equal(["aaa1", "aaa2"], known.Order(StringComparer.Ordinal));
    }
}
