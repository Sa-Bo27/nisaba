using System.Text;
using ChangeIntelligence.Domain.Risk;
using ChangeIntelligence.Domain.Rules;

namespace ChangeIntelligence.Domain.AI;

/// <summary>Fichiers retenus pour la lecture de leur diff, et fichiers écartés avec leur raison.</summary>
public sealed record AiCodeSelection(IReadOnlyList<string> Paths, IReadOnlyList<AiExclusion> Excluded);

/// <summary>Diffs conservés après troncature, et fichiers écartés faute de budget.</summary>
public sealed record AiCodeBudgetResult(IReadOnlyList<AiFileDiff> Diffs, IReadOnlyList<AiExclusion> Excluded, int Bytes);

/// <summary>
/// Règles qui décident quel code peut être montré au modèle : jamais les fichiers sensibles (mêmes motifs
/// que la règle d'alerte <c>rules.sensitiveFiles</c>), ni les binaires, ni les fichiers non suivis ; puis
/// une taille bornée par fichier et au total. Logique pure : testable sans Git ni modèle.
/// </summary>
public static class AiCodeFilter
{
    /// <summary>Choisit les fichiers dont le diff peut être lu (avant tout appel à Git).</summary>
    public static AiCodeSelection Select(IEnumerable<FileDelta> files, IReadOnlyList<string> sensitivePatterns)
    {
        var patterns = sensitivePatterns.Select(p => new GlobPattern(p)).ToList();
        var paths = new List<string>();
        var excluded = new List<AiExclusion>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var file in files)
        {
            if (!seen.Add(file.Path))
            {
                continue;
            }

            // Un renommage depuis un fichier sensible reste sensible.
            var isSensitive = patterns.Any(p => p.IsMatch(file.Path) || (file.OriginalPath is not null && p.IsMatch(file.OriginalPath)));
            if (isSensitive)
            {
                excluded.Add(new AiExclusion(file.Path, AiExclusionReason.Sensitive));
            }
            else if (file.IsUntracked)
            {
                excluded.Add(new AiExclusion(file.Path, AiExclusionReason.Untracked));
            }
            else if (file.IsBinary)
            {
                excluded.Add(new AiExclusion(file.Path, AiExclusionReason.Binary));
            }
            else
            {
                paths.Add(file.Path);
            }
        }

        return new AiCodeSelection(paths, excluded);
    }

    /// <summary>
    /// Tronque chaque diff à <paramref name="maxFileBytes"/> (sur une fin de ligne, en UTF-8), puis garde les
    /// diffs dans l'ordre tant que le total ne dépasse pas <paramref name="maxTotalBytes"/>.
    /// Un diff que Git a déclaré binaire est écarté.
    /// </summary>
    public static AiCodeBudgetResult ApplyBudget(IEnumerable<AiFileDiff> diffs, int maxFileBytes, int maxTotalBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxFileBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(maxTotalBytes);

        var kept = new List<AiFileDiff>();
        var excluded = new List<AiExclusion>();
        var total = 0;

        foreach (var diff in diffs)
        {
            if (IsBinaryPatch(diff.Patch))
            {
                excluded.Add(new AiExclusion(diff.Path, AiExclusionReason.Binary));
                continue;
            }

            var (text, truncated) = Truncate(diff.Patch, maxFileBytes);
            var bytes = Encoding.UTF8.GetByteCount(text);
            if (bytes == 0 || total + bytes > maxTotalBytes)
            {
                excluded.Add(new AiExclusion(diff.Path, AiExclusionReason.BudgetExceeded));
                continue;
            }

            total += bytes;
            kept.Add(diff with { Patch = text, Truncated = diff.Truncated || truncated });
        }

        return new AiCodeBudgetResult(kept, excluded, total);
    }

    /// <summary>Coupe le texte à au plus <paramref name="maxBytes"/> octets UTF-8, à la fin d'une ligne complète.</summary>
    public static (string Text, bool Truncated) Truncate(string text, int maxBytes)
    {
        if (Encoding.UTF8.GetByteCount(text) <= maxBytes)
        {
            return (text, false);
        }

        var builder = new StringBuilder();
        var bytes = 0;
        foreach (var line in text.Split('\n'))
        {
            var lineBytes = Encoding.UTF8.GetByteCount(line) + 1;
            if (bytes + lineBytes > maxBytes)
            {
                break;
            }

            builder.Append(line).Append('\n');
            bytes += lineBytes;
        }

        return (builder.ToString(), true);
    }

    private static bool IsBinaryPatch(string patch) =>
        patch.Contains("\nBinary files ", StringComparison.Ordinal) || patch.StartsWith("Binary files ", StringComparison.Ordinal)
        || patch.Contains("\nGIT binary patch", StringComparison.Ordinal);
}
