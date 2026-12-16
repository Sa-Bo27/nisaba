using ChangeIntelligence.Application.Digests;

namespace ChangeIntelligence.Application.Ports;

/// <summary>
/// Job de génération tel qu'enregistré. L'aperçu (les textes à envoyer au modèle) n'est conservé que tant que le
/// job n'est pas terminé, pour pouvoir le reprendre après un redémarrage de l'agent ; il est effacé à la fin.
/// </summary>
public sealed record DigestJobRecord(
    string Id,
    DateTimeOffset CreatedAtUtc,
    DigestJobState State,
    IReadOnlyList<long> RepositoryIds,
    DigestPreview? Preview,
    IReadOnlyList<DigestJobStep> Steps,
    DateTimeOffset? StartedAtUtc,
    DateTimeOffset? FinishedAtUtc,
    long? DigestId,
    string? Error);

/// <summary>Jobs de génération des rapports, conservés pour survivre à un redémarrage de l'agent.</summary>
public interface IDigestJobStore
{
    /// <summary>Crée ou met à jour le job ; un job terminé est enregistré sans son aperçu.</summary>
    Task SaveJobAsync(DigestJobRecord job, CancellationToken cancellationToken);

    /// <summary>Jobs non terminés, et jobs terminés depuis la date donnée (affichage de leur résultat).</summary>
    Task<IReadOnlyList<DigestJobRecord>> LoadJobsAsync(DateTimeOffset finishedSinceUtc, CancellationToken cancellationToken);

    /// <summary>Supprime les jobs terminés avant la date donnée.</summary>
    Task<int> PruneJobsAsync(DateTimeOffset finishedBeforeUtc, CancellationToken cancellationToken);
}
