using ChangeIntelligence.Application.Monitoring;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Monitoring;

namespace ChangeIntelligence.Application.Reporting;

/// <summary>Démarrages et arrêts de l'agent sur la période.</summary>
/// <param name="Unclean">Arrêts non propres : plantage, arrêt forcé ou poste éteint sans fermeture de session.</param>
/// <param name="MedianSessionHours">Durée médiane des sessions terminées ; null s'il n'y en a aucune.</param>
public sealed record SessionSummary(
    int Starts,
    int Unclean,
    double? MedianSessionHours,
    DateTimeOffset? LastUncleanUtc,
    string? CurrentVersion,
    DateTimeOffset? RunningSinceUtc);

/// <summary>Durée et issue des cycles. Les cycles allongés par une mise en veille sont exclus des durées.</summary>
public sealed record CycleSummary(int Runs, double P50Ms, double P95Ms, double MaxMs, double FailedRate, double PartialRate, int ExcludedFromDurations);

/// <param name="FailureRate">Part des collectes en échec (délai dépassé compris).</param>
/// <param name="LongestFailingHours">Plus longue suite d'heures consécutives où toutes les collectes ont échoué.</param>
public sealed record RepositoryReliability(
    long RepositoryId,
    string Name,
    int Probes,
    int Failures,
    int TimedOut,
    double FailureRate,
    double AverageMs,
    double MaxMs,
    int LongestFailingHours,
    DateTimeOffset? LastSuccessHourUtc);

/// <param name="GrowthBytesPerDay">Croissance moyenne entre le premier et le dernier relevé ; null avec moins d'un jour d'écart.</param>
public sealed record StorageTrend(IReadOnlyList<StorageSample> Samples, long? CurrentBytes, double? GrowthBytesPerDay);

public sealed record VersionChange(string FromVersion, string ToVersion, DateTimeOffset AtUtc);

