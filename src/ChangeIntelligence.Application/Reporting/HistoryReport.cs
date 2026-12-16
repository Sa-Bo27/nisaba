using ChangeIntelligence.Application.Monitoring;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Common;
using ChangeIntelligence.Domain.Monitoring;

namespace ChangeIntelligence.Application.Reporting;

/// <summary>
/// Bilan de l'historique sur une période : partagé par <c>--report</c> (texte) et <c>/api/report</c> (JSON).
/// Les points d'attention sont des codes avec valeurs : chaque interface les formule dans sa langue.
/// </summary>
public sealed record HistoryReport(
    DateTimeOffset SinceUtc,
    DateTimeOffset UntilUtc,
    RunSummary? Runs,
    int EventCount,
    IReadOnlyList<TypeCount> EventTypes,
    IReadOnlyList<RepositoryActivity> Repositories,
    IReadOnlyList<RewriteBurst> RewriteBursts,
    IReadOnlyList<FailureItem> Failures,
    VolumeInfo Volumes,
    IReadOnlyList<ChangeEvent> LatestEvents,
    IReadOnlyList<AttentionItem> Attention)
{
    private const int MaxRows = 100_000;

    /// <summary>Au-delà de ce nombre d'événements « modifié à nouveau », un fichier est signalé comme faux positif probable.</summary>
    public const int RewriteBurstThreshold = 10;

    /// <summary>En dessous de ce taux de couverture, les interruptions deviennent un point d'attention.</summary>
    public const double CoverageWarningThreshold = 0.9;

    /// <param name="volumes">Taille de la base et des logs, mesurée par l'hôte qui connaît leurs fichiers.</param>
    public static async Task<HistoryReport> BuildAsync(
        IChangeHistory history, MonitoringSettings settings, VolumeInfo volumes, TimeSpan period, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var since = now - period;
        var runs = await history.GetRunsAsync(since, MaxRows, cancellationToken).ConfigureAwait(false);
        var events = await history.GetEventsAsync(since, MaxRows, cancellationToken).ConfigureAwait(false);
        var attention = new List<AttentionItem>();

        var coverageStart = await RunMath.CoverageStartAsync(history, since, cancellationToken).ConfigureAwait(false);

        var runSummary = SummarizeRuns(runs, settings, coverageStart, now, attention);
        var repositories = SummarizeRepositories(events, attention);
        var bursts = FindRewriteBursts(events, attention);
        var failures = events.Where(e => e.Type == EventType.ProbeFailed)
            .Select(e => new FailureItem(e.DetectedAtUtc, e.RepositoryPath, Path.GetFileName(e.RepositoryPath), e.AfterValue))
            .ToList();
        if (failures.Count > 0)
        {
            attention.Add(new AttentionItem(AttentionCodes.ProbeFailures, new() { ["count"] = failures.Count }));
        }

        return new HistoryReport(
            since,
            now,
            runSummary,
            events.Count,
            [.. events.GroupBy(e => e.Type).Select(g => new TypeCount(g.Key, g.Count())).OrderByDescending(t => t.Count)],
            repositories,
            bursts,
            failures,
            volumes,
            [.. events.Take(20)],
            attention);
    }

    private static RunSummary? SummarizeRuns(
        IReadOnlyList<AgentRun> runs, MonitoringSettings settings, DateTimeOffset since, DateTimeOffset now, List<AttentionItem> attention)
    {
        if (runs.Count == 0)
        {
            attention.Add(new AttentionItem(AttentionCodes.NoRuns, []));
            return null;
        }

        var ordered = runs.OrderBy(r => r.StartedAtUtc).ToList();

        var plausible = RunMath.PlausibleMax(settings, ordered[^1].RepositoryCount);
        var durations = ordered.Select(r => r.FinishedAtUtc - r.StartedAtUtc).ToList();
        var measured = durations.Where(d => d <= plausible).Select(d => d.TotalMilliseconds).Order().ToList();

        var gapThreshold = RunMath.GapThreshold(settings);
        var gaps = RunMath.FindGaps(ordered, since, now, gapThreshold);
        var inactive = TimeSpan.FromTicks(gaps.Sum(g => (g.ToUtc - g.FromUtc).Ticks));
        var coverage = 1 - (inactive / (now - since));

        if (coverage < CoverageWarningThreshold)
        {
            attention.Add(new AttentionItem(AttentionCodes.LowCoverage, new() { ["coverage"] = coverage }));
        }

        var failedRuns = runs.Count(r => r.Status == AgentRunStatus.Failed);
        if (failedRuns > 0)
        {
            attention.Add(new AttentionItem(AttentionCodes.FailedRuns, new() { ["count"] = failedRuns }));
        }

        return new RunSummary(
            runs.Count,
            ordered[0].StartedAtUtc,
            ordered[^1].StartedAtUtc,
            runs.GroupBy(r => r.Status).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count()),
            measured.Count > 0 ? RunMath.Percentile(measured, 0.5) : null,
            measured.Count > 0 ? RunMath.Percentile(measured, 0.95) : null,
            measured.Count > 0 ? measured[^1] : null,
            durations.Count - measured.Count,
            plausible.TotalSeconds,
            ordered[^1].RepositoryCount,
            coverage,
            gapThreshold.TotalSeconds,
            gaps.Count,
            inactive.TotalSeconds,
            [.. gaps.OrderByDescending(g => g.ToUtc - g.FromUtc).Take(3)]);
    }

    private static List<RepositoryActivity> SummarizeRepositories(IReadOnlyList<ChangeEvent> events, List<AttentionItem> attention)
    {
        var activity = new List<RepositoryActivity>();
        foreach (var repository in events.GroupBy(e => e.RepositoryPath, PathUtilities.Comparer).OrderByDescending(g => g.Count()))
        {
            int Count(EventType type) => repository.Count(e => e.Type == type);
            var item = new RepositoryActivity(
                repository.Key,
                Path.GetFileName(repository.Key),
                repository.Count(),
                Count(EventType.NewCommit),
                Count(EventType.BranchChanged),
                repository.Count(e => e.FilePath is not null),
                Count(EventType.ProbeFailed),
                Count(EventType.FirstObserved));
            activity.Add(item);

            if (item.FirstObserved > 1)
            {
                attention.Add(new AttentionItem(AttentionCodes.DuplicateFirstObserved, new() { ["repository"] = item.Name, ["count"] = item.FirstObserved }));
            }
        }

        return activity;
    }

    private static List<RewriteBurst> FindRewriteBursts(IReadOnlyList<ChangeEvent> events, List<AttentionItem> attention)
    {
        // « Modifié à nouveau » : statut inchangé (avant = après), seule l'empreinte date/taille a bougé.
        var bursts = events
            .Where(e => e.Type == EventType.FileModified && e.FilePath is not null && e.BeforeValue is not null && e.BeforeValue == e.AfterValue)
            .GroupBy(e => (e.RepositoryPath, e.FilePath))
            .Where(g => g.Count() >= RewriteBurstThreshold)
            .OrderByDescending(g => g.Count())
            .Select(g => new RewriteBurst(g.Key.RepositoryPath, Path.GetFileName(g.Key.RepositoryPath), g.Key.FilePath!, g.Count()))
            .ToList();
        if (bursts.Count > 0)
        {
            attention.Add(new AttentionItem(AttentionCodes.RewriteBursts, new() { ["count"] = bursts.Count }));
        }

        return bursts;
    }
}

