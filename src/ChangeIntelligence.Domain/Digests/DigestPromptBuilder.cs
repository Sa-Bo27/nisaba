using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ChangeIntelligence.Domain.AI;

namespace ChangeIntelligence.Domain.Digests;

/// <summary>Limites du texte envoyé au modèle pour un dépôt.</summary>
/// <remarks>
/// Volontairement compact : un modèle local de quelques milliards de paramètres résume mieux une liste courte
/// (sujets des commits, zones touchées, principaux fichiers) qu'un long inventaire, qui le pousse à recopier
/// les données ou à ne décrire que le premier commit.
/// </remarks>
public sealed record DigestPromptLimits(int MaxCommits = 200, int MaxMessageChars = 300, int MaxFiles = 25, int MaxAreas = 12)
{
    public static readonly DigestPromptLimits Default = new();
}

/// <summary>
/// Texte exact envoyé au modèle pour un dépôt : déterministe (même historique → même texte, même empreinte),
/// toutes les données encadrées et neutralisées (<see cref="PromptData"/>). C'est ce texte que l'aperçu affiche.
/// </summary>
public static class DigestPromptBuilder
{
    public static string BuildRepositoryView(
        RepositoryActivity activity,
        DigestPeriod period,
        DigestLanguage language,
        DigestPromptLimits limits,
        IReadOnlyList<AiFileDiff>? code = null)
    {
        var data = new StringBuilder();
        data.Append(DigestTexts.Repository(language)).Append(": ").AppendLine(activity.RepositoryName);
        data.Append(DigestTexts.Period(language)).Append(": ").AppendLine(DigestTexts.PeriodRange(period, language));
        if (activity.Branches.Count > 0)
        {
            data.Append(DigestTexts.Branches(language)).Append(": ").AppendLine(string.Join(", ", activity.Branches));
        }

        data.AppendLine(DigestTexts.Statistics(activity.Statistics, language));
        data.AppendLine();

        data.Append(DigestTexts.Commits(language)).AppendLine(":");
        foreach (var commit in activity.Commits.Take(limits.MaxCommits))
        {
            data.Append("- ")
                .Append(commit.AuthoredAtUtc.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(' ')
                .Append(commit.ShortSha).Append(' ')
                .Append(commit.Author).Append(": ")
                .AppendLine(commit.Subject);
            var body = commit.Message.Length > commit.Subject.Length ? commit.Message[commit.Subject.Length..].Trim() : string.Empty;
            if (body.Length > 0)
            {
                var (text, truncated) = (body.Length > limits.MaxMessageChars ? body[..limits.MaxMessageChars] : body, body.Length > limits.MaxMessageChars);
                foreach (var line in text.Split('\n'))
                {
                    data.Append("    ").AppendLine(line.TrimEnd('\r'));
                }

                if (truncated)
                {
                    data.Append("    [").Append(DigestTexts.Truncated(language)).AppendLine("]");
                }
            }
        }

        if (activity.Commits.Count > limits.MaxCommits)
        {
            data.AppendLine(DigestTexts.More(language, activity.Commits.Count - limits.MaxCommits));
        }

        // Zones touchées (dossiers) : la vue d'ensemble ; puis seulement les fichiers les plus modifiés.
        var areas = activity.Files
            .GroupBy(f => Area(f.Path), StringComparer.Ordinal)
            .Select(g => (Area: g.Key, Files: g.Count(), Added: g.Sum(f => f.Added ?? 0), Deleted: g.Sum(f => f.Deleted ?? 0)))
            .OrderByDescending(a => a.Added + a.Deleted)
            .ThenBy(a => a.Area, StringComparer.Ordinal)
            .ToList();
        if (areas.Count > 1)
        {
            data.AppendLine();
            data.Append(DigestTexts.Areas(language)).AppendLine(":");
            foreach (var area in areas.Take(limits.MaxAreas))
            {
                data.Append("- ").Append(area.Area).Append(": ").Append(DigestTexts.FileCount(area.Files, language))
                    .Append(" (+").Append(area.Added).Append("/−").Append(area.Deleted).AppendLine(")");
            }

            if (areas.Count > limits.MaxAreas)
            {
                data.AppendLine(DigestTexts.More(language, areas.Count - limits.MaxAreas));
            }
        }

        data.AppendLine();
        data.Append(DigestTexts.Files(language)).AppendLine(":");
        var files = activity.Files
            .OrderByDescending(f => (f.Added ?? 0) + (f.Deleted ?? 0))
            .ThenBy(f => f.Path, StringComparer.Ordinal)
            .Take(limits.MaxFiles)
            .OrderBy(f => f.Path, StringComparer.Ordinal);
        foreach (var file in files)
        {
            data.Append("- ").Append(file.Path);
            data.Append(file.Added is null ? " (binary)" : $" (+{file.Added}/−{file.Deleted})");
            if (file.Categories.Count > 0)
            {
                data.Append(" [").Append(string.Join(", ", file.Categories)).Append(']');
            }

            data.AppendLine();
        }

        if (activity.Files.Count > limits.MaxFiles)
        {
            data.AppendLine(DigestTexts.More(language, activity.Files.Count - limits.MaxFiles));
        }

        if (code is { Count: > 0 })
        {
            data.AppendLine();
            data.Append(DigestTexts.Code(language)).AppendLine(":");
            foreach (var diff in code)
            {
                data.Append("--- ").Append(diff.Path);
                if (diff.Truncated)
                {
                    data.Append(" [").Append(DigestTexts.Truncated(language)).Append(']');
                }

                data.AppendLine();
                data.AppendLine(diff.Patch.TrimEnd('\n'));
            }
        }

        // Rappel placé après les données : un petit modèle suit d'abord la dernière consigne lue.
        return PromptData.Wrap(PromptData.Neutralize(data.ToString())) + "\n\n" + DigestTexts.SummaryReminder(language);
    }

    /// <summary>Zone d'un fichier : ses deux premiers dossiers (« src/ChangeIntelligence.Agent »), ou « (racine) ».</summary>
    private static string Area(string path)
    {
        var segments = path.Split('/');
        return segments.Length switch
        {
            1 => "(racine)",
            2 => segments[0],
            _ => segments[0] + "/" + segments[1],
        };
    }

    /// <summary>
    /// Données de l'agent OverviewWriter : uniquement les résumés déjà validés (jamais l'historique ni le code).
    /// Ils viennent eux-mêmes d'un modèle, donc de données non fiables : ils sont encadrés comme le reste.
    /// </summary>
    public static string BuildOverviewInput(IReadOnlyList<(string RepositoryName, RepoSummary Summary)> summaries, DigestPeriod period, DigestLanguage language)
    {
        var data = new StringBuilder();
        data.Append(DigestTexts.Period(language)).Append(": ").AppendLine(DigestTexts.PeriodRange(period, language));
        foreach (var (name, summary) in summaries)
        {
            data.AppendLine();
            data.Append(DigestTexts.Repository(language)).Append(": ").AppendLine(name);
            data.AppendLine(summary.Summary);
            foreach (var item in summary.Highlights)
            {
                data.Append("- ").AppendLine(item);
            }

            foreach (var item in summary.Attention)
            {
                data.Append("! ").AppendLine(item);
            }
        }

        return PromptData.Wrap(PromptData.Neutralize(data.ToString())) + "\n\n" + DigestTexts.OverviewReminder(language);
    }

    /// <summary>Empreinte SHA-256 (hexadécimal) des textes envoyés : seule trace conservée du prompt.</summary>
    public static string Hash(IEnumerable<string> texts)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var text in texts)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(text));
            hash.AppendData([0]);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
