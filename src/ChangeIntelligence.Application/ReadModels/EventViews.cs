using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Risk;

namespace ChangeIntelligence.Application.ReadModels;

/// <summary>Événement enregistré, avec son identifiant (curseur de pagination) et son dépôt.</summary>
public sealed record EventRecord(
    long Id,
    long RepositoryId,
    string RepositoryName,
    string RepositoryPath,
    DateTimeOffset DetectedAtUtc,
    EventType Type,
    string Summary,
    string? BeforeValue,
    string? AfterValue,
    string? FilePath,
    CommitLog? Commits,
    RiskAssessment? Risk = null);

/// <param name="Before">Curseur : seuls les événements d'identifiant inférieur sont renvoyés.</param>
public sealed record EventQuery(
    long? RepositoryId = null,
    IReadOnlyCollection<EventType>? Types = null,
    DateTimeOffset? SinceUtc = null,
    DateTimeOffset? UntilUtc = null,
    string? Search = null,
    long? Before = null,
    int Limit = 100);

/// <param name="NextBefore">Curseur de la page suivante ; null s'il n'y en a plus.</param>
public sealed record EventPage(IReadOnlyList<EventRecord> Items, long? NextBefore);
