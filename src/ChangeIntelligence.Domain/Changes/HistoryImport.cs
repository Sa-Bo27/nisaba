namespace ChangeIntelligence.Domain.Changes;

/// <summary>Commit lu dans l'historique Git existant, avec son premier parent (null pour le premier commit du dépôt).</summary>
public sealed record HistoricalCommit(CommitInfo Commit, string? ParentSha);

/// <summary>
/// Import de l'historique Git (D35). L'agent n'enregistre normalement que ce qu'il voit arriver ; au premier passage
/// sur un dépôt, les commits récents sont importés comme s'ils avaient été vus à leur date, pour que les rapports
/// d'une période passée soient complets dès l'installation.
/// </summary>
public static class HistoryImport
{
    /// <summary>Début du résumé des événements importés : les distingue des commits vus arriver.</summary>
    public const string SummaryPrefix = "Importé de l'historique Git : ";

    /// <summary>Longueur maximale de l'objet du commit dans le résumé (le message complet reste dans le détail).</summary>
    public const int MaxSubjectLength = 200;

    /// <summary>
    /// Un événement <see cref="EventType.NewCommit"/> par commit, daté de sa date d'auteur (le moment du travail),
    /// du plus ancien au plus récent. Les commits déjà enregistrés (<paramref name="knownShas"/>) sont ignorés.
    /// <c>BeforeValue</c> / <c>AfterValue</c> donnent le parent et le commit : le rapport peut relire le code de
    /// chaque commit comme pour un commit vu arriver.
    /// </summary>
    public static IReadOnlyList<ChangeEvent> ToEvents(
        string repositoryPath, IEnumerable<HistoricalCommit> commits, IReadOnlySet<string> knownShas) =>
        [.. commits
            .Where(c => !knownShas.Contains(c.Commit.Sha))
            .DistinctBy(c => c.Commit.Sha, StringComparer.Ordinal)
            .OrderBy(c => c.Commit.AuthoredAtUtc)
            .ThenBy(c => c.Commit.Sha, StringComparer.Ordinal)
            .Select(c => new ChangeEvent(
                repositoryPath,
                c.Commit.AuthoredAtUtc,
                EventType.NewCommit,
                SummaryPrefix + Shorten(c.Commit.Subject),
                c.ParentSha,
                c.Commit.Sha,
                Commits: new CommitLog([c.Commit], Truncated: false)))];

    private static string Shorten(string subject) =>
        subject.Length <= MaxSubjectLength ? subject : subject[..MaxSubjectLength] + "…";
}
