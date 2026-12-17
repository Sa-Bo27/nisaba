using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Application.Monitoring;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Infrastructure.Git.Execution;
using ChangeIntelligence.Infrastructure.Git.Readers;
using ChangeIntelligence.Infrastructure.Git.Tests;
using ChangeIntelligence.Infrastructure.Persistence;
using Microsoft.Extensions.Logging.Abstractions;

namespace ChangeIntelligence.Agent.Tests;

public sealed class HistoryImporterTests : IAsyncLifetime
{
    private readonly TempGitRepository _repo = TempGitRepository.Create();
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ci-tests", "import-" + Guid.NewGuid().ToString("N"));
    private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;
    private SqliteChangeStore _store = null!;

    public async Task InitializeAsync()
    {
        _store = await SqliteChangeStore.OpenAsync(Path.Combine(_directory, "changes.db"));
        await _store.SaveRepositoriesAsync([new RepositoryIdentity(_repo.Path, "repo")], _now, CancellationToken.None);
    }

    public Task DisposeAsync()
    {
        SqliteChangeStore.ReleaseAllConnections();
        TempGitRepository.DeleteDirectory(_directory);
        _repo.Dispose();
        return Task.CompletedTask;
    }

    private HistoryImporter Importer(HistoryImportSettings? settings = null)
    {
        var runner = new GitRunner("git", TimeSpan.FromSeconds(10));
        return new HistoryImporter(new CommitLogReader(runner), _store, _store, settings ?? HistoryImportSettings.Default,
            new AgentOptions().ToMonitoringSettings(), TimeProvider.System, NullLogger<HistoryImporter>.Instance, new ChangeSetReader(runner));
    }

    private string CommitAt(int daysAgo, string message, string file = "a.txt")
    {
        _repo.Write(file, Guid.NewGuid().ToString("N"));
        _repo.CommitAt(_now.AddDays(-daysAgo), message);
        return _repo.Head();
    }

    private async Task<IReadOnlyList<ChangeEvent>> CommitEvents() =>
        [.. (await _store.GetRecentEventsAsync(100, CancellationToken.None)).Where(e => e.Type == EventType.NewCommit).OrderBy(e => e.DetectedAtUtc)];

    [Fact]
    public async Task RecentCommits_AreImportedOnce_DatedAndAssessed_WithoutAlerts()
    {
        CommitAt(200, "Trop ancien");
        var older = CommitAt(10, "Corrige le calcul");
        _repo.Write(".github/workflows/ci.yml", "on: push");
        _repo.CommitAt(_now.AddDays(-2), "Ajoute la CI");
        var newer = _repo.Head();
        var importer = Importer();

        Assert.Equal(2, await importer.ImportNextAsync([_repo.Path], CancellationToken.None));

        var events = await CommitEvents();
        Assert.Equal([older, newer], events.Select(e => e.AfterValue));
        Assert.Equal(_now.AddDays(-10).ToUnixTimeSeconds(), events[0].DetectedAtUtc.ToUnixTimeSeconds());
        Assert.Equal(HistoryImport.SummaryPrefix + "Ajoute la CI", events[1].Summary);
        Assert.Contains(events[1].Risk!.ImpactedFiles, f => f.Path == ".github/workflows/ci.yml" && f.Categories.Contains("ci"));
        Assert.Equal(0, (await _store.GetAlertSummaryAsync(CancellationToken.None)).Open);
        Assert.Empty(await _store.GetRepositoriesAwaitingHistoryImportAsync(CancellationToken.None));

        // Une seule fois par dépôt.
        Assert.Equal(0, await importer.ImportNextAsync([_repo.Path], CancellationToken.None));
        Assert.Equal(2, (await CommitEvents()).Count);
    }

    [Fact]
    public async Task CommitsAlreadySeenArriving_AreNotImportedAgain()
    {
        var seen = CommitAt(3, "Déjà vu arriver");
        var live = new ChangeEvent(_repo.Path, _now.AddDays(-3), EventType.NewCommit, "HEAD", null, seen,
            Commits: new CommitLog([new CommitInfo(seen, "Test", _now.AddDays(-3), "Déjà vu arriver")], false));
        await _store.SaveObservationAsync(_repo.Path, null, [live], CancellationToken.None);
        CommitAt(1, "Nouveau");

        Assert.Equal(1, await Importer().ImportNextAsync([_repo.Path], CancellationToken.None));
        Assert.Equal(2, (await CommitEvents()).Count);
    }

    [Fact]
    public async Task OnlyHealthyRepositories_AreRead_AndImportCanBeDisabled()
    {
        CommitAt(1, "Travail");

        Assert.Equal(0, await Importer().ImportNextAsync([], CancellationToken.None));
        Assert.Equal(0, await Importer(new HistoryImportSettings(0, 500)).ImportNextAsync([_repo.Path], CancellationToken.None));

        Assert.Empty(await CommitEvents());
        Assert.Single(await _store.GetRepositoriesAwaitingHistoryImportAsync(CancellationToken.None));
    }

    [Fact]
    public async Task RepositoryWithoutCommits_StaysPending_ForTheNextStart()
    {
        Assert.Equal(0, await Importer().ImportNextAsync([_repo.Path], CancellationToken.None));

        Assert.Single(await _store.GetRepositoriesAwaitingHistoryImportAsync(CancellationToken.None));
    }
}
