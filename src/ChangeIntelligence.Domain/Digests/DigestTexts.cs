using ChangeIntelligence.Domain.Risk;

namespace ChangeIntelligence.Domain.Digests;

/// <summary>Libellés fixes du prompt et de l'email, dans la langue du rapport.</summary>
public static class DigestTexts
{
    public static string Repository(DigestLanguage l) => l == DigestLanguage.Fr ? "Dépôt" : "Repository";

    public static string Period(DigestLanguage l) => l == DigestLanguage.Fr ? "Période" : "Period";

    public static string Branches(DigestLanguage l) => l == DigestLanguage.Fr ? "Branches" : "Branches";

    public static string Commits(DigestLanguage l) => l == DigestLanguage.Fr ? "Commits" : "Commits";

    public static string Files(DigestLanguage l) => l == DigestLanguage.Fr ? "Principaux fichiers modifiés" : "Main changed files";

    public static string Areas(DigestLanguage l) => l == DigestLanguage.Fr ? "Zones modifiées" : "Changed areas";

    public static string FileCount(int count, DigestLanguage l) => l == DigestLanguage.Fr
        ? $"{count} fichier{(count > 1 ? "s" : "")}"
        : $"{count} file{(count == 1 ? "" : "s")}";

    public static string SummaryReminder(DigestLanguage l) => l == DigestLanguage.Fr
        ? "Résume en français tout le travail de la période ci-dessus (l'ensemble des commits, regroupés par thème), en JSON."
        : "Summarize in English all the work of the period above (all the commits, grouped by theme), as JSON.";

    public static string OverviewReminder(DigestLanguage l) => l == DigestLanguage.Fr
        ? "Rédige en français l'objet et la synthèse de ces résumés, en JSON."
        : "Write in English the subject and overview of these summaries, as JSON.";

    public static string Code(DigestLanguage l) => l == DigestLanguage.Fr ? "Extraits de code (diff)" : "Code excerpts (diff)";

    public static string Highlights(DigestLanguage l) => l == DigestLanguage.Fr ? "Faits marquants" : "Highlights";

    public static string Attention(DigestLanguage l) => l == DigestLanguage.Fr ? "Points d'attention" : "Points of attention";

    public static string Truncated(DigestLanguage l) => l == DigestLanguage.Fr ? "tronqué" : "truncated";

    public static string More(DigestLanguage l, int count) => l == DigestLanguage.Fr ? $"… et {count} de plus" : $"… and {count} more";

    public static string Overview(DigestLanguage l) => l == DigestLanguage.Fr ? "Synthèse" : "Overview";

    public static string Footer(DigestLanguage l) => l == DigestLanguage.Fr
        ? "Rapport préparé avec Nisaba (modèle d'IA local) et relu avant envoi."
        : "Report prepared with Nisaba (local AI model) and reviewed before sending.";

    public static string PeriodRange(DigestPeriod period, DigestLanguage l)
    {
        // ToUtc est exclu : on affiche le dernier jour inclus.
        var last = period.ToUtc.AddTicks(-1);
        var from = period.FromUtc.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var to = last.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        return from == to ? from : l == DigestLanguage.Fr ? $"du {from} au {to}" : $"from {from} to {to}";
    }

    public static string DefaultSubject(IReadOnlyList<string> repositories, DigestPeriod period, DigestLanguage l)
    {
        var names = repositories.Count <= 3 ? string.Join(", ", repositories) : $"{repositories.Count} " + (l == DigestLanguage.Fr ? "dépôts" : "repositories");
        return l == DigestLanguage.Fr
            ? $"Activité {names} — {PeriodRange(period, l)}"
            : $"Activity {names} — {PeriodRange(period, l)}";
    }

    public static string Unavailable(DigestLanguage l) => l == DigestLanguage.Fr
        ? "Résumé indisponible : à compléter avant l'envoi."
        : "Summary unavailable: please complete it before sending.";

    public static string Statistics(DigestStatistics s, DigestLanguage l)
    {
        var parts = new List<string>
        {
            l == DigestLanguage.Fr ? $"{s.Commits} commit{(s.Commits > 1 ? "s" : "")}" : $"{s.Commits} commit{(s.Commits == 1 ? "" : "s")}",
            l == DigestLanguage.Fr ? $"{s.Files} fichier{(s.Files > 1 ? "s" : "")}" : $"{s.Files} file{(s.Files == 1 ? "" : "s")}",
            $"+{s.Added} / −{s.Deleted}",
        };
        if (s.Authors.Count > 0)
        {
            parts.Add((l == DigestLanguage.Fr ? "auteurs : " : "authors: ") + string.Join(", ", s.Authors));
        }

        if (s.MaxRisk is { } risk)
        {
            parts.Add((l == DigestLanguage.Fr ? "risque max : " : "max risk: ") + Risk(risk, l));
        }

        return string.Join(" · ", parts);
    }

    public static string Risk(RiskLevel level, DigestLanguage l) => (level, l) switch
    {
        (RiskLevel.Low, DigestLanguage.Fr) => "faible",
        (RiskLevel.Medium, DigestLanguage.Fr) => "moyen",
        (RiskLevel.High, DigestLanguage.Fr) => "élevé",
        (RiskLevel.Low, _) => "low",
        (RiskLevel.Medium, _) => "medium",
        _ => "high",
    };
}
