using ChangeIntelligence.Domain.Repositories;

namespace ChangeIntelligence.Application.Ports;

/// <summary>Trouve les dépôts à surveiller (exploration des racines configurées).</summary>
public interface IRepositoryDiscovery
{
    DiscoveryResult Discover(CancellationToken cancellationToken = default);
}

public enum DiscoveryIssueKind
{
    RootNotFound,
    AccessDenied,
    IoError,

    /// <summary>Marqueur .git vers un chemin réseau, ou dépôt qui en contient un : jamais sondé.</summary>
    UnsafeRepository,
}

/// <summary>Problème non bloquant rencontré pendant l'exploration.</summary>
public sealed record DiscoveryIssue(DiscoveryIssueKind Kind, string Path, string Message);

public sealed record DiscoveryResult(IReadOnlyList<RepositoryIdentity> Repositories, IReadOnlyList<DiscoveryIssue> Issues);
