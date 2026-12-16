using ChangeIntelligence.Application.ReadModels;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Repositories;

namespace ChangeIntelligence.Infrastructure.Persistence.Tests;

public sealed class SqliteQueriesTests : IAsyncLifetime
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 29, 8, 0, 0, TimeSpan.Zero);
    private static readonly string Alpha = Path.Combine(Path.GetTempPath(), "repos", "alpha");
    private static readonly string Beta = Path.Combine(Path.GetTempPath(), "repos", "Beta");
    private static readonly string Empty = Path.Combine(Path.GetTempPath(), "repos", "empty");

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ci-tests", "queries-" + Guid.NewGuid().ToString("N"));
    private SqliteChangeStore _store = null!;

    public async Task InitializeAsync()
    {
        _store = await SqliteChangeStore.OpenAsync(Path.Combine(_directory, "changes.db"));
        await _store.SaveRepositoriesAsync(
            [new RepositoryIdentity(Alpha, "alpha"), new RepositoryIdentity(Beta, "Beta"), new RepositoryIdentity(Empty, "empty")],
            T0, CancellationToken.None);

        await Observe(Alpha, T0, "main", "a1", [], new ChangeEvent(Alpha, T0, EventType.FirstObserved, "Première observation"));
        await Observe(Alpha, T0.AddMinutes(1), "main", "a1",
            [new StatusEntry("src/app.cs", FileChangeKind.Modified, Fingerprint: new FileFingerprint(10, T0)), new StatusEntry("notes/", FileChangeKind.Untracked)],
            new ChangeEvent(Alpha, T0.AddMinutes(1), EventType.FileModified, "Modifié : src/app.cs", null, "Modified", "src/app.cs"),
            new ChangeEvent(Alpha, T0.AddMinutes(1), EventType.FileUntracked, "Non suivi : notes/", null, "Untracked", "notes/"));
        await Observe(Beta, T0.AddMinutes(2), null, "b2", [], new ChangeEvent(Beta, T0.AddMinutes(2), EventType.FirstObserved, "Première observation"));
        await Observe(Beta, T0.AddMinutes(3), null, "b3", [],
            new ChangeEvent(Beta, T0.AddMinutes(3), EventType.NewCommit, "HEAD : b2 → b3 (100% fix_bug)", "b2", "b3"));
    }

    public Task DisposeAsync()
    {
        SqliteChangeStore.ReleaseAllConnections();
        Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }

    private Task Observe(string repo, DateTimeOffset at, string? branch, string head, StatusEntry[] entries, params ChangeEvent[] events) =>
        _store.SaveObservationAsync(repo, new RepositorySnapshot
        {
            RepositoryPath = repo,
            CapturedAtUtc = at,
            Branch = branch,
            HeadCommit = head,
            Entries = entries,
        }, events, CancellationToken.None);

    private async Task<long> IdOf(string displayName) =>
        (await _store.GetRepositoriesAsync(CancellationToken.None)).Single(r => r.DisplayName == displayName).Id;

    [Fact]
    public async Task Repositories_ShowLatestStateAndActivity_SortedByName()
    {
        var repositories = await _store.GetRepositoriesAsync(CancellationToken.None);

        Assert.Equal(["alpha", "Beta", "empty"], repositories.Select(r => r.DisplayName));

        var alpha = repositories[0];
        Assert.Equal(("main", "a1", false, 2), (alpha.Branch, alpha.HeadCommit, alpha.IsDetached, alpha.PendingChanges));
        Assert.Equal(3, alpha.EventCount);
        Assert.Equal(T0.AddMinutes(1), alpha.LastEventUtc);
        Assert.Equal(T0.AddMinutes(1), alpha.LastSnapshotUtc);

        var beta = repositories[1];
        Assert.True(beta.IsDetached);
        Assert.Equal(EventType.NewCommit, beta.LastEventType);
        Assert.Equal(0, beta.PendingChanges);
    }

    [Fact]
    public async Task RepositoryWithoutHistory_HasEmptyState()
    {
        var empty = (await _store.GetRepositoriesAsync(CancellationToken.None)).Single(r => r.DisplayName == "empty");

        Assert.Equal((null, null, 0, 0L, null), (empty.LastSnapshotUtc, empty.Branch, empty.PendingChanges, empty.EventCount, empty.LastEventType));
    }

    [Fact]
    public async Task RepositoryDetail_ContainsCurrentEntries_OrNullWhenUnknown()
    {
        var detail = await _store.GetRepositoryAsync(await IdOf("alpha"), CancellationToken.None);

        Assert.NotNull(detail);
        Assert.Equal(["notes/", "src/app.cs"], detail.Entries.Select(e => e.Path));
        Assert.Equal(new FileFingerprint(10, T0), detail.Entries[1].Fingerprint);
        Assert.Null(await _store.GetRepositoryAsync(9999, CancellationToken.None));
    }

    [Fact]
    public async Task Events_AreNewestFirst_WithRepositoryInformation()
    {
        var page = await _store.GetEventPageAsync(new EventQuery(), CancellationToken.None);

        Assert.Equal(5, page.Items.Count);
        Assert.Null(page.NextBefore);
        Assert.Equal(EventType.NewCommit, page.Items[0].Type);
        Assert.Equal("Beta", page.Items[0].RepositoryName);
        Assert.True(page.Items.Zip(page.Items.Skip(1)).All(p => p.First.Id > p.Second.Id));
    }

    [Fact]
    public async Task Events_PaginateWithCursor_WithoutGapsOrDuplicates()
    {
        var first = await _store.GetEventPageAsync(new EventQuery(Limit: 2), CancellationToken.None);
        var second = await _store.GetEventPageAsync(new EventQuery(Limit: 2, Before: first.NextBefore), CancellationToken.None);
        var third = await _store.GetEventPageAsync(new EventQuery(Limit: 2, Before: second.NextBefore), CancellationToken.None);

        var all = first.Items.Concat(second.Items).Concat(third.Items).Select(e => e.Id).ToList();
        Assert.Equal(5, all.Distinct().Count());
        Assert.NotNull(first.NextBefore);
        Assert.Null(third.NextBefore);
    }

    [Fact]
    public async Task Events_FilterByRepositoryTypeAndPeriod()
    {
        var alphaId = await IdOf("alpha");

        var byRepository = await _store.GetEventPageAsync(new EventQuery(RepositoryId: alphaId), CancellationToken.None);
        var byTypes = await _store.GetEventPageAsync(new EventQuery(Types: [EventType.FileModified, EventType.NewCommit]), CancellationToken.None);
        var byPeriod = await _store.GetEventPageAsync(new EventQuery(SinceUtc: T0.AddMinutes(1), UntilUtc: T0.AddMinutes(3)), CancellationToken.None);

        Assert.Equal(3, byRepository.Items.Count);
        Assert.All(byRepository.Items, e => Assert.Equal(alphaId, e.RepositoryId));
        Assert.Equal([EventType.NewCommit, EventType.FileModified], byTypes.Items.Select(e => e.Type));
        Assert.Equal(3, byPeriod.Items.Count);
    }

    [Theory]
    [InlineData("app.cs", 1)]
    [InlineData("APP.CS", 1)]
    [InlineData("100%", 1)]
    [InlineData("fix_bug", 1)]
    [InlineData("%", 1)]
    [InlineData("_", 1)]
    [InlineData("introuvable", 0)]
    public async Task Events_SearchSummaryAndPath_WithLiteralWildcards(string search, int expected)
    {
        var page = await _store.GetEventPageAsync(new EventQuery(Search: search), CancellationToken.None);

        Assert.Equal(expected, page.Items.Count);
    }

    [Fact]
    public async Task Events_PageSizeIsBounded()
    {
        var page = await _store.GetEventPageAsync(new EventQuery(Limit: 0), CancellationToken.None);

        Assert.Single(page.Items);
    }
}
