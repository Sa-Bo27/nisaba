using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Risk;

namespace ChangeIntelligence.Domain.Digests;

/// <summary>Commit vu pendant la période (auteur : nom seul, jamais l'e-mail).</summary>
public sealed record ActivityCommit(string Sha, string Author, DateTimeOffset AuthoredAtUtc, string Message)
{
    public string ShortSha => Sha.Length > 7 ? Sha[..7] : Sha;

    public string Subject => Message.Split('\n', 2)[0].TrimEnd('\r');
}

/// <summary>Fichier touché pendant la période : lignes cumulées (null si inconnues) et catégories de risque.</summary>
public sealed record ActivityFile(string Path, int? Added, int? Deleted, IReadOnlyList<string> Categories, string? OriginalPath = null)
{
    public FileDelta ToDelta() => new(Path, Added, Deleted, OriginalPath);
}

/// <summary>Passage d'un HEAD à un autre (un événement NewCommit) : sert à relire les diffs si l'utilisateur le demande.</summary>
public sealed record CommitRange(string? FromSha, string ToSha);

/// <summary>Chiffres du rapport, calculés par le code à partir de l'historique : le modèle ne les fournit jamais.</summary>
/// <param name="CommitsTruncated">Vrai si certains commits n'ont pas pu être détaillés (plus de 20 commits arrivés d'un coup).</param>
public sealed record DigestStatistics(
    int Commits,
    IReadOnlyList<string> Authors,
    int Files,
    int Added,
    int Deleted,
    RiskLevel? MaxRisk,
    bool CommitsTruncated)
{
    public static readonly DigestStatistics Empty = new(0, [], 0, 0, 0, null, false);
}

/// <summary>Activité d'un dépôt sur une période, reconstituée à partir des événements enregistrés.</summary>
public sealed record RepositoryActivity(
    long RepositoryId,
    string RepositoryName,
    IReadOnlyList<string> Branches,
    IReadOnlyList<ActivityCommit> Commits,
    IReadOnlyList<ActivityFile> Files,
    IReadOnlyList<CommitRange> Ranges,
    DigestStatistics Statistics)
{
    public bool IsEmpty => Commits.Count == 0 && Ranges.Count == 0;

    /// <summary>
    /// Agrège les événements <see cref="EventType.NewCommit"/> (commits, fichiers, risque) et
    /// <see cref="EventType.BranchChanged"/> (branches) d'un dépôt. Un commit vu deux fois n'est compté qu'une fois.
    /// </summary>
    public static RepositoryActivity From(long repositoryId, string repositoryName, IEnumerable<ChangeEvent> events)
    {
        var ordered = events.OrderBy(e => e.DetectedAtUtc).ToList();
        var commits = new Dictionary<string, ActivityCommit>(StringComparer.OrdinalIgnoreCase);
        var files = new Dictionary<string, (int? Added, int? Deleted, HashSet<string> Categories, string? OriginalPath)>(StringComparer.Ordinal);
        var branches = new List<string>();
        var ranges = new List<CommitRange>();
        var truncated = false;
        int added = 0, deleted = 0;
        RiskLevel? maxRisk = null;

        foreach (var evt in ordered)
        {
            if (evt.Type == EventType.BranchChanged && !string.IsNullOrEmpty(evt.AfterValue) && !branches.Contains(evt.AfterValue))
            {
                branches.Add(evt.AfterValue);
            }

            if (evt.Type != EventType.NewCommit || string.IsNullOrEmpty(evt.AfterValue))
            {
                continue;
            }

            ranges.Add(new CommitRange(string.IsNullOrEmpty(evt.BeforeValue) ? null : evt.BeforeValue, evt.AfterValue));
            if (evt.Commits is { } log)
            {
                truncated |= log.Truncated;
                foreach (var commit in log.Commits)
                {
                    commits.TryAdd(commit.Sha, new ActivityCommit(commit.Sha, commit.Author, commit.AuthoredAtUtc, commit.Message));
                }
            }

            if (evt.Risk is { } risk)
            {
                added += risk.Added;
                deleted += risk.Deleted;
                maxRisk = maxRisk is null || risk.Level > maxRisk ? risk.Level : maxRisk;
                foreach (var file in risk.ImpactedFiles)
                {
                    if (files.TryGetValue(file.Path, out var existing))
                    {
                        existing.Categories.UnionWith(file.Categories);
                        files[file.Path] = (Sum(existing.Added, file.Added), Sum(existing.Deleted, file.Deleted), existing.Categories, existing.OriginalPath ?? file.OriginalPath);
                    }
                    else
                    {
                        files[file.Path] = (file.Added, file.Deleted, new HashSet<string>(file.Categories, StringComparer.OrdinalIgnoreCase), file.OriginalPath);
                    }
                }
            }
        }

        var commitList = commits.Values.OrderBy(c => c.AuthoredAtUtc).ThenBy(c => c.Sha, StringComparer.Ordinal).ToList();
        var fileList = files
            .Select(f => new ActivityFile(f.Key, f.Value.Added, f.Value.Deleted, [.. f.Value.Categories.Order(StringComparer.OrdinalIgnoreCase)], f.Value.OriginalPath))
            .OrderBy(f => f.Path, StringComparer.Ordinal)
            .ToList();
        var authors = commitList.Select(c => c.Author).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();

        return new RepositoryActivity(
            repositoryId,
            repositoryName,
            branches,
            commitList,
            fileList,
            ranges,
            new DigestStatistics(commitList.Count, authors, fileList.Count, added, deleted, maxRisk, truncated));

        static int? Sum(int? a, int? b) => a is null || b is null ? null : a + b;
    }
}
