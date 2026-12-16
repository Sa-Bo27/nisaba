namespace ChangeIntelligence.Domain.Monitoring;

public enum AgentRunStatus
{
    Succeeded,
    /// <summary>Au moins un dépôt n'a pas pu être collecté ; les autres l'ont été.</summary>
    PartialFailure,
    Failed,
    Cancelled,
}

/// <summary>Bilan d'un cycle de scan, conservé pour le diagnostic.</summary>
public sealed record AgentRun(
    DateTimeOffset StartedAtUtc,
    DateTimeOffset FinishedAtUtc,
    AgentRunStatus Status,
    int RepositoryCount,
    int FailureCount,
    int EventCount,
    string? ErrorSummary = null);