public sealed record RunSummary(
    int Count,
    DateTimeOffset FirstUtc,
    DateTimeOffset LastUtc,
    IReadOnlyDictionary<AgentRunStatus, int> Statuses,
    double? MedianMs,
    double? P95Ms,
    double? MaxMs,
    int StretchedBySleep,
    double PlausibleMaxSeconds,
    int RepositoryCount,
    double Coverage,
    double GapThresholdSeconds,
    int GapCount,
    double InactiveSeconds,
    IReadOnlyList<Gap> LongestGaps);

public sealed record Gap(DateTimeOffset FromUtc, DateTimeOffset ToUtc);

public sealed record TypeCount(EventType Type, int Count);

public sealed record RepositoryActivity(string Path, string Name, int Total, int Commits, int BranchChanges, int FileEvents, int Failures, int FirstObserved);

public sealed record RewriteBurst(string RepositoryPath, string RepositoryName, string FilePath, int Count);

public sealed record FailureItem(DateTimeOffset DetectedAtUtc, string RepositoryPath, string RepositoryName, string? Error);

public sealed record VolumeInfo(long DatabaseBytes, long LogBytes, int LogFiles, string? LastResourceLine);

/// <param name="Code">Voir <see cref="AttentionCodes"/>.</param>
public sealed record AttentionItem(string Code, Dictionary<string, object> Values);

public static class AttentionCodes
{
    public const string NoRuns = "noRuns";
    public const string LowCoverage = "lowCoverage";
    public const string FailedRuns = "failedRuns";
    public const string DuplicateFirstObserved = "duplicateFirstObserved";
    public const string RewriteBursts = "rewriteBursts";
    public const string ProbeFailures = "probeFailures";
}
