using ChangeIntelligence.Domain.Risk;

namespace ChangeIntelligence.Agent.Configuration;

/// <summary>Section « risk » de config.json (V0.4). Une clé absente garde sa valeur par défaut.</summary>
public sealed record RiskOptions
{
    public bool Enabled { get; init; } = true;

    public int MediumThreshold { get; init; } = 30;

    public int HighThreshold { get; init; } = 60;

    /// <summary>Remplace entièrement les catégories par défaut si elle est fournie.</summary>
    public IReadOnlyList<CategoryOptions> Categories { get; init; } =
        [.. RiskProfile.DefaultCategories.Select(c => new CategoryOptions { Name = c.Name, Weight = c.Weight, Patterns = c.Patterns })];

    public IReadOnlyList<string> TestPatterns { get; init; } = RiskProfile.DefaultTestPatterns;

    public IReadOnlyList<string> CodeExtensions { get; init; } = RiskProfile.DefaultCodeExtensions;

    public RiskProfile ToProfile() => new()
    {
        Categories = [.. Categories.Select(c => new RiskCategory(c.Name, c.Weight, c.Patterns))],
        TestPatterns = TestPatterns,
        CodeExtensions = CodeExtensions,
        MediumThreshold = MediumThreshold,
        HighThreshold = HighThreshold,
    };

    public IEnumerable<string> Validate()
    {
        if (MediumThreshold is < 1 or > 100 || HighThreshold is < 1 or > 100 || MediumThreshold >= HighThreshold)
        {
            yield return $"risk.mediumThreshold ({MediumThreshold}) et risk.highThreshold ({HighThreshold}) : attendus entre 1 et 100, le premier inférieur au second.";
        }

        if (Categories.Any(c => string.IsNullOrWhiteSpace(c.Name)) || Categories.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
        {
            yield return "risk.categories : chaque catégorie doit avoir un nom (name) non vide et unique.";
        }

        foreach (var category in Categories.Where(c => c.Weight is < 0 or > RiskProfile.MaxCategoryPoints || c.Patterns.Count == 0 || c.Patterns.Any(string.IsNullOrWhiteSpace)))
        {
            yield return $"risk.categories « {category.Name} » : weight entre 0 et {RiskProfile.MaxCategoryPoints}, et au moins un motif non vide.";
        }

        if (TestPatterns.Any(string.IsNullOrWhiteSpace) || CodeExtensions.Any(e => string.IsNullOrWhiteSpace(e) || !e.StartsWith('.')))
        {
            yield return "risk.testPatterns ne peut pas contenir de motif vide ; risk.codeExtensions attend des extensions de la forme « .cs ».";
        }
    }

    public sealed record CategoryOptions
    {
        public string Name { get; init; } = string.Empty;

        public int Weight { get; init; } = 10;

        public IReadOnlyList<string> Patterns { get; init; } = [];
    }
}
