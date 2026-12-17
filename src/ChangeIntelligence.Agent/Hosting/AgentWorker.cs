using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Agent.Platform;
using ChangeIntelligence.Application.Monitoring;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Common;
using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Domain.Repositories;

namespace ChangeIntelligence.Agent.Hosting;

/// <summary>Boucle principale : découverte périodique des dépôts et cycle de scan à intervalle fixe.</summary>
public sealed class AgentWorker(
    IRepositoryDiscovery discovery,
    RepositoryMonitor monitor,
    IChangeStore store,
    AgentOptions options,
    TimeProvider timeProvider,
    ILogger<AgentWorker> logger,
    AgentState? state = null,
    IReliabilityStore? reliability = null,
    AgentPaths? paths = null,
    HistoryImporter? historyImporter = null) : BackgroundService
{
    /// <summary>Le battement de session est écrit au plus une fois par minute, pas à chaque cycle.</summary>
    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromMinutes(1);

    private HashSet<string>? _knownRepositories;
    private long? _sessionId;
    private DateTimeOffset _lastHeartbeat;
    private DateOnly? _lastStorageSample;

    /// <summary>Version sans les métadonnées de build (« 1.0.0+abc123 » → « 1.0.0 »).</summary>
    public static string SessionVersion(string informationalVersion) =>
        informationalVersion.Split('+', 2)[0];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Agent démarré : scan toutes les {Interval} s, découverte toutes les {Discovery} min",
            options.ScanIntervalSeconds, options.DiscoveryIntervalMinutes);

        await StartSessionAsync(stoppingToken).ConfigureAwait(false);
        try
        {
            await monitor.InitializeAsync(stoppingToken).ConfigureAwait(false);

            var repositories = await DiscoverAsync(stoppingToken).ConfigureAwait(false);
            var lastDiscovery = timeProvider.GetUtcNow();
            AgentRun? lastRun = null;

            using var timer = new PeriodicTimer(options.ScanInterval, timeProvider);
            do
            {
                if (timeProvider.GetUtcNow() - lastDiscovery >= options.DiscoveryInterval)
                {
                    LogResourceUsage(repositories.Count, lastRun);
                    repositories = await DiscoverAsync(stoppingToken).ConfigureAwait(false);
                    lastDiscovery = timeProvider.GetUtcNow();
                }

                try
                {
                    lastRun = await monitor.RunCycleAsync(repositories, stoppingToken).ConfigureAwait(false);
                    state?.RecordRun(lastRun);
                    await HeartbeatAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Une erreur de cycle (ex. base verrouillée) ne doit pas arrêter l'agent.
                    logger.LogError(ex, "Cycle de scan en échec ; nouvel essai au prochain cycle");
                }

                await ImportHistoryAsync(repositories, stoppingToken).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("Arrêt demandé : agent arrêté proprement");
        }
        finally
        {
            await EndSessionAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Ouvre la session de cette exécution. Une session restée ouverte appartient à une exécution
    /// interrompue sans arrêt propre (une seule instance tourne à la fois, cf. verrou d'instance).
    /// </summary>
    private async Task StartSessionAsync(CancellationToken cancellationToken)
    {
        if (reliability is null)
        {
            return;
        }

        try
        {
            var unclean = await reliability.CloseOpenSessionsAsync(cancellationToken).ConfigureAwait(false);
            if (unclean > 0)
            {
                logger.LogWarning("L'exécution précédente ne s'est pas arrêtée proprement (plantage, arrêt forcé ou poste éteint)");
            }

            _lastHeartbeat = timeProvider.GetUtcNow();
            _sessionId = await reliability.StartSessionAsync(SessionVersion(Web.LocalWebApi.Version), _lastHeartbeat, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Ouverture de la session de fiabilité impossible");
        }
    }

    private async Task HeartbeatAsync()
    {
        var now = timeProvider.GetUtcNow();
        if (reliability is null || _sessionId is not { } id || now - _lastHeartbeat < HeartbeatInterval)
        {
            return;
        }

        try
        {
            await reliability.HeartbeatAsync(id, now, CancellationToken.None).ConfigureAwait(false);
            _lastHeartbeat = now;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Battement de session non enregistré");
        }
    }

    private async Task EndSessionAsync()
    {
        if (reliability is null || _sessionId is not { } id)
        {
            return;
        }

        try
        {
            await reliability.EndSessionAsync(id, timeProvider.GetUtcNow(), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Clôture de la session de fiabilité impossible");
        }
    }

    /// <summary>Un relevé du volume de l'historique par jour (la purge relève de <see cref="RetentionWorker"/>).</summary>
    private async Task RecordStorageSampleAsync(CancellationToken cancellationToken)
    {
        if (reliability is null)
        {
            return;
        }

        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        try
        {
            if (paths is not null && _lastStorageSample != today)
            {
                await reliability.SaveStorageSampleAsync(today, StorageVolumes.Measure(paths).DatabaseBytes, cancellationToken).ConfigureAwait(false);
                _lastStorageSample = today;
            }

        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Relevé du volume de l'historique impossible");
        }
    }

    private void LogResourceUsage(int repositoryCount, AgentRun? lastRun)
    {
        var usage = ResourceUsage.Capture();
        logger.LogInformation(
            "Ressources : {WorkingSet:0.0} Mo (dont {Heap:0.0} Mo gérés), CPU cumulé {Cpu:0.0} s, {Threads} threads, " +
            "{Repositories} dépôt(s), dernier cycle {Duration:0} ms",
            usage.WorkingSetMb, usage.ManagedHeapMb, usage.TotalCpu.TotalSeconds, usage.ThreadCount, repositoryCount,
            lastRun is null ? 0 : (lastRun.FinishedAtUtc - lastRun.StartedAtUtc).TotalMilliseconds);
    }

    /// <summary>
    /// Import de l'historique Git (D35) : un dépôt par cycle, parmi ceux que la surveillance a déjà acceptés.
    /// Un échec (base verrouillée, Git trop lent) est journalisé et réessayé au cycle suivant, sans arrêter l'agent.
    /// </summary>
    private async Task ImportHistoryAsync(IReadOnlyList<RepositoryIdentity> repositories, CancellationToken cancellationToken)
    {
        if (historyImporter is null)
        {
            return;
        }

        try
        {
            var healthy = repositories.Select(r => r.Path).Where(monitor.IsHealthy).ToList();
            await historyImporter.ImportNextAsync(healthy, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Import de l'historique Git en échec ; nouvel essai au prochain cycle");
        }
    }

    private async Task<IReadOnlyList<RepositoryIdentity>> DiscoverAsync(CancellationToken cancellationToken)
    {
        var result = await Task.Run(() => discovery.Discover(cancellationToken), cancellationToken).ConfigureAwait(false);

        foreach (var issue in result.Issues)
        {
            if (issue.Kind == DiscoveryIssueKind.RootNotFound)
            {
                logger.LogDebug("Racine absente : {Path}", issue.Path);
            }
            else
            {
                logger.LogWarning("Découverte : {Kind} sur {Path} ({Message})", issue.Kind, issue.Path, issue.Message);
            }
        }

        try
        {
            await store.SaveRepositoriesAsync(result.Repositories, timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Enregistrement des dépôts découverts impossible");
        }

        await RecordStorageSampleAsync(cancellationToken).ConfigureAwait(false);
        LogRepositoryChanges(result.Repositories);
        state?.RecordDiscovery(result.Repositories);
        return result.Repositories;
    }

    /// <summary>Journalise la liste surveillée au démarrage, puis seulement ce qui change.</summary>
    private void LogRepositoryChanges(IReadOnlyList<RepositoryIdentity> repositories)
    {
        var current = repositories.Select(r => r.Path).ToHashSet(PathUtilities.Comparer);
        if (_knownRepositories is null)
        {
            logger.LogInformation("{Count} dépôt(s) surveillé(s)", current.Count);
        }
        else
        {
            var added = current.Except(_knownRepositories, PathUtilities.Comparer).ToList();
            var removed = _knownRepositories.Except(current, PathUtilities.Comparer).ToList();
            foreach (var path in added)
            {
                logger.LogInformation("Nouveau dépôt surveillé : {Repository}", path);
            }

            foreach (var path in removed)
            {
                logger.LogInformation("Dépôt plus trouvé, surveillance arrêtée : {Repository}", path);
            }

            logger.Log(added.Count + removed.Count > 0 ? LogLevel.Information : LogLevel.Debug,
                "{Count} dépôt(s) surveillé(s)", current.Count);
        }

        _knownRepositories = current;
    }
}
