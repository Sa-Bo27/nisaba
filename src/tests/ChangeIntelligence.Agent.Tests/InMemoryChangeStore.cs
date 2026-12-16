using System.Collections.Concurrent;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Common;
using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Domain.Rules;

namespace ChangeIntelligence.Agent.Tests;

/// <summary>Stockage en mémoire, pour les tests.</summary>
public sealed class InMemoryChangeStore : IChangeStore
{
    private readonly ConcurrentDictionary<string, RepositorySnapshot> _latest = new(PathUtilities.Comparer);
    private readonly ConcurrentDictionary<string, RepositoryIdentity> _repositories = new(PathUtilities.Comparer);
    private readonly ConcurrentQueue<ChangeEvent> _events = new();
    private readonly ConcurrentQueue<AgentRun> _runs = new();

    public IReadOnlyCollection<RepositoryIdentity> Repositories => [.. _repositories.Values];

    public IReadOnlyList<ChangeEvent> Events => [.. _events];

    public IReadOnlyList<AgentRun> Runs => [.. _runs];

    private readonly ConcurrentQueue<RuleAlert> _alerts = new();

    /// <summary>Alertes créées (les doublons d'une alerte ouverte sont écartés, comme en base).</summary>
    public IReadOnlyList<RuleAlert> Alerts => [.. _alerts];

    public Task<IReadOnlyDictionary<string, RepositorySnapshot>> LoadLatestSnapshotsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<string, RepositorySnapshot>>(new Dictionary<string, RepositorySnapshot>(_latest, PathUtilities.Comparer));

    public Task SaveRepositoriesAsync(IReadOnlyList<RepositoryIdentity> repositories, DateTimeOffset seenAtUtc, CancellationToken cancellationToken)
    {
        foreach (var repository in repositories)
        {
            _repositories[repository.Path] = repository;
        }

        return Task.CompletedTask;
    }

    public Task SaveObservationAsync(
        string repositoryPath, RepositorySnapshot? snapshot, IReadOnlyList<ChangeEvent> events, CancellationToken cancellationToken,
        IReadOnlyList<RuleAlert>? alerts = null)
    {
        foreach (var alert in alerts ?? [])
        {
            // Pas d'acquittement en mémoire : toute alerte déjà créée reste « ouverte ».
            if (!_alerts.Any(a => a.RepositoryPath == alert.RepositoryPath && a.Rule == alert.Rule && a.Key == alert.Key))
            {
                _alerts.Enqueue(alert);
            }
        }

        if (snapshot is not null)
        {
            _latest[repositoryPath] = snapshot;
        }

        foreach (var evt in events)
        {
            _events.Enqueue(evt);
        }

        return Task.CompletedTask;
    }

    public Task SaveRunAsync(AgentRun run, CancellationToken cancellationToken)
    {
        _runs.Enqueue(run);
        return Task.CompletedTask;
    }

    public Task<int> PruneRunsAsync(DateTimeOffset olderThanUtc, CancellationToken cancellationToken)
    {
        var kept = _runs.Where(r => r.StartedAtUtc >= olderThanUtc).ToList();
        var removed = _runs.Count - kept.Count;
        _runs.Clear();
        foreach (var run in kept)
        {
            _runs.Enqueue(run);
        }

        return Task.FromResult(removed);
    }
}
