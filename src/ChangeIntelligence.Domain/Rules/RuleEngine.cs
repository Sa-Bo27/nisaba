using System.Globalization;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Domain.Risk;

namespace ChangeIntelligence.Domain.Rules;

/// <summary>
/// Évalue les règles sur les événements d'un cycle. Logique pure : aucune dépendance à Git, au disque
/// ou à l'horloge ; la persistance se charge d'écarter les doublons non acquittés.
/// </summary>
public sealed class RuleEngine(RuleSet rules)
{
    private static readonly HashSet<EventType> FileChanges =
    [
        EventType.FileAdded,
        EventType.FileModified,
        EventType.FileDeleted,
        EventType.FileRenamed,
        EventType.FileUntracked,
        EventType.FileConflicted,
    ];

    private readonly HashSet<string> _protectedBranches = new(rules.ProtectedBranches, StringComparer.OrdinalIgnoreCase);
    private readonly List<GlobPattern> _sensitive = [.. rules.SensitivePatterns.Select(p => new GlobPattern(p))];

    public RuleSet Rules { get; } = rules;

    public bool IsProtectedBranch(string? branch) => branch is not null && _protectedBranches.Contains(branch);

    /// <param name="currentBranch">Branche du dépôt après le cycle ; null en detached HEAD.</param>
    /// <param name="workingTree">Snapshot du cycle, avec le risque des changements en cours s'il a été évalué.</param>
    public IReadOnlyList<RuleAlert> Evaluate(
        string repositoryPath, string? currentBranch, IReadOnlyList<ChangeEvent> events, RepositorySnapshot? workingTree = null)
    {
        var alerts = new List<RuleAlert>();
        for (var i = 0; i < events.Count; i++)
        {
            var evt = events[i];

            if (Rules.ProtectedBranchesEnabled && evt.Type == EventType.NewCommit
                && currentBranch is not null && _protectedBranches.Contains(currentBranch) && evt.AfterValue is { } head)
            {
                var subject = evt.Commits?.Commits.FirstOrDefault()?.Subject;
                alerts.Add(Alert(evt, i, RuleCodes.ProtectedBranchCommit, AlertSeverity.Warning, head, new()
                {
                    ["branch"] = currentBranch,
                    ["sha"] = head,
                    ["commits"] = (evt.Commits?.Commits.Count ?? 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ["subject"] = subject ?? string.Empty,
                }));
            }

            if (Rules.HighRiskEnabled && evt.Type == EventType.NewCommit && evt.Risk is { Level: RiskLevel.High } commitRisk && evt.AfterValue is { } riskyHead)
            {
                alerts.Add(Alert(evt, i, RuleCodes.HighRiskChange, AlertSeverity.Warning, riskyHead, RiskValues(commitRisk, riskyHead)));
            }

            if (Rules.MergeConflictsEnabled && evt.Type == EventType.FileConflicted && evt.FilePath is { } conflicted)
            {
                alerts.Add(Alert(evt, i, RuleCodes.MergeConflict, AlertSeverity.Warning, conflicted, new() { ["file"] = conflicted }));
            }

            if (Rules.SensitiveFilesEnabled && FileChanges.Contains(evt.Type) && evt.FilePath is { } path
                && _sensitive.FirstOrDefault(p => p.IsMatch(path)) is { } pattern)
            {
                alerts.Add(Alert(evt, i, RuleCodes.SensitiveFile, AlertSeverity.Critical, path, new()
                {
                    ["file"] = path,
                    ["change"] = evt.Type.ToString(),
                    ["pattern"] = pattern.Pattern,
                }));
            }
        }

        // Travail en cours à risque élevé : une alerte par commit de départ. Après acquittement, elle ne revient
        // qu'en repartant d'un nouveau commit, pas à chaque fichier modifié.
        if (Rules.HighRiskEnabled && workingTree?.Risk is { Level: RiskLevel.High } pending)
        {
            var key = $"working-tree:{workingTree.HeadCommit ?? "initial"}";
            alerts.Add(new RuleAlert(repositoryPath, workingTree.CapturedAtUtc, RuleCodes.HighRiskChange, AlertSeverity.Warning, key,
                RiskValues(pending, workingTree.HeadCommit)));
        }

        return alerts;
    }

    private static Dictionary<string, string> RiskValues(RiskAssessment risk, string? sha) => new()
    {
        ["kind"] = risk.Kind.ToString(),
        ["score"] = risk.Score.ToString(CultureInfo.InvariantCulture),
        ["files"] = risk.Files.ToString(CultureInfo.InvariantCulture),
        ["lines"] = (risk.Added + risk.Deleted).ToString(CultureInfo.InvariantCulture),
        ["factors"] = string.Join(',', risk.Factors.OrderByDescending(f => f.Points).Select(f =>
            f.Code == RiskFactorCodes.Category ? $"{f.Code}:{f.Values["category"]}" : f.Code)),
        ["sha"] = sha ?? string.Empty,
    };

    /// <summary>Collecte en échec depuis assez longtemps : une alerte par épisode (l'appelant suit l'épisode).</summary>
    public RuleAlert? EvaluateFailure(string repositoryPath, DateTimeOffset failingSinceUtc, DateTimeOffset nowUtc, string error)
    {
        if (!Rules.CollectionFailuresEnabled || nowUtc - failingSinceUtc < TimeSpan.FromMinutes(Rules.CollectionFailureMinutes))
        {
            return null;
        }

        return new RuleAlert(repositoryPath, nowUtc, RuleCodes.CollectionFailing, AlertSeverity.Warning, "collection", new Dictionary<string, string>
        {
            ["minutes"] = ((int)(nowUtc - failingSinceUtc).TotalMinutes).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["since"] = failingSinceUtc.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            ["error"] = error,
        });
    }

    private static RuleAlert Alert(ChangeEvent evt, int index, string rule, AlertSeverity severity, string key, Dictionary<string, string> values) =>
        new(evt.RepositoryPath, evt.DetectedAtUtc, rule, severity, key, values, index);
}
