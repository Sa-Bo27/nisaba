using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Agent.Hosting;
using ChangeIntelligence.Application.Monitoring;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Infrastructure.Persistence;
using ChangeIntelligence.Infrastructure.Git.Discovery;
using ChangeIntelligence.Infrastructure.Git.Execution;
using ChangeIntelligence.Infrastructure.Git.Readers;
using ChangeIntelligence.Infrastructure.Git.Tests;
using Microsoft.Extensions.Logging.Abstractions;

namespace ChangeIntelligence.Agent.Tests;

public class AgentWorkerTests
{
    [Fact]
    public async Task Worker_DiscoversScansDetectsAndStopsCleanly()
    {
        var root = Path.Combine(Path.GetTempPath(), "ci-tests", "worker-" + Guid.NewGuid().ToString("N"));
        using var repo = TempGitRepository.CreateAt(Path.Combine(root, "project"));
        repo.Write("a.txt", "1");
        repo.Commit();

        var options = new AgentOptions { Roots = [root], ScanIntervalSeconds = 1 };
        var store = new InMemoryChangeStore();
        var monitor = new RepositoryMonitor(
            new GitProbe(new GitRunner("git", options.CommandTimeout)), store, options.ToMonitoringSettings(), TimeProvider.System,
            NullLogger<RepositoryMonitor>.Instance);
        using var worker = new AgentWorker(
            new RepositoryDiscovery(options.ToDiscoveryOptions()), monitor, store, options, TimeProvider.System,
            NullLogger<AgentWorker>.Instance);

        try
        {
            await worker.StartAsync(CancellationToken.None);
            await WaitUntil(() => store.Events.Any(e => e.Type == EventType.FirstObserved));

            repo.Write("a.txt", "2");
            await WaitUntil(() => store.Events.Any(e => e.Type == EventType.FileModified));

            await worker.StopAsync(CancellationToken.None);

            Assert.Equal(repo.Path, Assert.Single(store.Repositories).Path);
            Assert.True(worker.ExecuteTask!.IsCompletedSuccessfully);
        }
        finally
        {
            TempGitRepository.DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task Worker_RecordsSessionsProbesAndStorage_AndDetectsUncleanShutdown()
    {
        var root = Path.Combine(Path.GetTempPath(), "ci-tests", "worker-rel-" + Guid.NewGuid().ToString("N"));
        var paths = new AgentPaths(Path.Combine(root, "data"));
        paths.EnsureDirectories();
        using var repo = TempGitRepository.CreateAt(Path.Combine(root, "project"));
        repo.Write("a.txt", "1");
        repo.Commit();

        try
        {
            var options = new AgentOptions { Roots = [Path.Combine(root, "project")], ScanIntervalSeconds = 1 };
            var store = await SqliteChangeStore.OpenAsync(paths.DatabaseFile);

            // Exécution précédente interrompue sans arrêt propre (session restée ouverte).
            await store.StartSessionAsync("0.9.0", DateTimeOffset.UtcNow.AddHours(-1), CancellationToken.None);

            var monitor = new RepositoryMonitor(
                new GitProbe(new GitRunner("git", options.CommandTimeout)), store, options.ToMonitoringSettings(), TimeProvider.System,
                NullLogger<RepositoryMonitor>.Instance, reliability: store);
            using var worker = new AgentWorker(
                new RepositoryDiscovery(options.ToDiscoveryOptions()), monitor, store, options, TimeProvider.System,
                NullLogger<AgentWorker>.Instance, reliability: store, paths: paths);

            await worker.StartAsync(CancellationToken.None);
            await WaitUntil(() => store.GetRepositoryHealthAsync(DateTimeOffset.MinValue, CancellationToken.None).Result.Count > 0);
            await worker.StopAsync(CancellationToken.None);

            var sessions = await store.GetSessionsAsync(DateTimeOffset.MinValue, CancellationToken.None);
            Assert.Equal([SessionEnd.Unclean, SessionEnd.Clean], sessions.Select(s => s.End));
            Assert.Equal(AgentWorker.SessionVersion(Web.LocalWebApi.Version), sessions[1].Version);
            Assert.DoesNotContain('+', sessions[1].Version);

            var health = Assert.Single(await store.GetRepositoryHealthAsync(DateTimeOffset.MinValue, CancellationToken.None));
            Assert.Equal(0, health.Failures);
            Assert.Single(await store.GetStorageSamplesAsync(DateOnly.MinValue, CancellationToken.None));
        }
        finally
        {
            SqliteChangeStore.ReleaseAllConnections();
            TempGitRepository.DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task RetentionWorker_ConvertsTheDatabase_ThenRunsAPass()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ci-tests", "retention-worker-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = await SqliteChangeStore.OpenAsync(Path.Combine(directory, "changes.db"));
            var service = new Application.Maintenance.RetentionService(
                store, store, store, store, Application.Maintenance.RetentionPolicy.Default, TimeProvider.System,
                NullLogger<Application.Maintenance.RetentionService>.Instance);
            using var worker = new RetentionWorker(service, store, TimeProvider.System, NullLogger<RetentionWorker>.Instance, TimeSpan.Zero);

            await worker.StartAsync(CancellationToken.None);
            await WaitUntil(() => service.LastResult is not null);
            Assert.NotNull(worker.NextRunUtc);
            await worker.StopAsync(CancellationToken.None);

            Assert.False(service.LastResult!.Failed);
            Assert.False(await store.EnsureIncrementalVacuumAsync(CancellationToken.None));
        }
        finally
        {
            SqliteChangeStore.ReleaseAllConnections();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void SessionVersion_DropsBuildMetadata()
    {
        Assert.Equal("1.0.0", AgentWorker.SessionVersion("1.0.0+3f2a1b"));
        Assert.Equal("1.0.0-ci.42", AgentWorker.SessionVersion("1.0.0-ci.42"));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Condition non atteinte dans le délai.");
            await Task.Delay(100);
        }
    }
}
