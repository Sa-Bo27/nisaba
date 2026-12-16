using System.Globalization;
using ChangeIntelligence.Domain.Risk;

namespace ChangeIntelligence.Infrastructure.Git.Parsing;

/// <summary>Analyse la sortie de <c>git diff --numstat -z</c>.</summary>
/// <remarks>
/// Un fichier : « ajoutées\tsupprimées\tchemin\0 ». Un renommage : « ajoutées\tsupprimées\t\0ancien\0nouveau\0 ».
/// Un binaire : « -\t-\tchemin » (lignes inconnues). Avec -z, les chemins ne sont jamais entre guillemets.
/// </remarks>
internal static class NumstatParser
{
    public static List<FileDelta> Parse(string output)
    {
        var deltas = new List<FileDelta>();
        var fields = output.Split('\0');
        for (var i = 0; i < fields.Length; i++)
        {
            var field = fields[i].TrimStart('\n');
            if (field.Length == 0)
            {
                continue;
            }

            var parts = field.Split('\t', 3);
            if (parts.Length != 3)
            {
                throw new FormatException($"Ligne numstat invalide : « {field} ».");
            }

            var added = ParseCount(parts[0]);
            var deleted = ParseCount(parts[1]);
            if (parts[2].Length > 0)
            {
                deltas.Add(new FileDelta(parts[2], added, deleted));
                continue;
            }

            // Renommage : ancien puis nouveau chemin dans les deux champs suivants.
            if (i + 2 >= fields.Length || fields[i + 1].Length == 0 || fields[i + 2].Length == 0)
            {
                throw new FormatException($"Renommage numstat incomplet : « {field} ».");
            }

            var original = fields[++i];
            deltas.Add(new FileDelta(fields[++i], added, deleted, original));
        }

        return deltas;
    }

    private static int? ParseCount(string value) =>
        value == "-" ? null
        : int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count
        : throw new FormatException($"Nombre de lignes invalide : « {value} ».");
}
