using ChangeIntelligence.Domain.AI;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Digests;

namespace ChangeIntelligence.Application.Ports;

/// <summary>Événements d'un dépôt sur une période (lecture de l'historique local, sans Git).</summary>
public sealed record RepositoryEvents(long RepositoryId, string RepositoryName, string RepositoryPath, IReadOnlyList<ChangeEvent> Events);

/// <summary>Historique servant aux rapports d'activité.</summary>
public interface IActivityHistory
{
    /// <summary>Événements NewCommit et BranchChanged des dépôts demandés (dépôts inconnus ignorés).</summary>
    Task<IReadOnlyList<RepositoryEvents>> GetActivityAsync(IReadOnlyList<long> repositoryIds, DigestPeriod period, CancellationToken cancellationToken);
}

/// <summary>Lecture du texte des diffs, uniquement quand l'utilisateur demande d'inclure le code (lecture seule).</summary>
public interface IDiffContentReader
{
    /// <summary>
    /// Diffs des fichiers <paramref name="paths"/> entre deux HEAD (<paramref name="fromSha"/> null : premier commit).
    /// Null si le dépôt est refusé (contrôles de sécurité refaits à chaque lecture) ou illisible.
    /// </summary>
    Task<IReadOnlyList<AiFileDiff>?> ReadCommitRangeAsync(string repositoryPath, string? fromSha, string toSha, IReadOnlyList<string> paths, CancellationToken cancellationToken);
}

/// <summary>Texte envoyé au modèle pour un dépôt (exactement celui de l'aperçu).</summary>
public sealed record RepositoryPrompt(long RepositoryId, string RepositoryName, string Text);

public sealed record DigestPipelineInput(DigestLanguage Language, DigestPeriod Period, IReadOnlyList<RepositoryPrompt> Repositories);

/// <summary>Résultat de l'agent RepoSummarizer pour un dépôt : résumé validé, ou erreur (le rapport reste utilisable).</summary>
public sealed record RepoSummaryOutcome(long RepositoryId, RepoSummary? Summary, string? Error, TimeSpan Duration);

public sealed record DigestPipelineResult(
    IReadOnlyList<RepoSummaryOutcome> Repositories,
    DigestOverview? Overview,
    string? OverviewError,
    TimeSpan OverviewDuration);

public enum DigestStepState
{
    Pending,
    Running,
    Succeeded,
    Failed,
    Skipped,
}

/// <summary>Avancement d'une étape : un dépôt (RepositoryId) ou la synthèse (RepositoryId null).</summary>
public sealed record DigestStepUpdate(long? RepositoryId, DigestStepState State, string? Error = null);

/// <summary>Enchaînement des agents d'IA (résumés par dépôt, puis synthèse) : implémenté avec Agent Framework.</summary>
public interface IDigestPipeline
{
    /// <summary>Ne lève pas d'exception pour un échec du modèle (rapporté dans le résultat) ; seule l'annulation est propagée.</summary>
    Task<DigestPipelineResult> RunAsync(DigestPipelineInput input, IProgress<DigestStepUpdate> progress, CancellationToken cancellationToken);
}

public sealed record AiModelStatus(bool Reachable, bool ModelInstalled, string? Error);

/// <summary>État du serveur de modèles local (joignable, modèle installé).</summary>
public interface IAiModelStatus
{
    Task<AiModelStatus> GetStatusAsync(CancellationToken cancellationToken);
}

/// <summary>Écrit un brouillon d'email (fichier .eml non envoyé) et renvoie son chemin.</summary>
public interface IMailDraftExporter
{
    Task<string> ExportAsync(EmailContent content, EmailRecipients recipients, string fileStem, CancellationToken cancellationToken);
}

/// <summary>Ouvre un fichier avec l'application associée du poste (le client mail pour un .eml).</summary>
public interface IFileLauncher
{
    /// <returns>false si l'ouverture a échoué (aucune application associée, par exemple).</returns>
    bool Open(string path);
}
