using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Application.Monitoring;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Infrastructure.Git.Execution;
using ChangeIntelligence.Infrastructure.Git.Readers;
using ChangeIntelligence.Infrastructure.Git.Tests;
using Microsoft.Extensions.Logging.Abstractions;

namespace ChangeIntelligence.Agent.Tests;

public sealed class RepositoryMonitorTests : IDisposable
{
    private readonly List<TempGitRepository> _repos = [];
    private readonly InMemoryChangeStore _store = new();

    public void Dispose()
    {
        foreach (var repo in _repos)
        {
            repo.Dispose();
        }
    }

    private TempGitRepository CommittedRepo()
    {
        var repo = TempGitRepository.Create();
        _repos.Add(repo);
        repo.Write("a.txt", "1");
        repo.Commit();
        return repo;
    }

    private RepositoryMonitor Monitor(IChangeStore? store = null) => new(
        new GitProbe(new GitRunner("git", TimeSpan.FromSeconds(10))),
        store ?? _store,
        new AgentOptions().ToMonitoringSettings(),
        TimeProvider.System,
        NullLogger<RepositoryMonitor>.Instance);

    private static RepositoryIdentity Identity(string path) => new(path, Path.GetFileName(path));

    private IEnumerable<EventType> EventsSince(int index) => _store.Events.Skip(index).Select(e => e.Type);

    [Fact]
    public async Task FirstCycle_ProducesOneFirstObservedPerRepository_ThenIdenticalCyclesProduceNothing()
    {
        var repos = new[] { Identity(CommittedRepo().Path), Identity(CommittedRepo().Path) };
        var monitor = Monitor();

        var first = await monitor.RunCycleAsync(repos, CancellationToken.None);
        var second = await monitor.RunCycleAsync(repos, CancellationToken.None);

        Assert.Equal([EventType.FirstObserved, EventType.FirstObserved], _store.Events.Select(e => e.Type));
        Assert.Equal(2, first.EventCount);
        Assert.Equal(AgentRunStatus.Succeeded, first.Status);
        Assert.Equal(0, second.EventCount);
        Assert.Equal(2, _store.Runs.Count);
    }

    [Fact]
    public async Task LocalChanges_AreDetectedOnNextCycle()
    {
        var repo = CommittedRepo();
        var repos = new[] { Identity(repo.Path) };
        var monitor = Monitor();
        await monitor.RunCycleAsync(repos, CancellationToken.None);

        repo.Write("a.txt", "2");
        repo.Write("new.txt", "x");
        await monitor.RunCycleAsync(repos, CancellationToken.None);
        var afterEdit = _store.Events.Count;

        repo.Commit();
        await monitor.RunCycleAsync(repos, CancellationToken.None);
        var afterCommit = _store.Events.Count;

        repo.Git("checkout", "-b", "feature");
        await monitor.RunCycleAsync(repos, CancellationToken.None);

        Assert.Equal([EventType.FirstObserved, EventType.FileModified, EventType.FileUntracked], EventsSince(0).Take(afterEdit));
        Assert.Equal([EventType.NewCommit, EventType.BecameClean], EventsSince(afterEdit).Take(afterCommit - afterEdit));
        Assert.Equal([EventType.BranchChanged], EventsSince(afterCommit));
    }

    [Fact]
    public async Task Restart_WithStoredSnapshots_ProducesNoDuplicateEvents()
    {
        var repo = CommittedRepo();
        repo.Write("a.txt", "modifié");
        var repos = new[] { Identity(repo.Path) };
        await Monitor().RunCycleAsync(repos, CancellationToken.None);
        var before = _store.Events.Count;

        var restarted = Monitor();
        await restarted.InitializeAsync(CancellationToken.None);
        await restarted.RunCycleAsync(repos, CancellationToken.None);

        Assert.Equal(before, _store.Events.Count);
    }

