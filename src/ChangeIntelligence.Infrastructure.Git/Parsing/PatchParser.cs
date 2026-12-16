using System.Text;
using ChangeIntelligence.Domain.AI;

namespace ChangeIntelligence.Infrastructure.Git.Parsing;

/// <summary>
/// Découpe la sortie de <c>git diff --patch</c> en un diff par fichier. Le chemin vient des lignes
/// « +++ b/… » (ou « --- a/… » pour une suppression, « rename to … » pour un renommage pur), dé-échappées
/// si Git les a citées (<c>core.quotePath</c>).
/// </summary>
public static class PatchParser
{
    private const string Header = "diff --git ";

    public static IReadOnlyList<AiFileDiff> Parse(string output)
    {
        var diffs = new List<AiFileDiff>();
        var current = new StringBuilder();
        string? path = null;
        string? fallback = null;

        foreach (var rawLine in output.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (rawLine.StartsWith(Header, StringComparison.Ordinal))
            {
                Flush();
                current.Clear();
                path = null;
                fallback = null;
            }
            else if (path is null && rawLine.StartsWith("+++ ", StringComparison.Ordinal))
            {
                path = StripPrefix(Unquote(rawLine[4..]), "b/");
            }
            else if (fallback is null && rawLine.StartsWith("--- ", StringComparison.Ordinal))
            {
                fallback = StripPrefix(Unquote(rawLine[4..]), "a/");
            }
            else if (path is null && rawLine.StartsWith("rename to ", StringComparison.Ordinal))
            {
                path = Unquote(rawLine["rename to ".Length..]);
            }
            else if (path is null && fallback is null && rawLine.StartsWith("Binary files ", StringComparison.Ordinal))
            {
                fallback = BinaryPath(rawLine);
            }

            current.Append(rawLine).Append('\n');
        }

        Flush();
        return diffs;

        void Flush()
        {
            var text = current.ToString().TrimEnd('\n');
            var name = path is null or "/dev/null" ? fallback : path;
            if (text.StartsWith(Header, StringComparison.Ordinal) && name is not null and not "/dev/null")
            {
                diffs.Add(new AiFileDiff(name, text + "\n", Truncated: false));
            }
        }
    }

    private static string StripPrefix(string value, string prefix) =>
        value.StartsWith(prefix, StringComparison.Ordinal) ? value[prefix.Length..] : value;

    /// <summary>« Binary files a/x and b/y differ » : chemin de droite (ou de gauche si le fichier est supprimé).</summary>
    private static string? BinaryPath(string line)
    {
        var and = line.LastIndexOf(" and ", StringComparison.Ordinal);
        if (and < 0)
        {
            return null;
        }

        var right = line[(and + 5)..];
        right = right.EndsWith(" differ", StringComparison.Ordinal) ? right[..^7] : right;
        right = Unquote(right);
        return right == "/dev/null" ? StripPrefix(Unquote(line["Binary files ".Length..and]), "a/") : StripPrefix(right, "b/");
    }

    /// <summary>Dé-échappe un chemin cité par Git (« "dossier/\303\251t\303\251.txt" »), octets UTF-8 en octal.</summary>
    public static string Unquote(string value)
    {
        value = value.TrimEnd('\t');
        if (value.Length < 2 || value[0] != '"' || value[^1] != '"')
        {
            return value;
        }

        var bytes = new List<byte>();
        for (var i = 1; i < value.Length - 1; i++)
        {
            var c = value[i];
            if (c != '\\' || i + 1 >= value.Length - 1)
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(c.ToString()));
                continue;
            }

            var next = value[++i];
            if (next is >= '0' and <= '7' && i + 2 < value.Length - 1)
            {
                bytes.Add(Convert.ToByte(value.Substring(i, 3), 8));
                i += 2;
                continue;
            }

            bytes.Add(next switch
            {
                'n' => (byte)'\n',
                't' => (byte)'\t',
                'r' => (byte)'\r',
                'a' => 7,
                'b' => 8,
                'f' => 12,
                'v' => 11,
                _ => (byte)next,
            });
        }

        return Encoding.UTF8.GetString([.. bytes]);
    }
}
