namespace ChangeIntelligence.Domain.Rules;

public enum AlertSeverity
{
    Info,
    Warning,
    Critical,
}

/// <summary>Codes des règles : l'interface traduit le titre et le détail à partir du code et des valeurs.</summary>
public static class RuleCodes
{
    public const string ProtectedBranchCommit = "protectedBranchCommit";
    public const string SensitiveFile = "sensitiveFile";
    public const string MergeConflict = "mergeConflict";
    public const string CollectionFailing = "collectionFailing";
    public const string HighRiskChange = "highRiskChange";
}

/// <summary>Alerte produite par une règle.</summary>
/// <param name="Key">
/// Identifie « la même chose » pour éviter les doublons : tant qu'une alerte de même dépôt, règle et clé
/// n'est pas acquittée, une nouvelle n'est pas créée (ex. le même fichier sensible modifié dix fois).
/// </param>
/// <param name="EventIndex">Position, dans les événements du cycle, de l'événement à l'origine de l'alerte.</param>
public sealed record RuleAlert(
    string RepositoryPath,
    DateTimeOffset DetectedAtUtc,
    string Rule,
    AlertSeverity Severity,
    string Key,
    IReadOnlyDictionary<string, string> Values,
    int? EventIndex = null);
