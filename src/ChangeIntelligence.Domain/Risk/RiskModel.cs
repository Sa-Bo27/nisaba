namespace ChangeIntelligence.Domain.Risk;

/// <summary>Un fichier d'un ensemble de changements, avec ses lignes (null pour un binaire ou un fichier non suivi).</summary>
/// <param name="IsUntracked">Fichier non suivi : Git ne le compare à rien, ses lignes sont inconnues (le contenu n'est pas lu).</param>
public sealed record FileDelta(string Path, int? Added, int? Deleted, string? OriginalPath = null, bool IsUntracked = false)
{
    public bool IsBinary => !IsUntracked && Added is null && Deleted is null;

    public int Lines => (Added ?? 0) + (Deleted ?? 0);
}

public enum ChangeSetKind
{
    /// <summary>Commits arrivés avec un nouveau HEAD.</summary>
    Commit,

    /// <summary>Changements en cours, non commités (y compris l'index).</summary>
    WorkingTree,
}

public enum RiskLevel
{
    Low,
    Medium,
    High,
}

/// <summary>Une raison du score, avec ses points : le score n'est jamais une boîte noire.</summary>
/// <param name="Code">Voir <see cref="RiskFactorCodes"/> ; l'interface traduit à partir du code et des valeurs.</param>
public sealed record RiskFactor(string Code, int Points, IReadOnlyDictionary<string, string> Values);

/// <summary>Zone du dépôt touchée (dossier de premier niveau), avec son volume de changement.</summary>
public sealed record ImpactedArea(string Area, int Files, int Added, int Deleted);

/// <summary>Fichier impacté et les catégories sensibles auxquelles il appartient.</summary>
public sealed record ImpactedFile(string Path, int? Added, int? Deleted, IReadOnlyList<string> Categories, string? OriginalPath = null);

/// <summary>Résultat de l'analyse : score 0–100, niveau, raisons, zones et fichiers impactés.</summary>
public sealed record RiskAssessment(
    ChangeSetKind Kind,
    int Score,
    RiskLevel Level,
    int Files,
    int Added,
    int Deleted,
    IReadOnlyList<RiskFactor> Factors,
    IReadOnlyList<ImpactedArea> Areas,
    IReadOnlyList<ImpactedFile> ImpactedFiles)
{
    /// <summary>Nombre maximal de fichiers détaillés conservés (les totaux portent sur tous les fichiers).</summary>
    public const int MaxImpactedFiles = 200;
}

public static class RiskFactorCodes
{
    public const string Size = "size";
    public const string Breadth = "breadth";
    public const string Category = "category";
    public const string Binary = "binary";
    public const string MassDeletion = "massDeletion";
    public const string NoTests = "noTests";
    public const string ProtectedBranch = "protectedBranch";
}
