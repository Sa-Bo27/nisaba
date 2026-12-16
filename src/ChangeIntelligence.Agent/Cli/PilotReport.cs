using System.Globalization;
using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Agent.Hosting;
using ChangeIntelligence.Application.Reporting;
using ChangeIntelligence.Infrastructure.Persistence;

namespace ChangeIntelligence.Agent.Cli;

/// <summary>
/// Commande <c>--report</c> : mise en forme texte du <see cref="HistoryReport"/>, pour le pilote et le diagnostic.
/// Lecture seule ; peut être lancée pendant que l'agent tourne (SQLite en mode WAL).
/// </summary>
public static class PilotReport
{
    /// <returns>0 si le rapport a pu être produit, 1 sinon.</returns>
    public static async Task<int> RunAsync(AgentPaths paths, TimeSpan period, TimeProvider timeProvider, TextWriter output, CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();
        var since = now - period;

        output.WriteLine($"Nisaba — rapport du {Local(since)} au {Local(now)} ({period.TotalHours:0.#} h)");
        output.WriteLine();

        if (!File.Exists(paths.DatabaseFile))
        {
            output.WriteLine($"Aucune base à {paths.DatabaseFile} : l'agent n'a pas encore tourné.");
            return 1;
        }

        var store = await SqliteChangeStore.OpenAsync(paths.DatabaseFile, cancellationToken).ConfigureAwait(false);
        var report = await HistoryReport.BuildAsync(
            store, ReadOptions(paths).ToMonitoringSettings(), StorageVolumes.Measure(paths), period, now, cancellationToken).ConfigureAwait(false);

        WriteRuns(output, report.Runs);
        WriteEventTypes(output, report);
        WriteRepositories(output, report.Repositories);
        WriteRewriteBursts(output, report.RewriteBursts);
        WriteFailures(output, report.Failures);
        WriteVolumes(output, report.Volumes);
        var reliability = await ReliabilityReport.BuildAsync(
            store, store, ReadOptions(paths).ToMonitoringSettings(), period, now, cancellationToken).ConfigureAwait(false);
        WriteReliability(output, reliability);
        WriteLatestEvents(output, report);

        var attention = report.Attention.Concat(reliability.Attention).ToList();
        output.WriteLine("Points d'attention");
        if (attention.Count == 0)
        {
            output.WriteLine("  Aucun : agent actif sur toute la période, sans doublon ni échec.");
        }

        foreach (var item in attention)
        {
            output.WriteLine($"  ! {Describe(item)}");
        }

        return 0;
    }

    /// <summary>Formulation française d'un point d'attention (l'interface a ses propres traductions).</summary>
    public static string Describe(AttentionItem item) => item.Code switch
    {
        AttentionCodes.NoRuns => "Aucun cycle enregistré : l'agent n'a pas tourné sur la période.",
        AttentionCodes.LowCoverage => $"Agent actif seulement {Convert.ToDouble(item.Values["coverage"], CultureInfo.InvariantCulture) * 100:0} % de la période : arrêts ou mises en veille. Normal sur un portable ; à vérifier sinon.",
        AttentionCodes.FailedRuns => $"{item.Values["count"]} cycle(s) entièrement en échec.",
        AttentionCodes.DuplicateFirstObserved => $"{item.Values["repository"]} : {item.Values["count"]} « premières observations » (doublon après redémarrage ?).",
        AttentionCodes.RewriteBursts => $"{item.Values["count"]} fichier(s) modifié(s) en rafale : à exclure ou à confirmer comme vrais changements.",
        AttentionCodes.ProbeFailures => $"{item.Values["count"]} échec(s) de collecte (voir ci-dessus).",
        ReliabilityCodes.UncleanShutdowns => $"{item.Values["count"]} arrêt(s) non propre(s) de l'agent : plantage, arrêt forcé ou poste éteint sans fermer la session. Voir les logs.",
        ReliabilityCodes.SlowCycles => $"Cycles lents : 95 % durent moins de {item.Values["p95Ms"]} ms, plus que l'intervalle de scan ({item.Values["intervalMs"]} ms). La détection prend du retard.",
        ReliabilityCodes.UnreliableRepository => $"{item.Values["repository"]} : {Convert.ToDouble(item.Values["rate"], CultureInfo.InvariantCulture) * 100:0} % de collectes en échec.",
        ReliabilityCodes.LargeDatabase => $"Base volumineuse ({Megabytes(Convert.ToInt64(item.Values["bytes"], CultureInfo.InvariantCulture))}) : revoir la rétention.",
        _ => item.Code,
    };

    private static void WriteReliability(TextWriter output, ReliabilityReport reliability)
    {
        var sessions = reliability.Sessions;
        output.WriteLine("Fiabilité");
        output.WriteLine($"  Démarrages : {sessions.Starts}, arrêts non propres : {sessions.Unclean}" +
            (sessions.MedianSessionHours is { } median
                ? median < 1 ? $", session médiane {median * 60:0} min" : $", session médiane {median:0.#} h"
                : ""));
        if (sessions.LastUncleanUtc is { } unclean)
        {
            output.WriteLine($"  Dernier arrêt non propre : {Local(unclean)}");
        }

        if (reliability.Cycles is { } cycles)
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  Cycles : médiane {cycles.P50Ms:0} ms, 95 % sous {cycles.P95Ms:0} ms, max {cycles.MaxMs:0} ms ; échec {cycles.FailedRate * 100:0.#} %, partiel {cycles.PartialRate * 100:0.#} %"));
        }

        foreach (var repository in reliability.Repositories.Where(r => r.Failures > 0).Take(10))
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  {Truncate(repository.Name, 32),-32} {repository.FailureRate * 100,5:0.#} % d'échecs ({repository.Failures}/{repository.Probes}, dont {repository.TimedOut} délai dépassé), plus longue panne {repository.LongestFailingHours} h"));
        }

        foreach (var change in reliability.Versions)
        {
            output.WriteLine($"  Mise à jour {change.FromVersion} → {change.ToVersion} le {Local(change.AtUtc)}");
        }

        output.WriteLine();
    }

