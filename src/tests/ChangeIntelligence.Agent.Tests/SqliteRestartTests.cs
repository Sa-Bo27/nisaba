using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Application.Monitoring;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Infrastructure.Git.Execution;
using ChangeIntelligence.Infrastructure.Git.Readers;
using ChangeIntelligence.Infrastructure.Git.Tests;
using ChangeIntelligence.Infrastructure.Persistence;
using Microsoft.Extensions.Logging.Abstractions;

namespace ChangeIntelligence.Agent.Tests;

/// <summary>Bout en bout avec la vraie base : l'historique survit à un redémarrage, sans doublons.</summary>
public sealed class SqliteRestartTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), "ci-tests", "restart-" + Guid.NewGuid().ToString("N"), "changes.db");

    public void Dispose()
    {
        SqliteChangeStore.ReleaseAllConnections();
        Directory.Delete(Path.GetDirectoryName(_databasePath)!, recursive: true);
    }

    private static RepositoryMonitor Monitor(IChangeStore store) => new(
        new GitProbe(new GitRunner("git", TimeSpan.FromSeconds(10))), store, new AgentOptions().ToMonitoringSettings(), TimeProvider.System,
        NullLogger<RepositoryMonitor>.Instance);

    [Fact]
    public async Task HistorySurvivesRestart_WithoutDuplicateEvents()
    {
        using var repo = TempGitRepository.Create();
        repo.Write("a.txt", "1");
        repo.Commit();
        repo.Write("a.txt", "modifié avant l'arrêt");
        RepositoryIdentity[] repos = [new(repo.Path, "repo")];

        var firstRun = Monitor(await SqliteChangeStore.OpenAsync(_databasePath));
        await firstRun.InitializeAsync(CancellationToken.None);
        await firstRun.RunCycleAsync(repos, CancellationToken.None);

        // Redémarrage : nouvelle instance du stockage et du moniteur, même fichier.
        var store = await SqliteChangeStore.OpenAsync(_databasePath);
        var secondRun = Monitor(store);
        await secondRun.InitializeAsync(CancellationToken.None);
        var unchanged = await secondRun.RunCycleAsync(repos, CancellationToken.None);

        repo.Commit();
        var committed = await secondRun.RunCycleAsync(repos, CancellationToken.None);

        Assert.Equal(0, unchanged.EventCount);
        Assert.Equal(2, committed.EventCount);
        var history = (await store.GetRecentEventsAsync(10, CancellationToken.None)).Select(e => e.Type).Reverse();
        Assert.Equal([EventType.FirstObserved, EventType.NewCommit, EventType.BecameClean], history);
        Assert.Equal(3, (await store.GetStatisticsAsync(CancellationToken.None)).Runs);
    }
}
