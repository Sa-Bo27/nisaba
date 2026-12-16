using System.Text.RegularExpressions;

namespace ChangeIntelligence.Domain.Common;

/// <summary>Expansion et normalisation des chemins de configuration.</summary>
public static class PathUtilities
{
    // Variables Windows utilisées dans la configuration par défaut, avec leur équivalent .NET
    // pour les postes de développement où elles ne sont pas définies (macOS, Linux).
    private static readonly Dictionary<string, Environment.SpecialFolder> KnownFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["USERPROFILE"] = Environment.SpecialFolder.UserProfile,
        ["LOCALAPPDATA"] = Environment.SpecialFolder.LocalApplicationData,
    };

    /// <summary>Comparaison de chemins : insensible à la casse sous Windows uniquement.</summary>
    public static StringComparer Comparer { get; } =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static StringComparison Comparison { get; } =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    /// Clé d'unicité d'un chemin normalisé : majuscules sous Windows (système de fichiers insensible
    /// à la casse), inchangé ailleurs. « C:\Users\a » et « c:\users\A » désignent le même dépôt.
    /// </summary>
    public static string Key(string normalizedPath) =>
        OperatingSystem.IsWindows() ? normalizedPath.ToUpperInvariant() : normalizedPath;

    /// <summary>Développe <c>%VAR%</c> et <c>~</c> ; JSON ne le fait pas automatiquement.</summary>
    public static string Expand(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal))
        {
            path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path[1..];
        }

        path = VariablePattern.Replace(path, match =>
        {
            var name = match.Groups[1].Value;
            return Environment.GetEnvironmentVariable(name) is null && KnownFolders.TryGetValue(name, out var folder)
                ? Environment.GetFolderPath(folder)
                : match.Value;
        });

        return Environment.ExpandEnvironmentVariables(path);
    }

    /// <summary>Chemin absolu, développé, sans séparateur final, avec les séparateurs de la plateforme.</summary>
    public static string Normalize(string path)
    {
        var expanded = Expand(path);
        if (!OperatingSystem.IsWindows())
        {
            expanded = expanded.Replace('\\', '/');
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(expanded));
    }

    /// <summary>Vrai si <paramref name="path"/> est <paramref name="parent"/> ou se trouve dessous (chemins normalisés).</summary>
    public static bool IsSameOrUnder(string path, string parent) =>
        path.Equals(parent, Comparison)
        || (path.StartsWith(parent, Comparison)
            && path.Length > parent.Length
            && (path[parent.Length] == Path.DirectorySeparatorChar || Path.EndsInDirectorySeparator(parent)));

    private static readonly Regex VariablePattern = new("%([A-Za-z_][A-Za-z0-9_]*)%", RegexOptions.Compiled);
}
