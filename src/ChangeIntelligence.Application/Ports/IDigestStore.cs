using ChangeIntelligence.Domain.Digests;

namespace ChangeIntelligence.Application.Ports;

public enum DigestStatus
{
    /// <summary>Brouillon généré, modifiable.</summary>
    Draft,

    /// <summary>Aucun résumé n'a pu être produit.</summary>
    Failed,

    /// <summary>Exporté vers le client mail (l'agent ne sait pas si l'email a été envoyé).</summary>
    Exported,
}

/// <summary>Durée et issue d'une étape du workflow (aucun contenu).</summary>
public sealed record DigestStepRecord(long? RepositoryId, string Role, DigestStepState State, long DurationMs, string? Error);

/// <summary>
/// Rapport enregistré. Seul le texte du brouillon (résumés, éventuellement corrigés) est conservé :
/// le prompt n'est gardé que sous forme d'empreinte, et aucun diff n'est stocké.
/// </summary>
public sealed record DigestRecord(
    long Id,
    DateTimeOffset CreatedAtUtc,
    DigestPeriod Period,
    IReadOnlyList<long> RepositoryIds,
    DigestLanguage Language,
    string Model,
    bool IncludedCode,
    string PromptHash,
    int PromptBytes,
    DigestStatus Status,
    DigestDraft? Draft,
    string? Error,
    long DurationMs,
    DateTimeOffset? EditedAtUtc = null,
    DateTimeOffset? ExportedAtUtc = null,
    int RecipientCount = 0,
    IReadOnlyList<DigestStepRecord>? Steps = null);

public sealed record DigestListItem(
    long Id,
    DateTimeOffset CreatedAtUtc,
    DigestPeriod Period,
    IReadOnlyList<string> RepositoryNames,
    DigestStatus Status,
    string? Subject,
    bool IncludedCode,
    DateTimeOffset? ExportedAtUtc,
    int RecipientCount);

/// <summary>Adresse déjà utilisée, proposée pour les mêmes dépôts.</summary>
public sealed record RecipientSuggestion(long Id, string Address, DateTimeOffset LastUsedUtc);

/// <summary>Rapports d'activité et adresses mémorisées (stockage local).</summary>
public interface IDigestStore
{
    Task<long> SaveDigestAsync(DigestRecord digest, CancellationToken cancellationToken);

    Task<DigestRecord?> GetDigestAsync(long id, CancellationToken cancellationToken);

    Task<IReadOnlyList<DigestListItem>> GetDigestsAsync(int limit, CancellationToken cancellationToken);

    Task<bool> UpdateDraftAsync(long id, DigestDraft draft, DateTimeOffset editedAtUtc, CancellationToken cancellationToken);

    Task<bool> MarkExportedAsync(long id, DateTimeOffset exportedAtUtc, int recipientCount, CancellationToken cancellationToken);

    Task<bool> DeleteDigestAsync(long id, CancellationToken cancellationToken);

    /// <summary>Supprime les rapports créés avant la date donnée ; renvoie le nombre supprimé.</summary>
    Task<int> PruneDigestsAsync(DateTimeOffset olderThanUtc, CancellationToken cancellationToken);

    Task<IReadOnlyList<RecipientSuggestion>> GetRecipientSuggestionsAsync(IReadOnlyList<long> repositoryIds, int limit, CancellationToken cancellationToken);

    Task RememberRecipientsAsync(IEnumerable<string> addresses, IReadOnlyList<long> repositoryIds, DateTimeOffset usedAtUtc, CancellationToken cancellationToken);

    Task<bool> ForgetRecipientAsync(long id, CancellationToken cancellationToken);
}
