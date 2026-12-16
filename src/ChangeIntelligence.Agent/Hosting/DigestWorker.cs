using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Application.Digests;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Infrastructure.Mail;

namespace ChangeIntelligence.Agent.Hosting;

/// <summary>
/// Traite les rapports d'activité en arrière-plan, un à la fois (hors requête HTTP : fermer l'onglet n'arrête rien),
/// et supprime les brouillons d'email et les jobs terminés (les rapports relèvent de la rétention, D30).
/// </summary>
public sealed class DigestWorker(
    DigestJobQueue queue,
    DigestJobProcessor processor,
    IDigestJobStore jobStore,
    EmlDraftWriter outbox,
    TimeProvider timeProvider,
    ILogger<DigestWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PurgeInterval = TimeSpan.FromHours(6);

    /// <summary>Le client mail a sa propre copie du brouillon dès qu'il l'a ouvert.</summary>
    public static readonly TimeSpan OutboxRetention = TimeSpan.FromDays(1);

    /// <summary>Jobs terminés gardés en base (affichage de leur résultat après un redémarrage).</summary>
    public static readonly TimeSpan FinishedJobRetention = TimeSpan.FromDays(1);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(ProcessJobsAsync(stoppingToken), PurgeLoopAsync(stoppingToken));

    private async Task ProcessJobsAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Rapports interrompus par un arrêt de l'agent : repris depuis le début, avec les mêmes textes.
            var resumed = await queue.RestoreAsync(stoppingToken).ConfigureAwait(false);
            if (resumed > 0)
            {
                logger.LogInformation("{Count} rapport(s) d'activité repris après redémarrage", resumed);
            }

            await foreach (var job in queue.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                logger.LogInformation("Rapport d'activité {JobId} : {Count} dépôt(s), code {Code}{Retry}",
                    job.Id, job.RepositoryIds.Count, job.Preview?.Request.IncludeCode == true ? "inclus" : "non inclus",
                    job.Preview?.Retry is { } retry ? $", réessai dans le rapport {retry.DigestId}" : "");
                await processor.ProcessAsync(job, stoppingToken).ConfigureAwait(false);
                var view = job.ToView();
                logger.LogInformation("Rapport d'activité {JobId} : {State}{Error}", job.Id, view.State, view.Error is null ? "" : " — " + view.Error);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task PurgeLoopAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PurgeInterval, timeProvider);
        do
        {
            try
            {
                // Les rapports eux-mêmes relèvent de la politique de rétention (RetentionWorker, D30) ;
                // ici, seulement les fichiers et jobs temporaires, gardés un jour.
                var drafts = outbox.Purge(OutboxRetention);
                await jobStore.PruneJobsAsync(timeProvider.GetUtcNow() - FinishedJobRetention, stoppingToken).ConfigureAwait(false);
                if (drafts > 0)
                {
                    logger.LogInformation("{Drafts} brouillon(s) d'email supprimé(s)", drafts);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Purge des rapports d'activité impossible");
            }
        }
        while (await WaitAsync(timer, stoppingToken).ConfigureAwait(false));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            return await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
