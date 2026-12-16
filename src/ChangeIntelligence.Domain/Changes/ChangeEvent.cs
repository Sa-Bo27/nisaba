using ChangeIntelligence.Domain.Risk;

namespace ChangeIntelligence.Domain.Changes;

public enum EventType
{
    /// <summary>Premier scan d'un dépôt : état de référence, pas un changement.</summary>
    FirstObserved,
    NewCommit,
    BranchChanged,
    FileAdded,
    FileModified,
    FileDeleted,
    FileRenamed,
    FileUntracked,
    FileConflicted,
    /// <summary>Un fichier a quitté le statut sans nouveau commit (modification annulée).</summary>
    FileReverted,
    BecameClean,
    ProbeFailed,
}

/// <summary>Changement détecté entre deux observations d'un dépôt.</summary>
public sealed record ChangeEvent(
    string RepositoryPath,
    DateTimeOffset DetectedAtUtc,
    EventType Type,
    string Summary,
    string? BeforeValue = null,
    string? AfterValue = null,
    string? FilePath = null,
    CommitLog? Commits = null,
    RiskAssessment? Risk = null);
