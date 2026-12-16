using ChangeIntelligence.Application.Maintenance;
using ChangeIntelligence.Application.Ports;

namespace ChangeIntelligence.Agent.Hosting;

/// <summary>
/// Applique la politique de rétention (D30) une fois par jour. La première passe attend quelques minutes
/// après le démarrage, pour ne pas s'ajouter au premier scan (session qui s'ouvre, poste encore chargé).
/// </summary>
public sealed class RetentionWorker(
    RetentionService retention,
    IRetentionStore store,
    TimeProvider timeProvider,
    ILogger<RetentionWorker> logger,
    TimeSpan? firstDelay = null) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    public static readonly TimeSpan DefaultFirstDelay = TimeSpan.FromMinutes(3);

    private DateTimeOffset? _next;

    /// <summary>Heure prévue de la prochaine passe ; null avant le démarrage.</summary>
    public DateTimeOffset? NextRunUtc => _next;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = firstDelay ?? DefaultFirstDelay;
        try
        {
            _next = timeProvider.GetUtcNow() + delay;
            await Task.Delay(delay, timeProvider, stoppingToken).ConfigureAwait(false);

            try
            {
                // Une seule fois par base : réécriture complète, pour que les purges rendent ensuite la place au disque.
                if (await store.EnsureIncrementalVacuumAsync(stoppingToken).ConfigureAwait(false))
                {
                    logger.LogInformation("Base convertie pour récupérer l'espace libéré par les purges (auto_vacuum incrémental)");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Conversion de la base en auto_vacuum incrémental impossible ; nouvel essai au prochain démarrage");
            }

            using var timer = new PeriodicTimer(Interval, timeProvider);
            do
            {
                _next = timeProvider.GetUtcNow() + Interval;
                await retention.RunAsync(stoppingToken).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
