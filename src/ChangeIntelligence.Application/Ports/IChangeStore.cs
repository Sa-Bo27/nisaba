using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Domain.Rules;

namespace ChangeIntelligence.Application.Ports;

/// <summary>Historique local des dépôts, snapshots, événements et cycles.</summary>
public interface IChangeStore
{
    /// <summary>Dernier snapshot connu de chaque dépôt, indexé par chemin : évite les doublons après redémarrage.</summary>
    Task<IReadOnlyDictionary<string, RepositorySnapshot>> LoadLatestSnapshotsAsync(CancellationToken cancellationToken);

    /// <summary>Enregistre ou met à jour les dépôts découverts.</summary>
    Task SaveRepositoriesAsync(IReadOnlyList<RepositoryIdentity> repositories, DateTimeOffset seenAtUtc, CancellationToken cancellationToken);

    /// <summary>
    /// Enregistre atomiquement un nouveau snapshot (facultatif) et les événements associés.
    /// Le snapshot est absent quand la collecte a échoué. Les alertes sont reliées à leur événement
    /// (<see cref="RuleAlert.EventIndex"/>) et ignorées si une alerte identique est encore ouverte.
    /// </summary>
    Task SaveObservationAsync(
        string repositoryPath,
        RepositorySnapshot? snapshot,
        IReadOnlyList<ChangeEvent> events,
        CancellationToken cancellationToken,
        IReadOnlyList<RuleAlert>? alerts = null);

    Task SaveRunAsync(AgentRun run, CancellationToken cancellationToken);

    /// <summary>Supprime les bilans de cycle antérieurs à la date donnée ; renvoie le nombre supprimé.</summary>
    Task<int> PruneRunsAsync(DateTimeOffset olderThanUtc, CancellationToken cancellationToken);
}
