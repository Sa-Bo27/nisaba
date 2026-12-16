using ChangeIntelligence.Application.Monitoring;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Monitoring;

namespace ChangeIntelligence.Application.Reporting;

/// <summary>Une tranche de temps de la vue Santé : volume, durée et statuts des cycles.</summary>
/// <param name="MedianMs">Durée médiane des cycles plausibles de la tranche ; null s'il n'y en a aucun.</param>
public sealed record HealthBucket(DateTimeOffset StartUtc, int Runs, double? MedianMs, double? MaxMs, int Failed, int Partial, int Cancelled);

/// <summary>
/// Cycles agrégés en tranches côté serveur : sur 30 jours (plus de 100 000 cycles), l'interface
/// reçoit quelques centaines de points, plus la liste complète des interruptions.
/// </summary>
public sealed record HealthTimeline(
    DateTimeOffset SinceUtc,
    DateTimeOffset UntilUtc,
    double BucketSeconds,
    double PlausibleMaxSeconds,
    double GapThresholdSeconds,
    IReadOnlyList<HealthBucket> Buckets,
    IReadOnlyList<Gap> Gaps,
    int TotalGaps)
{
    public const int DefaultBuckets = 96;
    public const int MaxGaps = 200;
    private const int MaxRows = 250_000;

    public static async Task<HealthTimeline> BuildAsync(
        IChangeHistory history, MonitoringSettings settings, TimeSpan period, DateTimeOffset now, int bucketCount, CancellationToken cancellationToken)
    {
        var start = await RunMath.CoverageStartAsync(history, now - period, cancellationToken).ConfigureAwait(false);
        var runs = (await history.GetRunsAsync(start, MaxRows, cancellationToken).ConfigureAwait(false))
            .OrderBy(r => r.StartedAtUtc)
            .ToList();

        bucketCount = Math.Clamp(bucketCount, 12, 288);
        var width = TimeSpan.FromTicks(Math.Max(TimeSpan.FromSeconds(1).Ticks, (now - start).Ticks / bucketCount));
        var plausible = RunMath.PlausibleMax(settings, runs.Count > 0 ? runs[^1].RepositoryCount : 0);

        var buckets = new List<HealthBucket>(bucketCount);
        var index = 0;
        for (var i = 0; i < bucketCount; i++)
        {
            var bucketStart = start + width * i;
            var bucketEnd = i == bucketCount - 1 ? now.AddTicks(1) : bucketStart + width;
            var inBucket = new List<AgentRun>();
            while (index < runs.Count && runs[index].StartedAtUtc < bucketEnd)
            {
                inBucket.Add(runs[index++]);
            }

            var durations = inBucket
                .Select(r => r.FinishedAtUtc - r.StartedAtUtc)
                .Where(d => d <= plausible)
                .Select(d => d.TotalMilliseconds)
                .Order()
                .ToList();

            buckets.Add(new HealthBucket(
                bucketStart,
                inBucket.Count,
                durations.Count > 0 ? RunMath.Percentile(durations, 0.5) : null,
                durations.Count > 0 ? durations[^1] : null,
                inBucket.Count(r => r.Status == AgentRunStatus.Failed),
                inBucket.Count(r => r.Status == AgentRunStatus.PartialFailure),
                inBucket.Count(r => r.Status == AgentRunStatus.Cancelled)));
        }

        var threshold = RunMath.GapThreshold(settings);
        var gaps = RunMath.FindGaps(runs, start, now, threshold);

        return new HealthTimeline(
            start,
            now,
            width.TotalSeconds,
            plausible.TotalSeconds,
            threshold.TotalSeconds,
            buckets,
            [.. gaps.OrderByDescending(g => g.ToUtc - g.FromUtc).Take(MaxGaps).OrderBy(g => g.FromUtc)],
            gaps.Count);
    }
}