    private static void WriteRuns(TextWriter output, RunSummary? runs)
    {
        output.WriteLine("Cycles");
        if (runs is null)
        {
            output.WriteLine("  Aucun cycle sur la période.");
            output.WriteLine();
            return;
        }

        output.WriteLine($"  {runs.Count} cycle(s), du {Local(runs.FirstUtc)} au {Local(runs.LastUtc)}");
        output.WriteLine("  Statuts : " + string.Join(", ", runs.Statuses.Select(s => $"{s.Key} {s.Value}")));
        if (runs.MedianMs is { } median)
        {
            output.WriteLine($"  Durée : médiane {median:0} ms, p95 {runs.P95Ms:0} ms, max {runs.MaxMs:0} ms");
        }

        if (runs.StretchedBySleep > 0)
        {
            output.WriteLine($"  {runs.StretchedBySleep} cycle(s) allongé(s) par une mise en veille (> {runs.PlausibleMaxSeconds:0} s), exclu(s) des durées");
        }

        output.WriteLine($"  Dépôts par cycle : {runs.RepositoryCount} (dernier cycle)");
        output.WriteLine($"  Couverture : agent actif {runs.Coverage * 100:0} % de la période ({runs.GapCount} interruption(s) de plus de {runs.GapThresholdSeconds:0} s, {Describe(TimeSpan.FromSeconds(runs.InactiveSeconds))} au total)");
        foreach (var gap in runs.LongestGaps)
        {
            output.WriteLine($"    {Local(gap.FromUtc)} → {Local(gap.ToUtc)} ({Describe(gap.ToUtc - gap.FromUtc)})");
        }

        output.WriteLine();
    }

    private static void WriteEventTypes(TextWriter output, HistoryReport report)
    {
        output.WriteLine($"Événements : {report.EventCount}");
        foreach (var type in report.EventTypes)
        {
            output.WriteLine($"  {type.Type,-16} {type.Count,6}");
        }

        output.WriteLine();
    }

    private static void WriteRepositories(TextWriter output, IReadOnlyList<RepositoryActivity> repositories)
    {
        output.WriteLine("Par dépôt                           total  commits  branches  fichiers  échecs");
        foreach (var repository in repositories)
        {
            output.WriteLine($"  {Truncate(repository.Name, 32),-32} {repository.Total,6} {repository.Commits,8} {repository.BranchChanges,9} {repository.FileEvents,9} {repository.Failures,7}");
        }

        output.WriteLine();
    }

    private static void WriteRewriteBursts(TextWriter output, IReadOnlyList<RewriteBurst> bursts)
    {
        if (bursts.Count == 0)
        {
            return;
        }

        output.WriteLine($"Fichiers « modifiés à nouveau » au moins {HistoryReport.RewriteBurstThreshold} fois (faux positifs probables : sauvegarde auto, outil de build…)");
        foreach (var burst in bursts.Take(10))
        {
            output.WriteLine($"  {burst.Count,5}  {burst.RepositoryName}/{burst.FilePath}");
        }

        output.WriteLine();
    }

    private static void WriteFailures(TextWriter output, IReadOnlyList<FailureItem> failures)
    {
        if (failures.Count == 0)
        {
            return;
        }

        output.WriteLine("Échecs de collecte");
        foreach (var failure in failures.Take(10))
        {
            output.WriteLine($"  {Local(failure.DetectedAtUtc)}  {failure.RepositoryName} — {failure.Error}");
        }

        output.WriteLine();
    }

    private static void WriteVolumes(TextWriter output, VolumeInfo volumes)
    {
        output.WriteLine("Volumes");
        output.WriteLine($"  Base : {Megabytes(volumes.DatabaseBytes)} (journal WAL inclus)");
        output.WriteLine($"  Logs : {Megabytes(volumes.LogBytes)} en {volumes.LogFiles} fichier(s)");
        if (volumes.LastResourceLine is not null)
        {
            output.WriteLine($"  Dernière mesure : {volumes.LastResourceLine}");
        }

        output.WriteLine();
    }

    private static void WriteLatestEvents(TextWriter output, HistoryReport report)
    {
        output.WriteLine("Derniers événements (à comparer avec ce que vous avez réellement fait)");
        foreach (var evt in report.LatestEvents)
        {
            var subject = evt.Commits?.Commits.FirstOrDefault()?.Subject;
            output.WriteLine($"  {Local(evt.DetectedAtUtc)}  {Truncate(Path.GetFileName(evt.RepositoryPath), 24),-24} {evt.Type,-14} {evt.Summary}{(subject is null ? "" : $" — {subject}")}");
        }

        output.WriteLine();
    }

    private static AgentOptions ReadOptions(AgentPaths paths)
    {
        if (!File.Exists(paths.ConfigFile))
        {
            return new AgentOptions();
        }

        try
        {
            return AgentOptionsLoader.LoadOrCreate(paths.ConfigFile);
        }
        catch (AgentConfigurationException)
        {
            return new AgentOptions();
        }
    }

    private static string Megabytes(long bytes) => $"{bytes / 1024.0 / 1024.0:0.00} Mo";

    private static string Local(DateTimeOffset value) =>
        value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static string Describe(TimeSpan span) =>
        span.TotalHours >= 1 ? $"{span.TotalHours:0.#} h" : span.TotalMinutes >= 1 ? $"{span.TotalMinutes:0} min" : $"{span.TotalSeconds:0} s";

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..(length - 1)] + "…";
}
