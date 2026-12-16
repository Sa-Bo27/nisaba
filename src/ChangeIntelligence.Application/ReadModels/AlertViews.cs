using ChangeIntelligence.Domain.Rules;

namespace ChangeIntelligence.Application.ReadModels;

/// <summary>Alerte enregistrée, avec son dépôt et son état d'acquittement.</summary>
public sealed record AlertRecord(
    long Id,
    long RepositoryId,
    string RepositoryName,
    string RepositoryPath,
    long? EventId,
    DateTimeOffset DetectedAtUtc,
    string Rule,
    AlertSeverity Severity,
    string Key,
    IReadOnlyDictionary<string, string> Values,
    DateTimeOffset? AcknowledgedAtUtc);

/// <param name="OnlyOpen">Seulement les alertes non acquittées.</param>
/// <param name="Before">Curseur : alertes d'identifiant inférieur.</param>
public sealed record AlertQuery(bool OnlyOpen = false, long? RepositoryId = null, string? Rule = null, AlertSeverity? Severity = null, long? Before = null, int Limit = 100);

public sealed record AlertPage(IReadOnlyList<AlertRecord> Items, long? NextBefore);

/// <summary>Alertes ouvertes : total et répartition par gravité (badge de l'interface).</summary>
public sealed record AlertSummary(int Open, int Critical, int Warning, int Info);
