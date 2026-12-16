using System.Reflection;
using System.Text.Json.Serialization;
using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Agent.Hosting;
using ChangeIntelligence.Application.Maintenance;
using ChangeIntelligence.Application.Monitoring;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Application.ReadModels;
using ChangeIntelligence.Application.Reporting;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Common;
using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Domain.Rules;

namespace ChangeIntelligence.Agent.Web;

/// <param name="Code">Code de lancement à usage unique fourni par <c>--open</c>.</param>
/// <param name="Token">Jeton maître (scripts, liens du tableau de bord Aspire en développement).</param>
public sealed record SessionRequest(string? Token, string? Code = null);

public sealed record StorageResponse(
    RetentionPolicy Policy,
    int LogDays,
    IReadOnlyList<TableSize> Tables,
    VolumeInfo Volumes,
    RetentionResult? LastPurge,
    DateTimeOffset? NextPurgeUtc);

public sealed record StatusResponse(
    string Version,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset? LastDiscoveryUtc,
    int RepositoryCount,
    int ScanIntervalSeconds,
    AgentRun? LastRun,
    StoreStatistics Database,
    AlertSummary Alerts,
    AiSummary? Ai = null);

/// <summary>
/// API locale en lecture seule et fichiers de l'interface. Protections :
/// écoute sur 127.0.0.1 uniquement (Kestrel), en-tête Host vérifié (anti DNS rebinding),
/// code de lancement ou jeton échangé contre une session (cookie HttpOnly SameSite=Strict qui ne contient
/// jamais le jeton, cf. <see cref="UiSessions"/>), en-têtes de sécurité stricts.
/// </summary>
public static class LocalWebApi
{
    public const string SessionCookie = "ci_session";

    /// <summary>
    /// En-tête exigé pour toute écriture : un formulaire piégé ne peut pas l'ajouter, et un autre site
    /// déclencherait une requête préalable CORS que l'agent n'accepte pas.
    /// </summary>
    public const string WriteHeader = "X-Change-Intelligence";

