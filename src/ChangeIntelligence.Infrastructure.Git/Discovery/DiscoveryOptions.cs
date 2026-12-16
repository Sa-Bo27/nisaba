namespace ChangeIntelligence.Infrastructure.Git.Discovery;

public sealed record DiscoveryOptions
{
    public static readonly IReadOnlyList<string> DefaultRoots =
    [
        @"%USERPROFILE%\source",
        @"%USERPROFILE%\repos",
        @"%USERPROFILE%\Projects",
        @"%USERPROFILE%\Documents\Git",
    ];

    public static readonly IReadOnlyList<string> DefaultExcludedDirectoryNames =
        ["node_modules", "bin", "obj", ".vs", ".idea", ".cache", "packages"];

    /// <summary>Racines à explorer ; <c>%VAR%</c> et <c>~</c> sont développés.</summary>
    public IReadOnlyList<string> Roots { get; init; } = DefaultRoots;

    /// <summary>Noms de dossiers jamais explorés (comparaison insensible à la casse).</summary>
    public IReadOnlyList<string> ExcludedDirectoryNames { get; init; } = DefaultExcludedDirectoryNames;

    /// <summary>Chemins jamais explorés, ni eux ni leurs sous-dossiers.</summary>
    public IReadOnlyList<string> ExcludedPaths { get; init; } = [];

    /// <summary>Profondeur maximale sous une racine (la racine est au niveau 0).</summary>
    public int MaxDepth { get; init; } = 6;
}
