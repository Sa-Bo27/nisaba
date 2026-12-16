using System.Diagnostics;
using ChangeIntelligence.Application.Ports;
using Microsoft.Extensions.Logging;

namespace ChangeIntelligence.Application.Maintenance;

/// <summary>Résultat d'une passe de purge : lignes supprimées par donnée, durée, place rendue au disque.</summary>
public sealed record RetentionResult(DateTimeOffset AtUtc, double DurationMs, IReadOnlyDictionary<string, int> Deleted, bool Failed)
{
    public int Total => Deleted.Values.Sum();
}

/// <summary>
/// Applique la politique de rétention (D30) à toutes les données de l'historique, en une passe.
/// Chaque purge est indépendante : l'échec de l'une est journalisé et n'empêche pas les suivantes.
/// </summary>
public sealed class RetentionService(
    IRetentionStore retention,
    IChangeStore changes,
    IDigestStore digests,
    IReliabilityStore reliability,
    RetentionPolicy policy,
    TimeProvider timeProvider,
    ILogger<RetentionService> logger)
{
    /// <summary>Taille d'un lot : quelques millisecondes de verrou d'écriture par transaction.</summary>
    public const int BatchSize = 5_000;

    private volatile RetentionResult? _last;

    public RetentionPolicy Policy => policy;

    public RetentionResult? LastResult => _last;

    public async Task<RetentionResult> RunAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var stopwatch = Stopwatch.StartNew();
        var deleted = new Dictionary<string, int>(StringComparer.Ordinal);
        var failed = false;

        await PruneAsync("events", ct => retention.PruneEventsAsync(now.AddDays(-policy.EventDays), BatchSize, ct)).ConfigureAwait(false);
        await PruneAsync("snapshots", ct => retention.PruneSnapshotsAsync(now.AddDays(-policy.SnapshotDays), BatchSize, ct)).ConfigureAwait(false);
        await PruneAsync("alerts", ct => retention.PruneAcknowledgedAlertsAsync(now.AddDays(-policy.AcknowledgedAlertDays), BatchSize, ct)).ConfigureAwait(false);
        await PruneAsync("runs", ct => changes.PruneRunsAsync(now.AddDays(-policy.RunDays), ct)).ConfigureAwait(false);
        await PruneAsync("digests", ct => digests.PruneDigestsAsync(now.AddDays(-policy.DigestDays), ct)).ConfigureAwait(false);
        await PruneAsync("reliability", ct => reliability.PruneReliabilityAsync(now.AddDays(-policy.ReliabilityDays), ct)).ConfigureAwait(false);

        if (deleted.Values.Sum() > 0)
        {
            try
            {
                await retention.ReclaimSpaceAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed = true;
                logger.LogWarning(ex, "Récupération de l'espace libéré impossible");
            }
        }

        var result = new RetentionResult(now, stopwatch.Elapsed.TotalMilliseconds, deleted, failed);
        _last = result;
        logger.Log(result.Total > 0 ? LogLevel.Information : LogLevel.Debug,
            "Rétention : {Total} ligne(s) supprimée(s) en {Duration:0} ms ({Details})",
            result.Total, result.DurationMs, string.Join(", ", deleted.Select(d => $"{d.Key} {d.Value}")));
        return result;

        async Task PruneAsync(string name, Func<CancellationToken, Task<int>> prune)
        {
            try
            {
                deleted[name] = await prune(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed = true;
                deleted[name] = 0;
                logger.LogWarning(ex, "Purge « {Name} » impossible ; nouvel essai à la prochaine passe", name);
            }
        }
    }
}