/// <summary>
/// Fiabilité de l'agent sur une période (D29), calculée par le code à partir des données locales :
/// sessions, cycles, santé de chaque dépôt, volume de l'historique et historique des versions.
/// Aucune télémétrie : ces chiffres ne quittent jamais le poste.
/// </summary>
public sealed record ReliabilityReport(
    DateTimeOffset SinceUtc,
    DateTimeOffset UntilUtc,
    SessionSummary Sessions,
    CycleSummary? Cycles,
    IReadOnlyList<RepositoryReliability> Repositories,
    StorageTrend Storage,
    IReadOnlyList<VersionChange> Versions,
    IReadOnlyList<AttentionItem> Attention)
{
    private const int MaxRuns = 250_000;

    /// <summary>Au-delà de ce nombre d'arrêts non propres sur la période, un point d'attention est signalé.</summary>
    public const int UncleanShutdownThreshold = 2;

    /// <summary>Un dépôt en échec plus souvent que ce taux est signalé (à partir de <see cref="MinimumProbes"/> collectes).</summary>
    public const double UnreliableRepositoryRate = 0.2;

    public const int MinimumProbes = 30;

    /// <summary>Taille de base (500 Mo) au-delà de laquelle la rétention mérite d'être revue.</summary>
    public const long LargeDatabaseBytes = 500L * 1024 * 1024;

    public static async Task<ReliabilityReport> BuildAsync(
        IReliabilityStore store, IChangeHistory history, MonitoringSettings settings, TimeSpan period, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var since = now - period;
        var sessions = await store.GetSessionsAsync(since, cancellationToken).ConfigureAwait(false);
        var hours = await store.GetRepositoryHealthAsync(since, cancellationToken).ConfigureAwait(false);
        var samples = await store.GetStorageSamplesAsync(DateOnly.FromDateTime(since.UtcDateTime), cancellationToken).ConfigureAwait(false);
        var runs = await history.GetRunsAsync(since, MaxRuns, cancellationToken).ConfigureAwait(false);

        var attention = new List<AttentionItem>();
        var sessionSummary = SummarizeSessions(sessions, since, attention);
        var cycles = SummarizeCycles(runs, settings, attention);
        var repositories = SummarizeRepositories(hours, attention);
        var storage = SummarizeStorage(samples, attention);

        return new ReliabilityReport(since, now, sessionSummary, cycles, repositories, storage, VersionChanges(sessions), attention);
    }

    private static SessionSummary SummarizeSessions(IReadOnlyList<AgentSession> sessions, DateTimeOffset since, List<AttentionItem> attention)
    {
        var unclean = sessions.Where(s => s.End == SessionEnd.Unclean && s.EndedAtUtc >= since).ToList();
        var durations = sessions.Where(s => !s.IsRunning).Select(s => s.Duration.TotalHours).Order().ToList();
        var current = sessions.LastOrDefault(s => s.IsRunning);

        if (unclean.Count > UncleanShutdownThreshold)
        {
            attention.Add(new AttentionItem(ReliabilityCodes.UncleanShutdowns, new() { ["count"] = unclean.Count }));
        }

        return new SessionSummary(
            sessions.Count(s => s.StartedAtUtc >= since),
            unclean.Count,
            durations.Count == 0 ? null : RunMath.Percentile(durations, 0.5),
            unclean.Count == 0 ? null : unclean.Max(s => s.EndedAtUtc),
            current?.Version ?? sessions.LastOrDefault()?.Version,
            current?.StartedAtUtc);
    }

    private static CycleSummary? SummarizeCycles(IReadOnlyList<AgentRun> runs, MonitoringSettings settings, List<AttentionItem> attention)
    {
        // Un cycle annulé (arrêt de l'agent) n'est ni un succès ni un échec.
        var finished = runs.Where(r => r.Status != AgentRunStatus.Cancelled).ToList();
        if (finished.Count == 0)
        {
            return null;
        }

        var plausible = RunMath.PlausibleMax(settings, finished.Max(r => r.RepositoryCount));
        var measured = finished
            .Select(r => r.FinishedAtUtc - r.StartedAtUtc)
            .Where(d => d <= plausible)
            .Select(d => d.TotalMilliseconds)
            .Order()
            .ToList();

        var summary = new CycleSummary(
            finished.Count,
            measured.Count == 0 ? 0 : RunMath.Percentile(measured, 0.5),
            measured.Count == 0 ? 0 : RunMath.Percentile(measured, 0.95),
            measured.Count == 0 ? 0 : measured[^1],
            finished.Count(r => r.Status == AgentRunStatus.Failed) / (double)finished.Count,
            finished.Count(r => r.Status == AgentRunStatus.PartialFailure) / (double)finished.Count,
            finished.Count - measured.Count);

        // Un cycle plus long que l'intervalle retarde le suivant : la détection prend du retard.
        if (summary.P95Ms > settings.ScanInterval.TotalMilliseconds)
        {
            attention.Add(new AttentionItem(ReliabilityCodes.SlowCycles, new()
            {
                ["p95Ms"] = Math.Round(summary.P95Ms),
                ["intervalMs"] = settings.ScanInterval.TotalMilliseconds,
            }));
        }

        return summary;
    }

    private static List<RepositoryReliability> SummarizeRepositories(IReadOnlyList<RepositoryHealthHour> hours, List<AttentionItem> attention)
    {
        var repositories = new List<RepositoryReliability>();
        foreach (var group in hours.GroupBy(h => h.RepositoryId))
        {
            var ordered = group.OrderBy(h => h.HourUtc).ToList();
            var probes = ordered.Sum(h => h.Probes);
            var failures = ordered.Sum(h => h.Failures);
            var rate = probes == 0 ? 0 : failures / (double)probes;

            repositories.Add(new RepositoryReliability(
                group.Key,
                ordered[^1].RepositoryName,
                probes,
                failures,
                ordered.Sum(h => h.TimedOut),
                rate,
                probes == 0 ? 0 : ordered.Sum(h => h.TotalMs) / probes,
                ordered.Max(h => h.MaxMs),
                LongestFailingStreak(ordered),
                ordered.LastOrDefault(h => h.Failures < h.Probes)?.HourUtc));

            if (probes >= MinimumProbes && rate > UnreliableRepositoryRate)
            {
                attention.Add(new AttentionItem(ReliabilityCodes.UnreliableRepository, new()
                {
                    ["repository"] = ordered[^1].RepositoryName,
                    ["rate"] = Math.Round(rate, 3),
                }));
            }
        }

        return [.. repositories.OrderByDescending(r => r.FailureRate).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Heures consécutives (sans trou d'une heure) où toutes les collectes ont échoué.</summary>
    private static int LongestFailingStreak(IReadOnlyList<RepositoryHealthHour> ordered)
    {
        var longest = 0;
        var current = 0;
        DateTimeOffset? previous = null;
        foreach (var hour in ordered)
        {
            var allFailed = hour.Failures == hour.Probes;
            current = !allFailed ? 0
                : previous is { } p && hour.HourUtc - p == TimeSpan.FromHours(1) && current > 0 ? current + 1
                : 1;
            longest = Math.Max(longest, current);
            previous = hour.HourUtc;
        }

        return longest;
    }

    private static StorageTrend SummarizeStorage(IReadOnlyList<StorageSample> samples, List<AttentionItem> attention)
    {
        if (samples.Count == 0)
        {
            return new StorageTrend([], null, null);
        }

        var first = samples[0];
        var last = samples[^1];
        var days = last.Date.DayNumber - first.Date.DayNumber;
        if (last.DatabaseBytes > LargeDatabaseBytes)
        {
            attention.Add(new AttentionItem(ReliabilityCodes.LargeDatabase, new() { ["bytes"] = last.DatabaseBytes }));
        }

        return new StorageTrend(samples, last.DatabaseBytes, days < 1 ? null : (last.DatabaseBytes - first.DatabaseBytes) / (double)days);
    }

    private static List<VersionChange> VersionChanges(IReadOnlyList<AgentSession> sessions) =>
        [.. sessions.Zip(sessions.Skip(1))
            .Where(p => !string.Equals(p.First.Version, p.Second.Version, StringComparison.Ordinal))
            .Select(p => new VersionChange(p.First.Version, p.Second.Version, p.Second.StartedAtUtc))];
}

/// <summary>Codes des points d'attention de fiabilité, formulés par chaque interface dans sa langue.</summary>
public static class ReliabilityCodes
{
    public const string UncleanShutdowns = "uncleanShutdowns";
    public const string SlowCycles = "slowCycles";
    public const string UnreliableRepository = "unreliableRepository";
    public const string LargeDatabase = "largeDatabase";
}
