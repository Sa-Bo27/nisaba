using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Domain.Repositories;

namespace ChangeIntelligence.Application.Monitoring;

/// <summary>État courant de l'agent, mis à jour par le worker et lu par l'API locale.</summary>
public sealed class AgentState(TimeProvider timeProvider)
{
    private volatile Snapshot _current = new([], null, null);

    public DateTimeOffset StartedAtUtc { get; } = timeProvider.GetUtcNow();

    public IReadOnlyList<RepositoryIdentity> Repositories => _current.Repositories;

    public DateTimeOffset? LastDiscoveryUtc => _current.LastDiscoveryUtc;

    public AgentRun? LastRun => _current.LastRun;

    public void RecordDiscovery(IReadOnlyList<RepositoryIdentity> repositories) =>
        _current = _current with { Repositories = repositories, LastDiscoveryUtc = timeProvider.GetUtcNow() };

    public void RecordRun(AgentRun run) => _current = _current with { LastRun = run };

    // Un seul objet immuable remplacé d'un bloc : un lecteur voit toujours un état cohérent.
    private sealed record Snapshot(IReadOnlyList<RepositoryIdentity> Repositories, DateTimeOffset? LastDiscoveryUtc, AgentRun? LastRun);
}
