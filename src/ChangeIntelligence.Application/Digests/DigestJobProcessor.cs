using System.Diagnostics;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Digests;
using Microsoft.Extensions.Logging;

namespace ChangeIntelligence.Application.Digests;

/// <summary>
/// Traite un job : appelle le workflow d'IA avec les textes de l'aperçu (et rien d'autre), puis
/// <list type="bullet">
/// <item>nouveau rapport : assemble le brouillon avec les chiffres calculés par le code et l'enregistre. Un dépôt dont
/// le résumé a échoué reçoit une section à compléter ; si aucun résumé n'a pu être produit, le job échoue sans rien enregistrer ;</item>
/// <item>réessai d'un dépôt : remplace la section de ce dépôt dans le rapport existant, sans toucher au reste.</item>
/// </list>
/// Chaque changement d'état du job est enregistré, pour qu'il survive à un redémarrage de l'agent.
/// </summary>
public sealed class DigestJobProcessor(
    IDigestPipeline pipeline,
    IDigestStore store,
    IDigestJobStore jobStore,
    DigestSettings settings,
    TimeProvider timeProvider,
    ILogger<DigestJobProcessor> logger)
{
    public const string SummarizerRole = "RepoSummarizer";
    public const string OverviewRole = "OverviewWriter";

    public async Task ProcessAsync(DigestJob job, CancellationToken stoppingToken)
    {
        if (job.Preview is not { } preview || !job.TryStart(timeProvider.GetUtcNow()))
        {
            return; // Annulé pendant l'attente.
        }

        await SaveAsync(job, stoppingToken).ConfigureAwait(false);
        try
        {
            await RunAsync(job, preview, stoppingToken).ConfigureAwait(false);
        }
        finally
        {
            // Un arrêt de l'agent laisse le job « en cours » en base : il sera repris au prochain démarrage.
            if (!stoppingToken.IsCancellationRequested)
            {
                await SaveAsync(job, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private async Task RunAsync(DigestJob job, DigestPreview preview, CancellationToken stoppingToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, job.Cancellation.Token);
        timeout.CancelAfter(settings.JobTimeout);
        var stopwatch = Stopwatch.StartNew();

        DigestPipelineResult result;
        try
        {
            var input = new DigestPipelineInput(
                preview.Request.Language,
                preview.Request.Period,
                [.. preview.Repositories.Select(r => new RepositoryPrompt(r.RepositoryId, r.RepositoryName, r.Text))]);
            result = await pipeline.RunAsync(input, new JobProgress(job), timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return; // Arrêt de l'agent : repris au redémarrage.
        }
        catch (OperationCanceledException) when (job.Cancellation.IsCancellationRequested)
        {
            job.Finish(DigestJobState.Cancelled, timeProvider.GetUtcNow());
            return;
        }
        catch (OperationCanceledException)
        {
            job.Finish(DigestJobState.Failed, timeProvider.GetUtcNow(), error: $"délai dépassé ({settings.JobTimeout.TotalMinutes:0} min)");
            return;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Génération du rapport {JobId} en échec", job.Id);
            job.Finish(DigestJobState.Failed, timeProvider.GetUtcNow(), error: "erreur inattendue du workflow d'IA");
            return;
        }

        foreach (var outcome in result.Repositories)
        {
            job.UpdateStep(
                new DigestStepUpdate(outcome.RepositoryId, outcome.Summary is null ? DigestStepState.Failed : DigestStepState.Succeeded, outcome.Error),
                (long)outcome.Duration.TotalMilliseconds);
        }

        if (result.Repositories.All(r => r.Summary is null))
        {
            var reason = result.Repositories.Select(r => r.Error).FirstOrDefault(e => e is not null) ?? "aucun résumé produit";
            job.Finish(DigestJobState.Failed, timeProvider.GetUtcNow(), error: reason);
            return;
        }

        try
        {
            if (preview.Retry is { } retry)
            {
                await ApplyRetryAsync(job, retry, result, stoppingToken).ConfigureAwait(false);
            }
            else
            {
                var id = await store.SaveDigestAsync(BuildRecord(preview, result, stopwatch.ElapsedMilliseconds), stoppingToken).ConfigureAwait(false);
                job.Finish(DigestJobState.Succeeded, timeProvider.GetUtcNow(), id);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Arrêt de l'agent avant l'enregistrement : repris au redémarrage.
        }
    }

    private async Task ApplyRetryAsync(DigestJob job, DigestRetryTarget retry, DigestPipelineResult result, CancellationToken cancellationToken)
    {
        var summary = result.Repositories.Single(r => r.RepositoryId == retry.RepositoryId).Summary!;
        var digest = await store.GetDigestAsync(retry.DigestId, cancellationToken).ConfigureAwait(false);
        if (digest?.Draft is null || digest.Draft.Sections.All(s => s.RepositoryId != retry.RepositoryId))
        {
            job.Finish(DigestJobState.Failed, timeProvider.GetUtcNow(), error: "rapport introuvable (supprimé entre-temps ?)");
            return;
        }

        await store.UpdateDraftAsync(retry.DigestId, digest.Draft.WithRegeneratedSection(retry.RepositoryId, summary), timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        job.Finish(DigestJobState.Succeeded, timeProvider.GetUtcNow(), retry.DigestId);
    }

    private DigestRecord BuildRecord(DigestPreview preview, DigestPipelineResult result, long durationMs)
    {
        var steps = result.Repositories
            .Select(r => new DigestStepRecord(r.RepositoryId, SummarizerRole, r.Summary is null ? DigestStepState.Failed : DigestStepState.Succeeded, (long)r.Duration.TotalMilliseconds, r.Error))
            .ToList();
        if (preview.OverviewPlanned)
        {
            steps.Add(new DigestStepRecord(null, OverviewRole, result.Overview is null ? DigestStepState.Failed : DigestStepState.Succeeded, (long)result.OverviewDuration.TotalMilliseconds, result.OverviewError));
        }

        return new DigestRecord(
            0,
            timeProvider.GetUtcNow(),
            preview.Request.Period,
            [.. preview.Repositories.Select(r => r.RepositoryId)],
            preview.Request.Language,
            preview.Model,
            preview.Request.IncludeCode,
            preview.PromptHash,
            preview.TotalBytes,
            DigestStatus.Draft,
            BuildDraft(preview, result),
            null,
            durationMs,
            Steps: steps);
    }

    /// <summary>Brouillon : texte des agents, chiffres de l'historique ; objet par défaut si la synthèse manque.</summary>
    public static DigestDraft BuildDraft(DigestPreview preview, DigestPipelineResult result)
    {
        var language = preview.Request.Language;
        var outcomes = result.Repositories.ToDictionary(r => r.RepositoryId);
        var sections = preview.Repositories.Select(r =>
        {
            var summary = outcomes.TryGetValue(r.RepositoryId, out var outcome) ? outcome.Summary : null;
            return summary is null
                ? new DigestSection(r.RepositoryId, r.RepositoryName, DigestTexts.Unavailable(language), [], [], r.Statistics, Generated: false)
                : new DigestSection(r.RepositoryId, r.RepositoryName, summary.Summary, summary.Highlights, summary.Attention, r.Statistics);
        }).ToList();

        var subject = result.Overview?.Subject
            ?? DigestTexts.DefaultSubject([.. preview.Repositories.Select(r => r.RepositoryName)], preview.Request.Period, language);
        return new DigestDraft(subject, result.Overview?.Overview ?? string.Empty, sections);
    }

    private async Task SaveAsync(DigestJob job, CancellationToken cancellationToken)
    {
        try
        {
            await jobStore.SaveJobAsync(job.ToRecord(), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Enregistrement de l'état du job {JobId} impossible", job.Id);
        }
    }

    /// <summary>Met à jour le job directement (pas de contexte de synchronisation, contrairement à Progress&lt;T&gt;).</summary>
    private sealed class JobProgress(DigestJob job) : IProgress<DigestStepUpdate>
    {
        public void Report(DigestStepUpdate value) => job.UpdateStep(value);
    }
}
