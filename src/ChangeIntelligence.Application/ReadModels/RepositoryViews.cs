using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Domain.Risk;

namespace ChangeIntelligence.Application.ReadModels;

/// <summary>Dépôt avec son dernier état connu et l'activité enregistrée.</summary>
public sealed record RepositorySummary(
    long Id,
    string Path,
    string DisplayName,
    DateTimeOffset FirstSeenUtc,
    DateTimeOffset LastSeenUtc,
    bool IsEnabled,
    DateTimeOffset? LastSnapshotUtc,
    string? Branch,
    string? HeadCommit,
    bool IsDetached,
    int PendingChanges,
    long EventCount,
    DateTimeOffset? LastEventUtc,
    EventType? LastEventType,
    int? PendingRiskScore = null,
    RiskLevel? PendingRiskLevel = null)
{
    /// <summary>Trouvé par la dernière découverte de l'agent (renseigné par l'API, pas par la base).</summary>
    public bool IsMonitored { get; init; }
}

/// <summary>Dépôt, statut courant fichier par fichier et risque des changements en cours (dernier snapshot enregistré).</summary>
public sealed record RepositoryDetail(RepositorySummary Repository, IReadOnlyList<StatusEntry> Entries, RiskAssessment? Risk = null);
