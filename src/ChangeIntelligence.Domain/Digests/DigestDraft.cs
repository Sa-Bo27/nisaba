namespace ChangeIntelligence.Domain.Digests;

/// <summary>Bornes des textes d'un rapport (sortie du modèle comme modifications de l'utilisateur).</summary>
public static class DigestLimits
{
    public const int SubjectMaxLength = 200;
    public const int OverviewMaxLength = 4_000;
    public const int SummaryMaxLength = 6_000;
    public const int MaxItems = 15;
    public const int ItemMaxLength = 500;
}

/// <summary>Résumé d'un dépôt produit par le modèle (RepoSummarizer), après validation.</summary>
public sealed record RepoSummary(string Summary, IReadOnlyList<string> Highlights, IReadOnlyList<string> Attention)
{
    /// <summary>Nettoie (espaces, éléments vides) et vérifie les bornes ; null + erreur si la sortie est inutilisable.</summary>
    public static RepoSummary? Normalize(string? summary, IEnumerable<string?>? highlights, IEnumerable<string?>? attention, out string? error)
    {
        var text = summary?.Trim() ?? string.Empty;
        var items = Items(highlights);
        var points = Items(attention);
        error = text.Length == 0 ? "résumé vide"
            : text.Length > DigestLimits.SummaryMaxLength ? "résumé trop long"
            : items.Count > DigestLimits.MaxItems || points.Count > DigestLimits.MaxItems ? "trop d'éléments"
            : items.Concat(points).Any(i => i.Length > DigestLimits.ItemMaxLength) ? "élément trop long"
            : null;
        return error is null ? new RepoSummary(text, items, points) : null;
    }

    /// <summary>Éléments non vides, sans doublon (un petit modèle répète parfois la même ligne).</summary>
    internal static List<string> Items(IEnumerable<string?>? values) =>
        [.. (values ?? []).Select(v => v?.Trim() ?? string.Empty).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
}

/// <summary>Objet de l'email et synthèse globale produits par le modèle (OverviewWriter), après validation.</summary>
public sealed record DigestOverview(string Subject, string Overview)
{
    public static DigestOverview? Normalize(string? subject, string? overview, out string? error)
    {
        var s = subject?.Trim() ?? string.Empty;
        var o = overview?.Trim() ?? string.Empty;
        error = DigestDraft.ValidateSubject(s) ?? (o.Length == 0 ? "synthèse vide" : o.Length > DigestLimits.OverviewMaxLength ? "synthèse trop longue" : null);
        return error is null ? new DigestOverview(s, o) : null;
    }
}

/// <summary>Section d'un dépôt dans le rapport : texte modifiable, chiffres calculés par le code (en lecture seule).</summary>
/// <param name="Generated">Faux si le modèle n'a pas pu produire le résumé : l'utilisateur doit le compléter.</param>
public sealed record DigestSection(
    long RepositoryId,
    string RepositoryName,
    string Summary,
    IReadOnlyList<string> Highlights,
    IReadOnlyList<string> Attention,
    DigestStatistics Statistics,
    bool Generated = true);

/// <summary>Brouillon d'un rapport, modifiable par l'utilisateur avant export vers son client mail.</summary>
public sealed record DigestDraft(string Subject, string Overview, IReadOnlyList<DigestSection> Sections)
{
    public static string? ValidateSubject(string subject) =>
        subject.Length == 0 ? "objet vide"
        : subject.Length > DigestLimits.SubjectMaxLength ? $"objet limité à {DigestLimits.SubjectMaxLength} caractères"
        // Un retour à la ligne dans l'objet permettrait d'ajouter des en-têtes à l'email.
        : subject.Any(char.IsControl) ? "l'objet ne peut pas contenir de retour à la ligne"
        : null;

    /// <summary>Erreurs d'un brouillon modifié par l'utilisateur (vide si valide).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (ValidateSubject(Subject) is { } subjectError)
        {
            errors.Add(subjectError);
        }

        if (Overview.Length > DigestLimits.OverviewMaxLength)
        {
            errors.Add($"synthèse limitée à {DigestLimits.OverviewMaxLength} caractères");
        }

        if (Sections.Count == 0)
        {
            errors.Add("le rapport ne contient aucun dépôt");
        }

        foreach (var section in Sections)
        {
            if (section.Summary.Length > DigestLimits.SummaryMaxLength)
            {
                errors.Add($"{section.RepositoryName} : résumé limité à {DigestLimits.SummaryMaxLength} caractères");
            }

            if (section.Highlights.Count > DigestLimits.MaxItems || section.Attention.Count > DigestLimits.MaxItems
                || section.Highlights.Concat(section.Attention).Any(i => i.Length > DigestLimits.ItemMaxLength))
            {
                errors.Add($"{section.RepositoryName} : au plus {DigestLimits.MaxItems} éléments de {DigestLimits.ItemMaxLength} caractères par liste");
            }
        }

        return errors;
    }

    /// <summary>Applique les textes modifiés par l'utilisateur ; les chiffres et la liste des dépôts ne changent pas.</summary>
    public DigestDraft WithEdits(string subject, string overview, IReadOnlyList<SectionEdit> edits)
    {
        var byId = edits.ToDictionary(e => e.RepositoryId);
        return new DigestDraft(
            subject.Trim(),
            overview.Trim(),
            [.. Sections.Select(s => byId.TryGetValue(s.RepositoryId, out var edit)
                ? s with
                {
                    Summary = edit.Summary.Trim(),
                    Highlights = RepoSummary.Items(edit.Highlights),
                    Attention = RepoSummary.Items(edit.Attention),
                }
                : s)]);
    }
}

public static class DigestDraftExtensions
{
    /// <summary>Résumé produit de nouveau pour un dépôt (réessai) : texte remplacé, section marquée comme générée.</summary>
    public static DigestDraft WithRegeneratedSection(this DigestDraft draft, long repositoryId, RepoSummary summary) =>
        draft with
        {
            Sections = [.. draft.Sections.Select(s => s.RepositoryId == repositoryId
                ? s with { Summary = summary.Summary, Highlights = summary.Highlights, Attention = summary.Attention, Generated = true }
                : s)],
        };
}

/// <summary>Modification d'une section par l'utilisateur.</summary>
public sealed record SectionEdit(long RepositoryId, string Summary, IReadOnlyList<string> Highlights, IReadOnlyList<string> Attention);
