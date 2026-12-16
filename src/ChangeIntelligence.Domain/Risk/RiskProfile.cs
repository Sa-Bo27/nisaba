namespace ChangeIntelligence.Domain.Risk;

/// <summary>Catégorie de fichiers sensibles : motifs façon .gitignore et poids dans le score.</summary>
public sealed record RiskCategory(string Name, int Weight, IReadOnlyList<string> Patterns);

/// <summary>
/// Paramètres de l'analyse de risque (catégories par défaut, modifiables dans config.json).
/// L'ordre des catégories compte : un fichier appartient à la première qui le décrit.
/// </summary>
public sealed record RiskProfile
{
    public const int MaxCategoryPoints = 40;

    public static readonly IReadOnlyList<RiskCategory> DefaultCategories =
    [
        new("ci", 15, [".github/workflows/**", ".github/actions/**", ".gitlab-ci.yml", ".gitlab/**", "azure-pipelines*.yml", ".azure-pipelines/**", "Jenkinsfile", ".circleci/**", "bitbucket-pipelines.yml", ".buildkite/**"]),
        new("database", 15, ["**/migrations/**", "**/migration/**", "*.sql", "**/db/schema*", "liquibase/**", "flyway/**"]),
        new("infrastructure", 15, ["Dockerfile*", "*.dockerfile", "docker-compose*.yml", "docker-compose*.yaml", "compose*.yml", "*.tf", "*.tfvars", "*.bicep", "**/k8s/**", "**/kubernetes/**", "**/helm/**", "Chart.yaml", "**/ansible/**"]),
        new("security", 20, ["**/auth/**", "**/authentication/**", "**/authorization/**", "**/security/**", "**/identity/**", "*Auth*.cs", "*Crypto*", "*Password*", "*Token*.cs", "SECURITY.md", "CODEOWNERS"]),
        new("dependencies", 10, ["package.json", "package-lock.json", "npm-shrinkwrap.json", "yarn.lock", "pnpm-lock.yaml", "*.csproj", "*.fsproj", "Directory.Packages.props", "Directory.Build.props", "packages.lock.json", "global.json", "requirements*.txt", "pyproject.toml", "poetry.lock", "Pipfile*", "go.mod", "go.sum", "Cargo.toml", "Cargo.lock", "pom.xml", "build.gradle*", "settings.gradle*", "Gemfile*", "composer.json", "composer.lock"]),
        new("configuration", 8, ["appsettings*.json", "*.config", "*.ini", "*.toml", "*.properties", ".env.example", "config/**", "*.yaml", "*.yml"]),
    ];

    /// <summary>Fichiers de tests : modifier du code sans aucun test ajoute un facteur de risque.</summary>
    public static readonly IReadOnlyList<string> DefaultTestPatterns =
    [
        "**/test/**", "**/tests/**", "**/__tests__/**", "**/spec/**", "*.test.*", "*.spec.*", "*Tests.cs", "*Test.cs",
        "*Test.java", "*Tests.java", "*_test.go", "test_*.py", "*_test.py", "*Test.kt", "*_spec.rb",
    ];

    /// <summary>Extensions considérées comme du code (pour la règle « code modifié sans test »).</summary>
    public static readonly IReadOnlyList<string> DefaultCodeExtensions =
    [
        ".cs", ".fs", ".vb", ".ts", ".tsx", ".js", ".jsx", ".mjs", ".py", ".java", ".kt", ".go", ".rs", ".rb", ".php",
        ".swift", ".m", ".c", ".cc", ".cpp", ".h", ".hpp", ".scala", ".dart", ".vue", ".svelte",
    ];

    public IReadOnlyList<RiskCategory> Categories { get; init; } = DefaultCategories;

    public IReadOnlyList<string> TestPatterns { get; init; } = DefaultTestPatterns;

    public IReadOnlyList<string> CodeExtensions { get; init; } = DefaultCodeExtensions;

    /// <summary>Score à partir duquel le risque est « moyen ».</summary>
    public int MediumThreshold { get; init; } = 30;

    /// <summary>Score à partir duquel le risque est « élevé » (et peut déclencher une alerte).</summary>
    public int HighThreshold { get; init; } = 60;
}
