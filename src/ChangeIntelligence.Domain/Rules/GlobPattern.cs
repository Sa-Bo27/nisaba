using System.Text;
using System.Text.RegularExpressions;

namespace ChangeIntelligence.Domain.Rules;

/// <summary>
/// Motif de fichier façon .gitignore, insensible à la casse :
/// <c>*</c> = tout sauf « / », <c>**</c> = n'importe quels dossiers, <c>?</c> = un caractère.
/// Un motif sans « / » s'applique au nom du fichier, quel que soit son dossier (« *.pem »).
/// </summary>
public sealed class GlobPattern
{
    private readonly Regex _regex;
    private readonly bool _matchesNameOnly;

    public GlobPattern(string pattern)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        Pattern = pattern.Trim().Replace('\\', '/');
        _matchesNameOnly = !Pattern.TrimEnd('/').Contains('/');
        _regex = new Regex("^" + ToRegex(Pattern.TrimStart('/')) + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    }

    public string Pattern { get; }

    /// <param name="relativePath">Chemin relatif au dépôt, séparateur « / ».</param>
    public bool IsMatch(string relativePath)
    {
        var path = relativePath.Replace('\\', '/').TrimEnd('/');
        return _regex.IsMatch(_matchesNameOnly ? path[(path.LastIndexOf('/') + 1)..] : path);
    }

    private static string ToRegex(string pattern)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            if (c == '*' && i + 1 < pattern.Length && pattern[i + 1] == '*')
            {
                // « **/ » : zéro ou plusieurs dossiers ; « ** » final : tout.
                var followedBySlash = i + 2 < pattern.Length && pattern[i + 2] == '/';
                builder.Append(followedBySlash ? "(?:.*/)?" : ".*");
                i += followedBySlash ? 2 : 1;
            }
            else
            {
                builder.Append(c switch
                {
                    '*' => "[^/]*",
                    '?' => "[^/]",
                    _ => Regex.Escape(c.ToString()),
                });
            }
        }

        return builder.ToString();
    }
}
