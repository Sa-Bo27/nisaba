namespace ChangeIntelligence.Application.Ports;

/// <summary>Nombre de lignes d'une table de l'historique.</summary>
public sealed record TableSize(string Table, long Rows);

/// <summary>
/// Purge de l'historique (D30). Chaque suppression se fait par lots, un lot par transaction, pour ne jamais
/// bloquer longtemps les écritures des scans. Chaque méthode renvoie le nombre total de lignes supprimées.
/// </summary>
public interface IRetentionStore
{
    /// <summary>Événements détectés avant la date, sauf ceux cités par une alerte non acquittée.</summary>
    Task<int> PruneEventsAsync(DateTimeOffset olderThanUtc, int batchSize, CancellationToken cancellationToken);

    /// <summary>Snapshots capturés avant la date, sauf le dernier de chaque dépôt.</summary>
    Task<int> PruneSnapshotsAsync(DateTimeOffset olderThanUtc, int batchSize, CancellationToken cancellationToken);

    /// <summary>Alertes acquittées avant la date. Une alerte ouverte n'est jamais supprimée.</summary>
    Task<int> PruneAcknowledgedAlertsAsync(DateTimeOffset acknowledgedBeforeUtc, int batchSize, CancellationToken cancellationToken);

    /// <summary>
    /// Passe la base en <c>auto_vacuum = INCREMENTAL</c> si ce n'est pas déjà fait (une seule fois : demande un
    /// <c>VACUUM</c> complet). Renvoie true si la conversion a eu lieu.
    /// </summary>
    Task<bool> EnsureIncrementalVacuumAsync(CancellationToken cancellationToken);

    /// <summary>Rend au disque les pages libérées par les purges, puis met à jour les statistiques du planificateur.</summary>
    Task ReclaimSpaceAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<TableSize>> GetTableSizesAsync(CancellationToken cancellationToken);
}
