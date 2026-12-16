using ChangeIntelligence.Domain.Rules;

namespace ChangeIntelligence.Agent.Configuration;

/// <summary>Section « rules » de config.json. Une clé absente garde sa valeur par défaut.</summary>
public sealed record RulesOptions
{
    public ProtectedBranchesRule ProtectedBranches { get; init; } = new();

    public SensitiveFilesRule SensitiveFiles { get; init; } = new();

    public ToggleRule MergeConflicts { get; init; } = new();

    public CollectionFailuresRule CollectionFailures { get; init; } = new();

    /// <summary>Changement à risque élevé (seuil : risk.highThreshold).</summary>
    public ToggleRule HighRisk { get; init; } = new();

    public RuleSet ToRuleSet() => new()
    {
        ProtectedBranchesEnabled = ProtectedBranches.Enabled,
        ProtectedBranches = ProtectedBranches.Branches,
        SensitiveFilesEnabled = SensitiveFiles.Enabled,
        SensitivePatterns = SensitiveFiles.Patterns,
        MergeConflictsEnabled = MergeConflicts.Enabled,
        CollectionFailuresEnabled = CollectionFailures.Enabled,
        CollectionFailureMinutes = CollectionFailures.AfterMinutes,
        HighRiskEnabled = HighRisk.Enabled,
    };

    public IEnumerable<string> Validate()
    {
        if (ProtectedBranches.Branches.Any(string.IsNullOrWhiteSpace))
        {
            yield return "rules.protectedBranches.branches ne peut pas contenir de nom vide.";
        }

        if (SensitiveFiles.Patterns.Any(string.IsNullOrWhiteSpace))
        {
            yield return "rules.sensitiveFiles.patterns ne peut pas contenir de motif vide.";
        }

        if (CollectionFailures.AfterMinutes is < 1 or > 1440)
        {
            yield return $"rules.collectionFailures.afterMinutes = {CollectionFailures.AfterMinutes} : attendu entre 1 et 1440.";
        }
    }

    public sealed record ToggleRule
    {
        public bool Enabled { get; init; } = true;
    }

    public sealed record ProtectedBranchesRule
    {
        public bool Enabled { get; init; } = true;

        public IReadOnlyList<string> Branches { get; init; } = RuleSet.DefaultProtectedBranches;
    }

    public sealed record SensitiveFilesRule
    {
        public bool Enabled { get; init; } = true;

        public IReadOnlyList<string> Patterns { get; init; } = RuleSet.DefaultSensitivePatterns;
    }

    public sealed record CollectionFailuresRule
    {
        public bool Enabled { get; init; } = true;

        public int AfterMinutes { get; init; } = 30;
    }
}
