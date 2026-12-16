using System.Diagnostics;
using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Agent.Hosting;
using ChangeIntelligence.Application.Monitoring;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Infrastructure.Git.Discovery;
using ChangeIntelligence.Infrastructure.Git.Execution;
using ChangeIntelligence.Infrastructure.Git.Readers;
using ChangeIntelligence.Infrastructure.Git.Tests;
using ChangeIntelligence.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace ChangeIntelligence.Agent.Tests;

/// <summary>Scénarios d'échec : Git lent, arrêt pendant un scan, base verrouillée.</summary>
public sealed class RobustnessTests : IDisposable
{
    private readonly string _workDirectory = Path.Combine(Path.GetTempPath(), "ci-tests", "robust-" + Guid.NewGuid().ToString("N"));
    private readonly List<TempGitRepository> _repos = [];

    public void Dispose()
    {
        SqliteChangeStore.ReleaseAllConnections();
        foreach (var repo in _repos)
        {
            repo.Dispose();
        }

        TempGitRepository.DeleteDirectory(_workDirectory);
    }

    private TempGitRepository CommittedRepo(string name)
    {
        var repo = TempGitRepository.CreateAt(Path.Combine(_workDirectory, "repos", name));
        _repos.Add(repo);
        repo.Write("a.txt", "1");
        repo.Commit();
        return repo;
    }

    private static RepositoryIdentity Identity(TempGitRepository repo) => new(repo.Path, Path.GetFileName(repo.Path));

    private static RepositoryMonitor Monitor(string git, TimeSpan timeout, IChangeStore store, int concurrency = 2) => new(
        new GitProbe(new GitRunner(git, timeout)), store, new AgentOptions { MaxConcurrentRepositories = concurrency }.ToMonitoringSettings(),
        TimeProvider.System, NullLogger<RepositoryMonitor>.Instance);

    [Fact]
    public async Task SlowRepository_TimesOut_WhileOtherRepositoriesAreScanned()
    {
        var fast = CommittedRepo("fast");
        var slow = CommittedRepo("slow-one");
        using var fakeGit = FakeGit.SlowFor("slow-one");
        var store = new InMemoryChangeStore();
        var stopwatch = Stopwatch.StartNew();

        var run = await Monitor(fakeGit.Path, TimeSpan.FromSeconds(2), store).RunCycleAsync([Identity(slow), Identity(fast)], CancellationToken.None);

        Assert.Equal(AgentRunStatus.PartialFailure, run.Status);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(15), $"Cycle trop long : {stopwatch.Elapsed}");
        Assert.Single(store.Events, e => e.RepositoryPath == fast.Path && e.Type == EventType.FirstObserved);
        var failure = Assert.Single(store.Events, e => e.RepositoryPath == slow.Path);
        Assert.Equal(EventType.ProbeFailed, failure.Type);
        Assert.Contains("délai", failure.Summary);
    }

    [Fact]
    public async Task StoppingDuringScan_EndsPromptly_AndRecordsCancelledRun()
    {
        var repo = CommittedRepo("project");
        using var fakeGit = FakeGit.AlwaysSlow(seconds: 60);
        var options = new AgentOptions { Roots = [Path.Combine(_workDirectory, "repos")], GitExecutable = fakeGit.Path, CommandTimeoutSeconds = 60 };
        var store = new InMemoryChangeStore();
        var monitor = new RepositoryMonitor(
            new GitProbe(new GitRunner(options.GitExecutable, options.CommandTimeout)), store, options.ToMonitoringSettings(), TimeProvider.System,
            NullLogger<RepositoryMonitor>.Instance);
        using var worker = new AgentWorker(
            new RepositoryDiscovery(options.ToDiscoveryOptions()), monitor, store, options, TimeProvider.System,
            NullLogger<AgentWorker>.Instance);

        await worker.StartAsync(CancellationToken.None);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (store.Repositories.Count == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50);
        }

        await Task.Delay(500); // la collecte (60 s) est en cours
        var stopwatch = Stopwatch.StartNew();
        await worker.StopAsync(CancellationToken.None);

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"Arrêt trop lent : {stopwatch.Elapsed}");
        Assert.True(worker.ExecuteTask!.IsCompletedSuccessfully);
        Assert.Equal(AgentRunStatus.Cancelled, Assert.Single(store.Runs).Status);
        Assert.Empty(store.Events);
        Assert.Equal(repo.Path, Assert.Single(store.Repositories).Path);
    }

    [Fact]
    public async Task LockedDatabase_FailsTheCycleGracefully_ThenChangesAreSavedOnceUnlocked()
    {
        var repo = CommittedRepo("project");
        var databasePath = Path.Combine(_workDirectory, "data", "changes.db");
        var store = await SqliteChangeStore.OpenAsync(databasePath, busyTimeout: TimeSpan.FromSeconds(1));
        var monitor = Monitor("git", TimeSpan.FromSeconds(10), store);

        // Un autre processus (ex. un outil SQLite) garde un verrou d'écriture exclusif.
        var blocker = new SqliteConnection($"Data Source={databasePath};Pooling=False");
        await blocker.OpenAsync();
        await using (var begin = blocker.CreateCommand())
        {
            begin.CommandText = "BEGIN EXCLUSIVE;";
            await begin.ExecuteNonQueryAsync();
        }

        AgentRun locked;
        try
        {
            locked = await monitor.RunCycleAsync([Identity(repo)], CancellationToken.None);
        }
        finally
        {
            await blocker.DisposeAsync();
        }

        var unlocked = await monitor.RunCycleAsync([Identity(repo)], CancellationToken.None);

        Assert.Equal(AgentRunStatus.Failed, locked.Status);
        Assert.Equal(AgentRunStatus.Succeeded, unlocked.Status);
        var saved = await store.GetRecentEventsAsync(10, CancellationToken.None);
        Assert.Equal(EventType.FirstObserved, Assert.Single(saved).Type);
        // Le bilan du cycle verrouillé est perdu (journalisé) ; celui du cycle suivant est enregistré.
        Assert.Equal(AgentRunStatus.Succeeded, Assert.Single(await store.GetRecentRunsAsync(10, CancellationToken.None)).Status);
    }

    [Fact]
    public async Task ManyRepositories_AreScannedWithBoundedConcurrency()
    {
        var repos = Enumerable.Range(0, 12).Select(i => Identity(CommittedRepo($"repo-{i:00}"))).ToList();
        var store = new InMemoryChangeStore();
        var monitor = Monitor("git", TimeSpan.FromSeconds(10), store, concurrency: 3);

        var first = await monitor.RunCycleAsync(repos, CancellationToken.None);
        var second = await monitor.RunCycleAsync(repos, CancellationToken.None);

        Assert.Equal((12, 0, 12), (first.RepositoryCount, first.FailureCount, first.EventCount));
        Assert.Equal(0, second.EventCount);
    }
}