    private static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase) { "127.0.0.1", "localhost", "[::1]" };

    public static string Version { get; } =
        typeof(LocalWebApi).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

    public static void AddLocalWebApi(this IServiceCollection services) =>
        services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

    public static void UseLocalWebApi(this WebApplication app, string token)
    {
        app.Use(async (context, next) =>
        {
            // Un site malveillant peut faire pointer son propre domaine vers 127.0.0.1 (DNS rebinding) :
            // le navigateur enverrait alors « Host: evil.example ». Seuls les noms locaux sont acceptés.
            if (!AllowedHosts.Contains(context.Request.Host.Host))
            {
                context.Response.StatusCode = StatusCodes.Status421MisdirectedRequest;
                return;
            }

            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers.ContentSecurityPolicy =
                "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; " +
                // base-uri 'self' : l'interface utilise <base href="/"> pour résoudre ses fichiers depuis
                // une adresse profonde (/repositories/2) ; 'none' bloquerait cette balise.
                "font-src 'self'; connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'none'";
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                headers.CacheControl = "no-store";
            }

            await next(context);
        });

        var sessions = app.Services.GetRequiredService<UiSessions>();
        var api = app.MapGroup("/api");

        api.MapPost("/session", (SessionRequest request, HttpContext context) =>
        {
            var sessionId = !IsSameOrigin(context) ? null
                : request.Code is not null ? sessions.OpenWithLaunchCode(request.Code)
                : sessions.OpenWithToken(request.Token);
            if (sessionId is null)
            {
                return Results.Unauthorized();
            }

            // Une session déjà ouverte dans ce navigateur est remplacée : l'ancien identifiant ne vaut plus rien.
            sessions.Revoke(context.Request.Cookies[SessionCookie]);
            context.Response.Cookies.Append(SessionCookie, sessionId, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Strict,
                Secure = false, // http://127.0.0.1 : pas de TLS en local
                Path = "/",
                IsEssential = true,
            });
            return Results.NoContent();
        });

        api.MapDelete("/session", (HttpContext context) =>
        {
            sessions.Revoke(context.Request.Cookies[SessionCookie]);
            context.Response.Cookies.Delete(SessionCookie, new CookieOptions { Path = "/" });
            return Results.NoContent();
        });

        var secured = api.MapGroup(string.Empty).AddEndpointFilter(async (invocation, next) =>
            IsAuthenticated(invocation.HttpContext, sessions, token) ? await next(invocation) : Results.Unauthorized());

        secured.MapGet("/status", async (AgentState state, AgentOptions options, IChangeHistory history, CancellationToken cancellationToken) =>
            new StatusResponse(
                Version,
                state.StartedAtUtc,
                state.LastDiscoveryUtc,
                state.Repositories.Count,
                options.ScanIntervalSeconds,
                state.LastRun,
                await history.GetStatisticsAsync(cancellationToken),
                await history.GetAlertSummaryAsync(cancellationToken),
                new AiSummary(options.Ai.Enabled, options.Ai.Model)));

        secured.MapGet("/repositories", async (IChangeHistory history, AgentState state, CancellationToken cancellationToken) =>
        {
            var monitored = MonitoredPaths(state);
            return (await history.GetRepositoriesAsync(cancellationToken)).Select(r => r with { IsMonitored = monitored.Contains(r.Path) });
        });

        secured.MapGet("/repositories/{id:long}", async (long id, IChangeHistory history, AgentState state, CancellationToken cancellationToken) =>
            await history.GetRepositoryAsync(id, cancellationToken) is { } detail
                ? Results.Ok(detail with { Repository = detail.Repository with { IsMonitored = MonitoredPaths(state).Contains(detail.Repository.Path) } })
                : Results.NotFound());

        // ?repositoryId=&types=NewCommit,FileModified&since=&until=&search=&before=&limit=
        secured.MapGet("/events", async (
            long? repositoryId, string? types, DateTimeOffset? since, DateTimeOffset? until, string? search, long? before, int? limit,
            IChangeHistory history, CancellationToken cancellationToken) =>
        {
            var parsedTypes = new List<EventType>();
            foreach (var name in (types ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!Enum.TryParse<EventType>(name, ignoreCase: true, out var type) || !Enum.IsDefined(type))
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]>
                    {
                        ["types"] = [$"Type inconnu « {name} ». Valeurs : {string.Join(", ", Enum.GetNames<EventType>())}."],
                    });
                }

                parsedTypes.Add(type);
            }

            return Results.Ok(await history.GetEventPageAsync(
                new EventQuery(repositoryId, parsedTypes, since, until, search, before, limit ?? 100), cancellationToken));
        });

        secured.MapGet("/runs", async (double? hours, int? limit, IChangeHistory history, TimeProvider timeProvider, CancellationToken cancellationToken) =>
            ValidatePeriod(hours) is { } problem
                ? problem
                : Results.Ok(await history.GetRunsAsync(
                    timeProvider.GetUtcNow() - TimeSpan.FromHours(hours ?? 24), Math.Clamp(limit ?? 1000, 1, 10_000), cancellationToken)));

        secured.MapGet("/report", async (
            double? hours, AgentPaths paths, IChangeHistory history, MonitoringSettings settings, TimeProvider timeProvider, CancellationToken cancellationToken) =>
            ValidatePeriod(hours) is { } problem
                ? problem
                : Results.Ok(await HistoryReport.BuildAsync(
                    history, settings, StorageVolumes.Measure(paths), TimeSpan.FromHours(hours ?? 24), timeProvider.GetUtcNow(), cancellationToken)));

        secured.MapGet("/health", async (
            double? hours, int? buckets, IChangeHistory history, MonitoringSettings settings, TimeProvider timeProvider, CancellationToken cancellationToken) =>
            ValidatePeriod(hours) is { } problem
                ? problem
                : Results.Ok(await HealthTimeline.BuildAsync(
                    history, settings, TimeSpan.FromHours(hours ?? 24), timeProvider.GetUtcNow(), buckets ?? HealthTimeline.DefaultBuckets, cancellationToken)));

        // Fiabilité (D29) : sessions, cycles, santé de chaque dépôt, volume. ?days=1..90 (7 par défaut).
        secured.MapGet("/reliability", async (
            int? days, IReliabilityStore reliability, IChangeHistory history, MonitoringSettings settings, TimeProvider timeProvider, CancellationToken cancellationToken) =>
            days is null or (>= 1 and <= 90)
                ? Results.Ok(await ReliabilityReport.BuildAsync(
                    reliability, history, settings, TimeSpan.FromDays(days ?? 7), timeProvider.GetUtcNow(), cancellationToken))
                : Results.ValidationProblem(new Dictionary<string, string[]> { ["days"] = ["Attendu : nombre de jours entre 1 et 90."] }));

        // Stockage (D30) : politique de rétention effective, lignes par table, volumes, dernière et prochaine purge.
        secured.MapGet("/storage", async (
            RetentionService retention, IRetentionStore store, AgentOptions options, AgentPaths paths, IServiceProvider services, CancellationToken cancellationToken) =>
            new StorageResponse(
                retention.Policy,
                options.EffectiveLogRetentionDays,
                await store.GetTableSizesAsync(cancellationToken),
                StorageVolumes.Measure(paths),
                retention.LastResult,
                services.GetService<RetentionWorker>()?.NextRunUtc));

        // ?open=true&repositoryId=&rule=&severity=Critical&before=&limit=
        secured.MapGet("/alerts", async (
            bool? open, long? repositoryId, string? rule, string? severity, long? before, int? limit,
            IChangeHistory history, CancellationToken cancellationToken) =>
        {
            AlertSeverity? parsedSeverity = null;
            if (severity is not null)
            {
                if (!Enum.TryParse<AlertSeverity>(severity, ignoreCase: true, out var value) || !Enum.IsDefined(value))
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]>
                    {
                        ["severity"] = [$"Gravité inconnue « {severity} ». Valeurs : {string.Join(", ", Enum.GetNames<AlertSeverity>())}."],
                    });
                }

                parsedSeverity = value;
            }

            return Results.Ok(await history.GetAlertPageAsync(
                new AlertQuery(open ?? false, repositoryId, rule, parsedSeverity, before, limit ?? 100), cancellationToken));
        });

        secured.MapGet("/alerts/summary", (IChangeHistory history, CancellationToken cancellationToken) =>
            history.GetAlertSummaryAsync(cancellationToken));

        // Règles actives, telles que lues dans config.json (consultation seulement).
        secured.MapGet("/rules", (AgentOptions options) => options.Rules.ToRuleSet());

        // Paramètres de l'analyse de risque (catégories, poids, seuils), en lecture seule.
        secured.MapGet("/risk-profile", (AgentOptions options) => new { options.Risk.Enabled, Profile = options.Risk.ToProfile() });

        // Écritures de l'API : acquitter des alertes, préparer et exporter les rapports d'activité.
        // Protégées en plus contre les requêtes intersites.
        var writes = secured.MapGroup(string.Empty).AddEndpointFilter(async (invocation, next) =>
            IsSafeWrite(invocation.HttpContext) ? await next(invocation) : Results.StatusCode(StatusCodes.Status403Forbidden));

        writes.MapPost("/alerts/{id:long}/acknowledge", async (long id, IChangeHistory history, TimeProvider timeProvider, CancellationToken cancellationToken) =>
            await history.AcknowledgeAlertAsync(id, timeProvider.GetUtcNow(), cancellationToken) ? Results.NoContent() : Results.NotFound());

        writes.MapPost("/alerts/acknowledge-all", async (long? repositoryId, IChangeHistory history, TimeProvider timeProvider, CancellationToken cancellationToken) =>
            Results.Ok(new { acknowledged = await history.AcknowledgeAllAlertsAsync(timeProvider.GetUtcNow(), repositoryId, cancellationToken) }));

        DigestApi.MapDigestApi(secured, writes);

        // Une route /api inconnue ne doit pas renvoyer la page de l'interface.
        api.Map("{**path}", () => Results.NotFound());

        if (app.Environment.WebRootPath is { } webRoot && File.Exists(Path.Combine(webRoot, "index.html")))
        {
            app.UseDefaultFiles();
            app.UseStaticFiles();
            app.MapFallbackToFile("index.html");
        }
    }

    /// <summary>Période d'analyse : au plus 30 jours, la durée de conservation des bilans de cycle.</summary>
    private static IResult? ValidatePeriod(double? hours) =>
        hours is null or (> 0 and <= 24 * 30)
            ? null
            : Results.ValidationProblem(new Dictionary<string, string[]> { ["hours"] = ["Attendu : nombre d'heures entre 0 (exclu) et 720."] });

    private static HashSet<string> MonitoredPaths(AgentState state) =>
        state.Repositories.Select(r => r.Path).ToHashSet(PathUtilities.Comparer);

    /// <summary>Cookie de session (interface) ou jeton maître en en-tête Authorization (scripts).</summary>
    private static bool IsAuthenticated(HttpContext context, UiSessions sessions, string token)
    {
        if (sessions.IsValid(context.Request.Cookies[SessionCookie]))
        {
            return true;
        }

        var authorization = context.Request.Headers.Authorization.ToString();
        return authorization.StartsWith("Bearer ", StringComparison.Ordinal) && UiAccess.IsValid(authorization["Bearer ".Length..], token);
    }

    /// <summary>Écriture acceptée seulement avec l'en-tête dédié et depuis l'origine de l'interface.</summary>
    private static bool IsSafeWrite(HttpContext context) =>
        context.Request.Headers[WriteHeader] == "1" && IsSameOrigin(context);

    /// <summary>Refuse une ouverture de session déclenchée depuis une autre origine.</summary>
    private static bool IsSameOrigin(HttpContext context)
    {
        var origin = context.Request.Headers.Origin.ToString();
        return origin.Length == 0
            || (Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                && AllowedHosts.Contains(uri.IsLoopback && uri.HostNameType == UriHostNameType.IPv6 ? "[::1]" : uri.Host)
                // Sans port explicite dans Host, c'est le port par défaut du schéma (80 en http).
                && uri.Port == (context.Request.Host.Port ?? (context.Request.IsHttps ? 443 : 80)));
    }
}
