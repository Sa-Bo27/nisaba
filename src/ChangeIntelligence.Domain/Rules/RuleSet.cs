namespace ChangeIntelligence.Domain.Rules;

/// <summary>Règles actives et leurs paramètres (issus de config.json).</summary>
public sealed record RuleSet
{
    public static readonly IReadOnlyList<string> DefaultProtectedBranches = ["main", "master"];

    /// <summary>Secrets et clés les plus courants ; appsettings*.json exclu par défaut (trop souvent modifié légitimement).</summary>
    public static readonly IReadOnlyList<string> DefaultSensitivePatterns =
    [
        ".env",
        ".env.*",
        "*.env",
        "*.pem",
        "*.key",
        "*.pfx",
        "*.p12",
        "*.keystore",
        "*.jks",
        "*.kdbx",
        "id_rsa*",
        "id_ecdsa*",
        "id_ed25519*",
        "secrets.json",
        "credentials*.json",
        ".npmrc",
        ".pypirc",
    ];

    public bool ProtectedBranchesEnabled { get; init; } = true;

    public IReadOnlyList<string> ProtectedBranches { get; init; } = DefaultProtectedBranches;

    public bool SensitiveFilesEnabled { get; init; } = true;

    public IReadOnlyList<string> SensitivePatterns { get; init; } = DefaultSensitivePatterns;

    public bool MergeConflictsEnabled { get; init; } = true;

    public bool CollectionFailuresEnabled { get; init; } = true;

    /// <summary>Changement (commit ou travail en cours) dont le risque atteint le niveau « élevé ».</summary>
    public bool HighRiskEnabled { get; init; } = true;

    /// <summary>Durée d'échec continu avant alerte : un échec ponctuel (dépôt verrouillé un instant) n'alerte pas.</summary>
    public int CollectionFailureMinutes { get; init; } = 30;
}