    [Fact]
    public async Task FailingRepository_DoesNotBlockOthers_AndReportsFailureOnlyOnce()
    {
        var healthy = CommittedRepo();
        var broken = CommittedRepo();
        var repos = new[] { Identity(healthy.Path), Identity(broken.Path) };
        var monitor = Monitor();
        await monitor.RunCycleAsync(repos, CancellationToken.None);

        var parked = broken.Path + "-parked";
        Directory.Move(broken.Path, parked);
        try
        {
            healthy.Write("a.txt", "2");
            var failedRun = await monitor.RunCycleAsync(repos, CancellationToken.None);
            var failedAgain = await monitor.RunCycleAsync(repos, CancellationToken.None);

            Assert.Equal(AgentRunStatus.PartialFailure, failedRun.Status);
            Assert.Equal(1, failedRun.FailureCount);
            Assert.Contains(broken.Path, failedRun.ErrorSummary);
            Assert.Equal(0, failedAgain.EventCount);
            Assert.Single(_store.Events, e => e.Type == EventType.ProbeFailed && e.RepositoryPath == broken.Path);
            Assert.Single(_store.Events, e => e.Type == EventType.FileModified && e.RepositoryPath == healthy.Path);
        }
        finally
        {
            Directory.Move(parked, broken.Path);
        }

        // Retour à la normale : le dernier snapshot valide a été conservé, aucun faux changement.
        var recovered = await monitor.RunCycleAsync(repos, CancellationToken.None);
        Assert.Equal(AgentRunStatus.Succeeded, recovered.Status);
        Assert.Equal(0, recovered.EventCount);
    }

    [Fact]
    public async Task AllRepositoriesFailing_MarksRunAsFailed()
    {
        var missing = Path.Combine(Path.GetTempPath(), "ci-tests", "missing-" + Guid.NewGuid().ToString("N"));

        var run = await Monitor().RunCycleAsync([Identity(missing)], CancellationToken.None);

        Assert.Equal(AgentRunStatus.Failed, run.Status);
    }

    [Fact]
    public async Task StoreFailure_IsCountedAsRepositoryFailure_AndChangeIsRetriedNextCycle()
    {
        var repo = CommittedRepo();
        var flaky = new FlakyStore(_store) { FailNextObservation = true };
        var monitor = Monitor(flaky);

        var failed = await monitor.RunCycleAsync([Identity(repo.Path)], CancellationToken.None);
        var retried = await monitor.RunCycleAsync([Identity(repo.Path)], CancellationToken.None);

        Assert.Equal(AgentRunStatus.Failed, failed.Status);
        Assert.Equal(AgentRunStatus.Succeeded, retried.Status);
        Assert.Equal([EventType.FirstObserved], _store.Events.Select(e => e.Type));
    }

    [Fact]
    public async Task Cancellation_RecordsCancelledRun_AndThrows()
    {
        var repo = CommittedRepo();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Monitor().RunCycleAsync([Identity(repo.Path)], cts.Token));

        Assert.Equal(AgentRunStatus.Cancelled, Assert.Single(_store.Runs).Status);
    }

    private sealed class FlakyStore(IChangeStore inner) : IChangeStore
    {
        public bool FailNextObservation { get; set; }

        public Task<IReadOnlyDictionary<string, RepositorySnapshot>> LoadLatestSnapshotsAsync(CancellationToken cancellationToken) =>
            inner.LoadLatestSnapshotsAsync(cancellationToken);

        public Task SaveRepositoriesAsync(IReadOnlyList<RepositoryIdentity> repositories, DateTimeOffset seenAtUtc, CancellationToken cancellationToken) =>
            inner.SaveRepositoriesAsync(repositories, seenAtUtc, cancellationToken);

        public Task SaveObservationAsync(
            string repositoryPath, RepositorySnapshot? snapshot, IReadOnlyList<ChangeEvent> events, CancellationToken cancellationToken,
            IReadOnlyList<ChangeIntelligence.Domain.Rules.RuleAlert>? alerts = null)
        {
            if (FailNextObservation)
            {
                FailNextObservation = false;
                throw new IOException("database is locked");
            }

            return inner.SaveObservationAsync(repositoryPath, snapshot, events, cancellationToken, alerts);
        }

        public Task SaveRunAsync(AgentRun run, CancellationToken cancellationToken) => inner.SaveRunAsync(run, cancellationToken);

        public Task<int> PruneRunsAsync(DateTimeOffset olderThanUtc, CancellationToken cancellationToken) =>
            inner.PruneRunsAsync(olderThanUtc, cancellationToken);
    }
}
