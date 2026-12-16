using ChangeIntelligence.Application.Monitoring;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Monitoring;

namespace ChangeIntelligence.Application.Reporting;

/// <summary>Règles de lecture des bilans de cycle, partagées par le rapport et la vue Santé.</summary>
public static class RunMath
{
    /// <summary>
    /// Durée maximale plausible d'un cycle : « timeout × vagues de collecte » + marge. Au-delà, la mesure
    /// inclut une mise en veille du poste survenue pendant le cycle ; elle est exclue des statistiques.
    /// </summary>
    public static TimeSpan PlausibleMax(MonitoringSettings settings, int repositoryCount)
    {
        var waves = (int)Math.Ceiling(repositoryCount / (double)settings.MaxConcurrentRepositories);
        return settings.CommandTimeout * Math.Max(1, waves) + TimeSpan.FromSeconds(30);
    }

    /// <summary>Écart nettement supérieur à l'intervalle : agent arrêté, poste en veille ou session fermée.</summary>
    public static TimeSpan GapThreshold(MonitoringSettings settings) =>
        TimeSpan.FromTicks(Math.Max(TimeSpan.FromMinutes(1).Ticks, settings.ScanInterval.Ticks * 3));

    /// <summary>Périodes sans cycle entre <paramref name="start"/> et <paramref name="now"/>.</summary>
    public static List<Gap> FindGaps(IEnumerable<AgentRun> orderedRuns, DateTimeOffset start, DateTimeOffset now, TimeSpan threshold)
    {
        var boundaries = new[] { start }.Concat(orderedRuns.Select(r => r.StartedAtUtc).Where(t => t >= start)).Append(now).ToList();
        return [.. boundaries.Zip(boundaries.Skip(1), (from, to) => new Gap(from, to)).Where(g => g.ToUtc - g.FromUtc > threshold)];
    }

    /// <summary>
    /// Début de la mesure de couverture : le début de la période, ou le premier cycle jamais enregistré
    /// s'il est plus récent (une installation récente n'est pas « interrompue » avant d'exister).
    /// </summary>
    public static async Task<DateTimeOffset> CoverageStartAsync(IChangeHistory history, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var historyStart = await history.GetFirstRunStartAsync(cancellationToken).ConfigureAwait(false);
        return historyStart is { } first && first > since ? first : since;
    }

    public static double Percentile(IReadOnlyList<double> sorted, double percentile) =>
        sorted[Math.Clamp((int)Math.Ceiling(percentile * sorted.Count) - 1, 0, sorted.Count - 1)];
}
