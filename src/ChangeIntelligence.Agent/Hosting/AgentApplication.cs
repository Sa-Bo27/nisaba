using System.Net;
using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Agent.Web;
using ChangeIntelligence.Agent.Platform;
using ChangeIntelligence.Application.Digests;
using ChangeIntelligence.Application.Maintenance;
using ChangeIntelligence.Application.Monitoring;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Infrastructure.Git.Discovery;
using ChangeIntelligence.Infrastructure.Git.Execution;
using ChangeIntelligence.Infrastructure.Git.Readers;
using ChangeIntelligence.Infrastructure.Ai;
using ChangeIntelligence.Infrastructure.Ai.Http;
using ChangeIntelligence.Infrastructure.Ai.Workflows;
using ChangeIntelligence.Infrastructure.Mail;
using ChangeIntelligence.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Serilog;

namespace ChangeIntelligence.Agent.Hosting;

/// <summary>Assemble l'agent : surveillance (worker) et interface locale (API + fichiers Angular).</summary>
public static class AgentApplication
{
    /// <param name="includeWorker">false pour tester l'API sans lancer la surveillance.</param>
    /// <param name="configure">Point d'extension des tests (ex. serveur de test en mémoire).</param>
    public static WebApplication Build(
        string[] args,
        AgentPaths paths,
        AgentOptions options,
        SqliteChangeStore store,
        bool includeWorker = true,
        Action<WebApplicationBuilder>? configure = null)
    {
        var webRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = Directory.Exists(webRoot) ? webRoot : null,
        });

        builder.Logging.ClearProviders();
        builder.Services.AddSerilog();

        builder.Services.AddSingleton(paths);
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(options.ToMonitoringSettings());
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<AgentState>();
        builder.Services.AddSingleton(new GitRunner(options.GitExecutable, options.CommandTimeout));

        // Adaptateurs : la couche application ne connaît que les ports qu'ils implémentent.
        builder.Services.AddSingleton<IRepositoryProbe>(services => new GitProbe(
            services.GetRequiredService<GitRunner>(), services.GetRequiredService<TimeProvider>(), options.TrustedRepositories));
        builder.Services.AddSingleton<ICommitLogReader, CommitLogReader>();
        builder.Services.AddSingleton<IChangeSetReader, ChangeSetReader>();
        builder.Services.AddSingleton<IRepositoryDiscovery>(new RepositoryDiscovery(options.ToDiscoveryOptions()));
        builder.Services.AddSingleton<IChangeStore>(store);
        builder.Services.AddSingleton<IChangeHistory>(store);
        builder.Services.AddSingleton<IReliabilityStore>(store);
        builder.Services.AddSingleton<IRetentionStore>(store);
        builder.Services.AddSingleton<IHistoryImportStore>(store);
        builder.Services.AddSingleton(options.ToRetentionPolicy());
        builder.Services.AddSingleton<RetentionService>();
        builder.Services.AddSingleton<RepositoryMonitor>();
        builder.Services.AddSingleton(options.History.ToSettings());
        builder.Services.AddSingleton<HistoryImporter>();
        AddDigests(builder.Services, paths, options, store);
        if (includeWorker)
        {
            builder.Services.AddHostedService<AgentWorker>();
            builder.Services.AddHostedService<DigestWorker>();
            builder.Services.AddSingleton<RetentionWorker>();
            builder.Services.AddHostedService(services => services.GetRequiredService<RetentionWorker>());
        }

        string? token = null;
        var port = 0;
        if (options.UiEnabled)
        {
            token = UiAccess.LoadOrCreateToken(paths.UiTokenFile);
            builder.Services.AddSingleton(services => new UiSessions(token, services.GetRequiredService<TimeProvider>()));
            port = UiAccess.ChoosePort(options.UiPort);
            // Boucle locale uniquement : l'interface n'est jamais joignable depuis le réseau.
            builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, port));
            builder.Services.AddLocalWebApi();
        }
        else
        {
            builder.Services.AddSingleton<IServer, NullServer>();
        }

        configure?.Invoke(builder);

        var app = builder.Build();
        if (token is not null)
        {
            if (options.UiPort != 0 && port == 0)
            {
                // Un autre programme, éventuellement d'un autre compte du poste, occupe le port habituel :
                // il pourrait imiter l'interface. --open lit l'adresse réelle dans ui.json.
                app.Logger.LogWarning(
                    "Port {Port} déjà occupé par un autre programme : interface sur un port libre. " +
                    "Ouvrez-la avec --open plutôt qu'avec un favori vers http://127.0.0.1:{Port}", options.UiPort, options.UiPort);
            }

            app.UseLocalWebApi(token);
            PublishEndpointOnStart(app, paths);
        }

        return app;
    }

    /// <summary>
    /// Rapports d'activité (V0.5) : aperçu, file de génération, workflow d'IA (Agent Framework, modèle local),
    /// brouillons d'email. Le client HTTP du modèle ne joint que la boucle locale ; il ne se connecte qu'à la
    /// première génération, jamais si l'IA est désactivée.
    /// </summary>
    private static void AddDigests(IServiceCollection services, AgentPaths paths, AgentOptions options, SqliteChangeStore store)
    {
        services.AddSingleton(options.ToDigestSettings());
        services.AddSingleton<IActivityHistory>(store);
        services.AddSingleton<IDigestStore>(store);
        services.AddSingleton<IDigestJobStore>(store);
        services.AddSingleton<IDiffContentReader, DiffContentReader>();
        services.AddSingleton(services => new EmlDraftWriter(paths.OutboxDirectory, services.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IMailDraftExporter>(services => services.GetRequiredService<EmlDraftWriter>());
        services.AddSingleton<IFileLauncher>(new FileLauncher(paths.OutboxDirectory));

        var ai = options.Ai;
        services.AddSingleton(_ => new ModelHttpClient(LoopbackHttpClient.Create(ai.Endpoint, TimeSpan.FromSeconds(ai.StepTimeoutSeconds))));
        services.AddSingleton(services => new DigestModelClient(
            services.GetRequiredService<ModelHttpClient>().Client,
            new DigestModelOptions(ai.Model, ai.ContextTokens, ai.MaxOutputTokens, MaxParallelRequests: ai.MaxParallelRequests)));
        services.AddSingleton<IDigestPipeline, AgentFrameworkDigestPipeline>();
        services.AddSingleton<IAiModelStatus>(services => new OllamaModelStatus(services.GetRequiredService<ModelHttpClient>().Client, ai.Model));

        services.AddSingleton<DigestPreviewService>();
        services.AddSingleton<DigestJobQueue>();
        services.AddSingleton<DigestJobProcessor>();
        services.AddSingleton<DigestService>();
    }

    /// <summary>Client HTTP du serveur de modèles local (type dédié : aucun autre service ne le reçoit par erreur).</summary>
    private sealed record ModelHttpClient(HttpClient Client) : IDisposable
    {
        public void Dispose() => Client.Dispose();
    }

    /// <summary>Écrit ui.json avec l'adresse réelle (le port peut avoir été choisi par le système).</summary>
    private static void PublishEndpointOnStart(WebApplication app, AgentPaths paths)
    {
        app.Lifetime.ApplicationStarted.Register(() =>
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault();
            if (address is null || !Uri.TryCreate(address, UriKind.Absolute, out var uri))
            {
                return; // Serveur de test : pas d'adresse réseau.
            }

            var endpoint = new UiEndpoint($"http://127.0.0.1:{uri.Port}", uri.Port, Environment.ProcessId, DateTimeOffset.UtcNow);
            UiAccess.WriteEndpoint(paths.UiEndpointFile, endpoint);
            app.Logger.LogInformation("Interface locale : {Url} (ouvrir avec --open)", endpoint.Url);
        });

        app.Lifetime.ApplicationStopping.Register(() =>
        {
            try
            {
                File.Delete(paths.UiEndpointFile);
            }
            catch (IOException)
            {
                // Sans conséquence : --open vérifie que l'agent tourne.
            }
        });
    }

    /// <summary>Serveur vide quand l'interface est désactivée : l'agent n'ouvre aucun port.</summary>
    private sealed class NullServer : IServer
    {
        public IFeatureCollection Features { get; } = new FeatureCollection();

        public Task StartAsync<TContext>(IHttpApplication<TContext> application, CancellationToken cancellationToken)
            where TContext : notnull => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public void Dispose()
        {
        }
    }
}
