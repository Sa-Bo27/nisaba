using ChangeIntelligence.Domain.Monitoring;

namespace ChangeIntelligence.Application.Ports;

/// <summary>Métriques de fiabilité locales : sessions de l'agent, santé des dépôts par heure, volume de l'historique.</summary>
public interface IReliabilityStore
{
    /// <summary>
    /// Clôt en « arrêt non propre » les sessions restées ouvertes (fin = dernier battement) ; renvoie leur nombre.
    /// Appelé au démarrage, avant d'ouvrir la nouvelle session : une seule instance tourne à la fois.
    /// </summary>
    Task<int> CloseOpenSessionsAsync(CancellationToken cancellationToken);

    Task<long> StartSessionAsync(string version, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    Task HeartbeatAsync(long sessionId, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    Task EndSessionAsync(long sessionId, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Ajoute les collectes d'un cycle aux agrégats horaires de leurs dépôts. Un dépôt inconnu est ignoré.</summary>
    Task RecordProbesAsync(IReadOnlyCollection<ProbeSample> samples, CancellationToken cancellationToken);

    /// <summary>Enregistre (ou remplace) le relevé du jour.</summary>
    Task SaveStorageSampleAsync(DateOnly date, long databaseBytes, CancellationToken cancellationToken);

    Task<IReadOnlyList<AgentSession>> GetSessionsAsync(DateTimeOffset sinceUtc, CancellationToken cancellationToken);

    Task<IReadOnlyList<RepositoryHealthHour>> GetRepositoryHealthAsync(DateTimeOffset sinceUtc, CancellationToken cancellationToken);

    Task<IReadOnlyList<StorageSample>> GetStorageSamplesAsync(DateOnly since, CancellationToken cancellationToken);

    /// <summary>Supprime sessions, agrégats et relevés antérieurs à la date ; renvoie le nombre de lignes supprimées.</summary>
    Task<int> PruneReliabilityAsync(DateTimeOffset olderThanUtc, CancellationToken cancellationToken);
}
