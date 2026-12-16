using System.Net;
using System.Text;

namespace ChangeIntelligence.Domain.Digests;

/// <summary>Contenu d'un email prêt à être exporté (texte brut et HTML équivalents).</summary>
public sealed record EmailContent(string Subject, string PlainText, string Html);

/// <summary>
/// Met en forme un rapport validé. Le HTML suit un gabarit fixe où chaque texte est échappé :
/// aucun HTML venant du modèle ou de l'utilisateur n'est jamais interprété, et il n'y a ni image ni lien externe.
/// </summary>
public static class DigestEmailComposer
{
    public static EmailContent Compose(DigestDraft draft, DigestPeriod period, DigestLanguage language, string? subjectPrefix)
    {
        var subject = string.IsNullOrWhiteSpace(subjectPrefix) ? draft.Subject : $"{subjectPrefix.Trim()} {draft.Subject}";
        return new EmailContent(subject, PlainText(draft, period, language), Html(draft, period, language));
    }

    private static string PlainText(DigestDraft draft, DigestPeriod period, DigestLanguage language)
    {
        var text = new StringBuilder();
        text.Append(DigestTexts.Period(language)).Append(" : ").AppendLine(DigestTexts.PeriodRange(period, language));
        text.AppendLine();
        if (draft.Overview.Length > 0)
        {
            text.AppendLine(draft.Overview);
            text.AppendLine();
        }

        foreach (var section in draft.Sections)
        {
            text.AppendLine(section.RepositoryName);
            text.AppendLine(new string('=', Math.Min(60, Math.Max(3, section.RepositoryName.Length))));
            text.AppendLine(DigestTexts.Statistics(section.Statistics, language));
            text.AppendLine();
            if (section.Summary.Length > 0)
            {
                text.AppendLine(section.Summary);
                text.AppendLine();
            }

            List(text, DigestTexts.Highlights(language), section.Highlights);
            List(text, DigestTexts.Attention(language), section.Attention);
        }

        text.AppendLine("--");
        text.AppendLine(DigestTexts.Footer(language));
        return text.ToString().Replace("\r\n", "\n", StringComparison.Ordinal);

        static void List(StringBuilder text, string title, IReadOnlyList<string> items)
        {
            if (items.Count == 0)
            {
                return;
            }

            text.Append(title).AppendLine(" :");
            foreach (var item in items)
            {
                text.Append("  - ").AppendLine(item);
            }

            text.AppendLine();
        }
    }

    private static string Html(DigestDraft draft, DigestPeriod period, DigestLanguage language)
    {
        var html = new StringBuilder();
        html.Append("<!DOCTYPE html><html lang=\"").Append(language == DigestLanguage.Fr ? "fr" : "en").Append("\"><head><meta charset=\"utf-8\"></head>");
        html.Append("<body style=\"font-family:Segoe UI,Arial,sans-serif;font-size:14px;color:#1f2933;line-height:1.5\">");
        html.Append("<p style=\"color:#52606d\">").Append(E(DigestTexts.Period(language))).Append(" : ").Append(E(DigestTexts.PeriodRange(period, language))).Append("</p>");
        if (draft.Overview.Length > 0)
        {
            html.Append("<h2 style=\"font-size:18px\">").Append(E(DigestTexts.Overview(language))).Append("</h2>");
            Paragraphs(html, draft.Overview);
        }

        foreach (var section in draft.Sections)
        {
            html.Append("<h2 style=\"font-size:17px;margin-top:24px\">").Append(E(section.RepositoryName)).Append("</h2>");
            html.Append("<p style=\"color:#52606d;font-size:12px\">").Append(E(DigestTexts.Statistics(section.Statistics, language))).Append("</p>");
            Paragraphs(html, section.Summary);
            List(html, DigestTexts.Highlights(language), section.Highlights);
            List(html, DigestTexts.Attention(language), section.Attention);
        }

        html.Append("<hr style=\"border:none;border-top:1px solid #d9e2ec\"><p style=\"color:#7b8794;font-size:12px\">")
            .Append(E(DigestTexts.Footer(language))).Append("</p></body></html>");
        return html.ToString();

        static void Paragraphs(StringBuilder html, string text)
        {
            foreach (var paragraph in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                html.Append("<p>").Append(E(paragraph).Replace("\n", "<br>", StringComparison.Ordinal)).Append("</p>");
            }
        }

        static void List(StringBuilder html, string title, IReadOnlyList<string> items)
        {
            if (items.Count == 0)
            {
                return;
            }

            html.Append("<p style=\"margin-bottom:4px\"><strong>").Append(E(title)).Append("</strong></p><ul style=\"margin-top:0\">");
            foreach (var item in items)
            {
                html.Append("<li>").Append(E(item)).Append("</li>");
            }

            html.Append("</ul>");
        }
    }

    private static string E(string value) => WebUtility.HtmlEncode(value);
}
