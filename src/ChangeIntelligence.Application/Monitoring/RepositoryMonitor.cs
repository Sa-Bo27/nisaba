using System.Collections.Concurrent;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Common;
using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Domain.Risk;
using ChangeIntelligence.Domain.Rules;
using Microsoft.Extensions.Logging;

namespace ChangeIntelligence.Application.Monitoring;

/// <summary>
/// Exécute un cycle de scan : collecte chaque dépôt, compare avec le dernier snapshot valide,
/// évalue les règles, enregistre événements et alertes. L'échec d'un dépôt n'interrompt jamais les autres.
/// </summary>
/// <remarks>
/// Les cycles sont séquentiels (le worker attend la fin de l'un avant le suivant) et un dépôt
/// n'apparaît qu'une fois par cycle : un même dépôt n'est donc jamais scanné en parallèle.
/// </remarks>
public sealed class RepositoryMonitor(
    IRepositoryProbe probe,
    IChangeStore store,
    MonitoringSettings settings,
    TimeProvider timeProvider,
    ILogger<RepositoryMonitor> logger,
    ICommitLogReader? commitLogReader = null,
    IChangeSetReader? changeSetReader = null,
    IReliabilityStore? reliability = null)
{
    private readonly ConcurrentDictionary<string, RepositorySnapshot> _lastGood = new(PathUtilities.Comparer);
    private readonly ConcurrentDictionary<string, FailureEpisode> _failing = new(PathUtilities.Comparer);
    private readonly RuleEngine _rules = new(settings.Rules);
    private readonly RiskAnalyzer? _risk = settings.Risk is { } profile && changeSetReader is not null ? new RiskAnalyzer(profile) : null;

    /// <summary>Épisode d'échec de collecte : depuis quand, et si l'alerte « collecte en échec » est déjà partie.</summary>
    private sealed record FailureEpisode(string Error, DateTimeOffset SinceUtc, bool Alerted);

    /// <summary>
    /// Vrai si le dépôt a déjà été collecté avec succès et n'est pas en échec : les contrôles de sécurité
    /// (<c>RepositoryGuard</c>) l'ont accepté, son historique peut être lu (import, D35).
    /// </summary>
    public bool IsHealthy(string repositoryPath) =>
        _lastGood.ContainsKey(repositoryPath) && !_failing.ContainsKey(repositoryPath);

    /// <summary>Recharge les derniers snapshots enregistrés pour ne pas recréer d'événements au redémarrage.</summary>
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        foreach (var (path, snapshot) in await store.LoadLatestSnapshotsAsync(cancellationToken).ConfigureAwait(false))
        {
            _lastGood[path] = snapshot;
        }

        logger.LogInformation("{Count} snapshot(s) rechargé(s) depuis l'historique", _lastGood.Count);
    }

    public async Task<AgentRun> RunCycleAsync(IReadOnlyList<RepositoryIdentity> repositories, CancellationToken cancellationToken)
    {
        var startedAt = timeProvider.GetUtcNow();
        var failures = 0;
        var eventCount = 0;
        var samples = new ConcurrentBag<ProbeSample>();
        AgentRunStatus status;
        string? errorSummary = null;

        try
        {
            await Parallel.ForEachAsync(
                repositories,
                new ParallelOptions { MaxDegreeOfParallelism = settings.MaxConcurrentRepositories, CancellationToken = cancellationToken },
                async (repository, token) =>
                {
                    try
                    {
                        var (events, failed) = await ScanAsync(repository, samples, token).ConfigureAwait(false);
                        Interlocked.Add(ref eventCount, events);
                        if (failed)
                        {
                            Interlocked.Increment(ref failures);
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Interlocked.Increment(ref failures);
                        logger.LogError(ex, "Erreur inattendue sur {Repository}", repository.Path);
                    }
                }).ConfigureAwait(false);

            status = failures == 0 ? AgentRunStatus.Succeeded
                : failures < repositories.Count ? AgentRunStatus.PartialFailure
                : AgentRunStatus.Failed;
            if (failures > 0)
            {
                errorSummary = string.Join(" | ", _failing.Select(f => $"{f.Key}: {f.Value.Error}").Take(5));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            status = AgentRunStatus.Cancelled;
        }

        var run = new AgentRun(startedAt, timeProvider.GetUtcNow(), status, repositories.Count, failures, eventCount, errorSummary);
        await RecordProbesAsync(samples).ConfigureAwait(false);

        // Le bilan est enregistré même après une annulation (arrêt de l'agent) ;
        // son échec (base verrouillée, disque plein) est journalisé sans interrompre l'agent.
        try
        {
            await store.SaveRunAsync(run, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Enregistrement du bilan de cycle impossible");
        }

        logger.LogDebug("Cycle {Status} : {Repositories} dépôt(s), {Events} événement(s), {Failures} échec(s), {Duration} ms",
            run.Status, run.RepositoryCount, run.EventCount, run.FailureCount, (run.FinishedAtUtc - run.StartedAtUtc).TotalMilliseconds);

        cancellationToken.ThrowIfCancellationRequested();
        return run;
    }

    /// <summary>Métriques de fiabilité du cycle : un échec d'écriture est journalisé, jamais bloquant.</summary>
    private async Task RecordProbesAsync(IReadOnlyCollection<ProbeSample> samples)
    {
        if (reliability is null || samples.Count == 0)
        {
            return;
        }

        try
        {
            await reliability.RecordProbesAsync(samples, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Enregistrement des métriques de collecte impossible");
        }
    }

    /// <summary>
    /// Nouveau HEAD : une commande Git de plus, seulement à ce moment-là, pour lire les commits arrivés
    /// (message complet, auteur, date). En cas d'échec, l'événement est gardé sans ce détail.
    /// </summary>
    private async Task<IReadOnlyList<ChangeEvent>> AttachCommitsAsync(
        string repositoryPath, IReadOnlyList<ChangeEvent> events, CancellationToken cancellationToken)
    {
        if (commitLogReader is null || !events.Any(e => e.Type == EventType.NewCommit))
        {
            return events;
        }

        var enriched = new List<ChangeEvent>(events.Count);
        foreach (var evt in events)
        {
            if (evt.Type == EventType.NewCommit && evt.AfterValue is { } head)
            {
                var commits = await commitLogReader.ReadAsync(repositoryPath, evt.BeforeValue, head, cancellationToken).ConfigureAwait(false);
                if (commits is null)
                {
                    logger.LogDebug("Commits illisibles pour {Repository} ({Head})", repositoryPath, head);
                }

                enriched.Add(evt with { Commits = commits });
            }
            else
            {
                enriched.Add(evt);
            }
        }

        return enriched;
    }

    /// <summary>
    /// Risque des changements en cours et de chaque nouveau commit, seulement quand le dépôt a changé :
    /// une commande Git (diff --numstat) par ensemble de changements. En cas d'échec, pas d'évaluation.
    /// </summary>
    private async Task<(RepositorySnapshot Snapshot, IReadOnlyList<ChangeEvent> Events)> AssessRiskAsync(
        RepositorySnapshot snapshot, IReadOnlyList<ChangeEvent> events, CancellationToken cancellationToken)
    {
        if (_risk is null || changeSetReader is null)
        {
            return (snapshot, events);
        }

        if (!snapshot.IsClean && await changeSetReader.ReadWorkingTreeAsync(snapshot, cancellationToken).ConfigureAwait(false) is { } pending)
        {
            snapshot = snapshot with { Risk = _risk.Analyze(ChangeSetKind.WorkingTree, pending) };
        }

        var assessed = new List<ChangeEvent>(events.Count);
        foreach (var evt in events)
        {
            // Un HEAD qui recule (reset) n'apporte aucun commit : rien à évaluer.
            if (evt.Type == EventType.NewCommit && evt.AfterValue is { } head && evt.Commits is not { Commits.Count: 0 }
                && await changeSetReader.ReadCommitsAsync(snapshot.RepositoryPath, evt.BeforeValue, head, cancellationToken).ConfigureAwait(false) is { } files)
            {
                assessed.Add(evt with { Risk = _risk.Analyze(ChangeSetKind.Commit, files, _rules.IsProtectedBranch(snapshot.Branch)) });
            }
            else
            {
                assessed.Add(evt);
            }
        }

        return (snapshot, assessed);
    }

    private async Task<(int Events, bool Failed)> ScanAsync(
        RepositoryIdentity repository, ConcurrentBag<ProbeSample> samples, CancellationToken cancellationToken)
    {
        var result = await probe.ProbeAsync(repository.Path, cancellationToken).ConfigureAwait(false);
        samples.Add(new ProbeSample(
            repository.Path,
            timeProvider.GetUtcNow(),
            result.IsSuccess ? ProbeOutcome.Succeeded : result.TimedOut ? ProbeOutcome.TimedOut : ProbeOutcome.Failed,
            result.Duration));

        if (!result.IsSuccess)
        {
            var now = timeProvider.GetUtcNow();

            // Un seul événement par épisode d'échec, et le dernier snapshot valide est conservé.
            if (_failing.TryGetValue(repository.Path, out var episode))
            {
                logger.LogDebug("{Repository} toujours en échec : {Error}", repository.Path, result.Error);

                // Échec qui dure : une alerte par épisode, une fois le seuil de la règle dépassé.
                if (!episode.Alerted && _rules.EvaluateFailure(repository.Path, episode.SinceUtc, now, result.Error!) is { } alert)
                {
                    await store.SaveObservationAsync(repository.Path, null, [], cancellationToken, [alert]).ConfigureAwait(false);
                    _failing[repository.Path] = episode with { Alerted = true };
                    logger.LogWarning("Alerte {Rule} pour {Repository}", alert.Rule, repository.Path);
                }

                return (0, true);
            }

            _failing[repository.Path] = new FailureEpisode(result.Error!, now, Alerted: false);
            logger.LogWarning("Collecte impossible pour {Repository} : {Error}", repository.Path, result.Error);
            var failure = new ChangeEvent(repository.Path, now, EventType.ProbeFailed,
                $"Collecte impossible : {result.Error}", AfterValue: result.Error);
            await store.SaveObservationAsync(repository.Path, null, [failure], cancellationToken).ConfigureAwait(false);
            return (1, true);
        }

        if (_failing.TryRemove(repository.Path, out _))
        {
            logger.LogInformation("{Repository} de nouveau accessible", repository.Path);
        }

        var snapshot = result.Snapshot!;
        _lastGood.TryGetValue(repository.Path, out var previous);
        var events = await AttachCommitsAsync(repository.Path, SnapshotComparer.Compare(previous, snapshot), cancellationToken).ConfigureAwait(false);

        // Rien à enregistrer si rien n'a changé : la base ne grossit pas à chaque cycle.
        if (events.Count > 0)
        {
            (snapshot, events) = await AssessRiskAsync(snapshot, events, cancellationToken).ConfigureAwait(false);
            var alerts = _rules.Evaluate(repository.Path, snapshot.Branch, events, snapshot);
            await store.SaveObservationAsync(repository.Path, snapshot, events, cancellationToken, alerts).ConfigureAwait(false);
            foreach (var evt in events)
            {
                logger.LogInformation("[{Repository}] {Type:l} {Summary}", repository.DisplayName, evt.Type.ToString(), evt.Summary);
            }

            foreach (var alert in alerts)
            {
                logger.LogWarning("[{Repository}] Alerte {Rule} : {Key}", repository.DisplayName, alert.Rule, alert.Key);
            }
        }

        // Mis à jour après l'enregistrement : si celui-ci échoue, le changement sera redétecté au cycle suivant.
        _lastGood[repository.Path] = snapshot;
        return (events.Count, false);
    }
}
