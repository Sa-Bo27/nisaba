using System.Reflection;
using System.Runtime.InteropServices;
using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Agent.Hosting;
using ChangeIntelligence.Agent.Platform;
using ChangeIntelligence.Agent.Web;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Common;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Infrastructure.Git.Discovery;
using ChangeIntelligence.Infrastructure.Git.Execution;
using ChangeIntelligence.Infrastructure.Git.Readers;
using ChangeIntelligence.Infrastructure.Ai;
using ChangeIntelligence.Infrastructure.Ai.Http;
using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Infrastructure.Persistence;

namespace ChangeIntelligence.Agent.Cli;

/// <summary>Commande <c>--diagnostics</c> : affiche l'état de l'installation sans lancer la surveillance.</summary>
public static class Diagnostics
{
    private const int MaxListedRepositories = 50;

    /// <returns>0 si l'agent peut fonctionner, 1 sinon.</returns>
    public static async Task<int> RunAsync(AgentPaths paths, TextWriter output, CancellationToken cancellationToken = default)
    {
        var healthy = true;
        var configExisted = File.Exists(paths.ConfigFile);
        var version = typeof(Diagnostics).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

        output.WriteLine("Nisaba — diagnostics");
        output.WriteLine($"  Version      : {version}");
        output.WriteLine($"  Système      : {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        output.WriteLine($"  .NET         : {RuntimeInformation.FrameworkDescription}");
        output.WriteLine();

        output.WriteLine("Chemins");
        output.WriteLine($"  Données      : {paths.Root}");
        output.WriteLine($"  Config       : {paths.ConfigFile} {(configExisted ? "(présent)" : "(absent : créé avec les valeurs par défaut)")}");
        output.WriteLine($"  Base         : {paths.DatabaseFile} {DescribeFile(paths.DatabaseFile)}");
        output.WriteLine($"  Logs         : {paths.LogsDirectory} {Exists(Directory.Exists(paths.LogsDirectory))}");
        var agentState = DescribeAgentState(paths);
        output.WriteLine($"  Agent        : {agentState}");
        if (OperatingSystem.IsMacOS())
        {
            // Information seulement : un agent lancé à la main (développement) n'a pas besoin du démarrage automatique.
            var launchAgent = MacLaunchAgent.PlistPath();
            output.WriteLine($"  Démarrage    : {launchAgent} {(File.Exists(launchAgent) ? "(présent)" : "(absent : pas de démarrage automatique)")}");
        }
        var endpoint = UiAccess.ReadEndpoint(paths.UiEndpointFile);
        if (endpoint is not null && agentState == "en cours d'exécution")
        {
            output.WriteLine($"  Interface    : {endpoint.Url} (ouvrir avec --open)");
        }
        output.WriteLine();

        AgentOptions options;
        try
        {
            options = AgentOptionsLoader.LoadOrCreate(paths.ConfigFile);
            output.WriteLine("Configuration : valide");
            output.WriteLine($"  Scan toutes les {options.ScanIntervalSeconds} s, timeout Git {options.CommandTimeoutSeconds} s, " +
                $"{options.MaxConcurrentRepositories} dépôt(s) en parallèle, logs {options.LogLevel}");
            var policy = options.ToRetentionPolicy();
            output.WriteLine($"  Conservation (jours) : événements {policy.EventDays}, snapshots {policy.SnapshotDays}, cycles {policy.RunDays}, " +
                $"alertes acquittées {policy.AcknowledgedAlertDays}, rapports {policy.DigestDays}, fiabilité {policy.ReliabilityDays}, " +
                $"logs {options.EffectiveLogRetentionDays}");
            foreach (var warning in options.DeprecationWarnings())
            {
                output.WriteLine($"  ! {warning}");
            }
        }
        catch (AgentConfigurationException ex)
        {
            output.WriteLine("Configuration : INVALIDE");
            output.WriteLine("  " + ex.Message.Replace(Environment.NewLine, Environment.NewLine + "  "));
            options = new AgentOptions();
            healthy = false;
        }

        output.WriteLine();

        var runner = new GitRunner(options.GitExecutable, options.CommandTimeout);
        try
        {
            var gitVersion = await runner.RunAsync(GitCommand.Version, null, cancellationToken).ConfigureAwait(false);
            output.WriteLine($"Git : {gitVersion.StandardOutput.Trim()} ({options.GitExecutable})");
        }
        catch (GitExecutionException ex)
        {
            output.WriteLine($"Git : INTROUVABLE — {ex.Message}");
            healthy = false;
        }

        output.WriteLine();
        output.WriteLine("Racines");
        foreach (var root in options.Roots)
        {
            var normalized = PathUtilities.Normalize(root);
            output.WriteLine($"  {normalized} {Exists(Directory.Exists(normalized))}");
        }

        var discoveryTimer = System.Diagnostics.Stopwatch.StartNew();
        var discovery = new RepositoryDiscovery(options.ToDiscoveryOptions()).Discover(cancellationToken);
        output.WriteLine();
        output.WriteLine($"Dépôts découverts : {discovery.Repositories.Count} (en {discoveryTimer.ElapsedMilliseconds} ms)");
        foreach (var repository in discovery.Repositories.Take(MaxListedRepositories))
        {
            output.WriteLine($"  {repository.Path}");
        }

        if (discovery.Repositories.Count > MaxListedRepositories)
        {
            output.WriteLine($"  … et {discovery.Repositories.Count - MaxListedRepositories} autre(s)");
        }

        foreach (var issue in discovery.Issues.Where(i => i.Kind != DiscoveryIssueKind.RootNotFound))
        {
            output.WriteLine($"  ! {issue.Kind} : {issue.Path} ({issue.Message})");
        }

        if (discovery.Repositories.Count > 0)
        {
            output.WriteLine();
            await DescribeTrialScanAsync(new GitProbe(runner, TimeProvider.System, options.TrustedRepositories), discovery.Repositories, options, output, cancellationToken).ConfigureAwait(false);
        }

        output.WriteLine();
        healthy &= await DescribeDatabaseAsync(paths, output, cancellationToken).ConfigureAwait(false);

        output.WriteLine();
        await DescribeAiAsync(options, paths, output, cancellationToken).ConfigureAwait(false);

        output.WriteLine();
        output.WriteLine(healthy ? "État : OK" : "État : PROBLÈME (voir ci-dessus)");
        return healthy ? 0 : 1;
    }

    /// <summary>Collecte une fois chaque dépôt, comme un cycle réel, sans rien enregistrer.</summary>
    private static async Task DescribeTrialScanAsync(
        GitProbe probe, IReadOnlyList<RepositoryIdentity> repositories, AgentOptions options, TextWriter output, CancellationToken cancellationToken)
    {
        var results = new System.Collections.Concurrent.ConcurrentBag<ProbeResult>();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        await Parallel.ForEachAsync(
            repositories,
            new ParallelOptions { MaxDegreeOfParallelism = options.MaxConcurrentRepositories, CancellationToken = cancellationToken },
            async (repository, token) => results.Add(await probe.ProbeAsync(repository.Path, token).ConfigureAwait(false))).ConfigureAwait(false);

        var failures = results.Count(r => !r.IsSuccess);
        output.WriteLine($"Collecte d'essai : {timer.ElapsedMilliseconds} ms pour {results.Count} dépôt(s), {failures} échec(s)");
        foreach (var slow in results.OrderByDescending(r => r.Duration).Take(3))
        {
            output.WriteLine($"  {slow.Duration.TotalMilliseconds,6:0} ms  {slow.RepositoryPath}{(slow.IsSuccess ? "" : " — " + slow.Error)}");
        }
    }

    /// <summary>Rapports d'activité : modèle local (sans incidence sur l'état général, la surveillance n'en dépend pas).</summary>
    private static async Task DescribeAiAsync(AgentOptions options, AgentPaths paths, TextWriter output, CancellationToken cancellationToken)
    {
        output.WriteLine($"IA (rapports d'activité) : {(options.Ai.Enabled ? "activée" : "désactivée (ai.enabled = false)")}");
        output.WriteLine($"  Serveur      : {options.Ai.Endpoint} (local uniquement)");
        output.WriteLine($"  Modèle       : {options.Ai.Model}, contexte {options.Ai.ContextTokens} jetons");
        output.WriteLine($"  Brouillons   : {paths.OutboxDirectory} (emails ouverts dans le client mail, supprimés après 1 jour)");
        if (!options.Ai.Enabled)
        {
            return;
        }

        using var client = LoopbackHttpClient.Create(options.Ai.Endpoint, OllamaModelStatus.Timeout);
        var status = await new OllamaModelStatus(client, options.Ai.Model).GetStatusAsync(cancellationToken).ConfigureAwait(false);
        output.WriteLine(status.Reachable
            ? $"  État         : joignable, modèle {(status.ModelInstalled ? "installé" : $"ABSENT (ollama pull {options.Ai.Model})")}"
            : $"  État         : {status.Error}");
    }

    private static async Task<bool> DescribeDatabaseAsync(AgentPaths paths, TextWriter output, CancellationToken cancellationToken)
    {
        if (!File.Exists(paths.DatabaseFile))
        {
            output.WriteLine("Base : pas encore créée (elle le sera au premier lancement)");
            return true;
        }

        try
        {
            var store = await SqliteChangeStore.OpenAsync(paths.DatabaseFile, cancellationToken).ConfigureAwait(false);
            var stats = await store.GetStatisticsAsync(cancellationToken).ConfigureAwait(false);
            output.WriteLine($"Base : schéma v{stats.SchemaVersion}, {stats.Repositories} dépôt(s), {stats.Snapshots} snapshot(s), " +
                $"{stats.Events} événement(s), {stats.Runs} cycle(s)");

            var lastRun = (await store.GetRecentRunsAsync(1, cancellationToken).ConfigureAwait(false)).FirstOrDefault();
            if (lastRun is not null)
            {
                output.WriteLine($"  Dernier cycle : {lastRun.StartedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss} — {lastRun.Status}, " +
                    $"{lastRun.RepositoryCount} dépôt(s), {lastRun.FailureCount} échec(s)");
            }

            var sessions = await store.GetSessionsAsync(DateTimeOffset.MinValue, cancellationToken).ConfigureAwait(false);
            if (sessions.LastOrDefault() is { } session)
            {
                output.WriteLine($"  Dernière session : version {session.Version}, démarrée le {session.StartedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}" +
                    (session.IsRunning ? " (en cours)" : session.End == SessionEnd.Clean ? ", arrêtée proprement" : ", arrêt non propre"));
            }

            if (sessions.LastOrDefault(s => s.End == SessionEnd.Unclean) is { EndedAtUtc: { } unclean })
            {
                output.WriteLine($"  Dernier arrêt non propre : {unclean.ToLocalTime():yyyy-MM-dd HH:mm:ss}");
            }

            var backups = DatabaseBackups.List(DatabaseBackups.DirectoryFor(paths.DatabaseFile));
            output.WriteLine(backups.Count == 0
                ? "  Sauvegardes : aucune (une copie est faite avant chaque mise à niveau du schéma)"
                : $"  Sauvegardes : {backups.Count}, la plus récente du {backups[0].CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm} (schéma v{backups[0].SchemaVersion}) — voir --list-backups");

            return true;
        }
        catch (Exception ex)
        {
            output.WriteLine($"Base : ILLISIBLE — {ex.Message}");
            return false;
        }
    }

    private static string DescribeAgentState(AgentPaths paths)
    {
        using var probe = SingleInstanceLock.TryAcquire(paths.LockFile);
        return probe is null ? "en cours d'exécution" : "arrêté";
    }

    private static string Exists(bool exists) => exists ? "(présent)" : "(absent)";

    private static string DescribeFile(string path) =>
        File.Exists(path) ? $"({new FileInfo(path).Length / 1024.0:0.#} Ko)" : "(pas encore créée)";
}
