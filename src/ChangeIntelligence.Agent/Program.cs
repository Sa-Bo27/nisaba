using ChangeIntelligence.Agent.Cli;
using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Agent.Hosting;
using ChangeIntelligence.Agent.Platform;
using ChangeIntelligence.Agent.Web;
using ChangeIntelligence.Infrastructure.Persistence;
using Serilog;

var paths = AgentPaths.FromEnvironment();
paths.EnsureDirectories();

// Mise à jour et retour arrière (D31).
if (args.Contains("--version", StringComparer.OrdinalIgnoreCase))
{
    return await WriteOutputAsync(output => Task.FromResult(Maintenance.WriteVersion(output)));
}

if (args.Contains("--list-backups", StringComparer.OrdinalIgnoreCase))
{
    return await WriteOutputAsync(output => Task.FromResult(Maintenance.ListBackups(paths, output)));
}

var backupIndex = Array.FindIndex(args, a => a.Equals("--backup", StringComparison.OrdinalIgnoreCase));
if (backupIndex >= 0)
{
    if (backupIndex + 1 >= args.Length)
    {
        await Console.Error.WriteLineAsync("Usage : --backup <fichier.db>   (copie cohérente, possible pendant que l'agent tourne)");
        return 2;
    }

    return await WriteOutputAsync(output => Maintenance.BackupAsync(paths, args[backupIndex + 1], output));
}

var restoreIndex = Array.FindIndex(args, a => a.Equals("--restore-backup", StringComparison.OrdinalIgnoreCase));
if (restoreIndex >= 0)
{
    if (restoreIndex + 1 >= args.Length)
    {
        await Console.Error.WriteLineAsync("Usage : --restore-backup <fichier.db|latest>   (voir --list-backups)");
        return 2;
    }

    return await WriteOutputAsync(output => Maintenance.RestoreAsync(paths, args[restoreIndex + 1], output));
}

if (args.Contains("--diagnostics", StringComparer.OrdinalIgnoreCase))
{
    return await WriteReportAsync(paths.DiagnosticsReport, output => Diagnostics.RunAsync(paths, output));
}

// --report [--hours N] : bilan de l'historique (pilote), lisible pendant que l'agent tourne.
if (args.Contains("--report", StringComparer.OrdinalIgnoreCase))
{
    var hoursIndex = Array.FindIndex(args, a => a.Equals("--hours", StringComparison.OrdinalIgnoreCase));
    var hours = 24.0;
    if (hoursIndex >= 0 && (hoursIndex + 1 >= args.Length
        || !double.TryParse(args[hoursIndex + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out hours)
        || hours <= 0))
    {
        await Console.Error.WriteLineAsync("Usage : --report [--hours N]   (N > 0, 24 par défaut)");
        return 2;
    }

    return await WriteReportAsync(paths.PilotReport, output => PilotReport.RunAsync(paths, TimeSpan.FromHours(hours), TimeProvider.System, output));
}

// --open [--browser chrome|edge|firefox|default] : ouvre l'interface de l'agent en cours d'exécution.
if (args.Contains("--open", StringComparer.OrdinalIgnoreCase))
{
    var browserIndex = Array.FindIndex(args, a => a.Equals("--browser", StringComparison.OrdinalIgnoreCase));
    var browser = browserIndex >= 0 && browserIndex + 1 < args.Length ? args[browserIndex + 1] : null;
    if (browser is not null && !BrowserLauncher.IsKnown(browser))
    {
        await Console.Error.WriteLineAsync($"Navigateur inconnu « {browser} » (attendu : {string.Join(", ", BrowserLauncher.Names)}).");
        return 2;
    }

    return OpenInterface(paths, browser);
}

// Une seule instance par dossier de données : la seconde s'arrête aussitôt, sans rien modifier.
using var instanceLock = SingleInstanceLock.TryAcquire(paths.LockFile);
if (instanceLock is null)
{
    await Console.Error.WriteLineAsync($"Un agent Nisaba tourne déjà pour {paths.Root}.");
    return 4;
}

AgentOptions options;
string? configurationError = null;
try
{
    options = AgentOptionsLoader.LoadOrCreate(paths.ConfigFile);
}
catch (AgentConfigurationException ex)
{
    // Les logs sont configurés avec les valeurs par défaut pour pouvoir tracer l'erreur.
    options = new AgentOptions();
    configurationError = ex.Message;
}

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Is(options.MinimumLogLevel)
    .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File(
        paths.LogFilePattern,
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: null,
        retainedFileTimeLimit: TimeSpan.FromDays(options.EffectiveLogRetentionDays),
        fileSizeLimitBytes: 10 * 1024 * 1024,
        rollOnFileSizeLimit: true)
    .CreateLogger();

try
{
    if (configurationError is not null)
    {
        Log.Fatal("Démarrage impossible : {Error}", configurationError);
        return 2;
    }

    SqliteChangeStore store;
    try
    {
        store = await SqliteChangeStore.OpenAsync(paths.DatabaseFile);
    }
    catch (Exception ex)
    {
        Log.Fatal(ex, "Ouverture de la base {Database} impossible", paths.DatabaseFile);
        return 3;
    }

    Log.Information("Nisaba {Version} démarre (données : {Root})", LocalWebApi.Version, paths.Root);
    if (store.LastBackup is { } backup)
    {
        Log.Information("Base mise à niveau vers le schéma v{Schema} ; état précédent sauvegardé dans {Backup}", SqliteChangeStore.LatestSchemaVersion, backup);
    }

    foreach (var warning in options.DeprecationWarnings())
    {
        Log.Warning("Configuration : {Warning}", warning);
    }

    await AgentApplication.Build(args, paths, options, store).RunAsync();
    return 0;
}
catch (Exception ex)
{
    Log.Fatal(ex, "Arrêt inattendu de l'agent");
    return 1;
}
finally
{
    await Log.CloseAndFlushAsync();
}

static int OpenInterface(AgentPaths paths, string? browser)
{
    WindowsConsole.AttachToParentConsole();
    using (var probe = SingleInstanceLock.TryAcquire(paths.LockFile))
    {
        if (probe is not null)
        {
            Console.Error.WriteLine("L'agent n'est pas lancé : démarrez-le pour accéder à l'interface.");
            return 5;
        }
    }

    var endpoint = UiAccess.ReadEndpoint(paths.UiEndpointFile);
    if (endpoint is null || !File.Exists(paths.UiTokenFile))
    {
        Console.Error.WriteLine("Interface indisponible (désactivée par uiEnabled, ou agent en cours de démarrage).");
        return 5;
    }

    // Sans --browser : le navigateur choisi dans config.json (uiBrowser), sinon celui du système.
    if (browser is null && File.Exists(paths.ConfigFile))
    {
        try
        {
            browser = AgentOptionsLoader.LoadOrCreate(paths.ConfigFile).UiBrowser;
        }
        catch (AgentConfigurationException)
        {
            // Configuration invalide : l'agent l'a déjà signalé ; on ouvre avec le navigateur par défaut.
        }
    }

    // Code à usage unique signé avec le jeton : le jeton lui-même n'apparaît ni dans l'URL ni dans la ligne de commande.
    var url = UiAccess.LaunchUrl(endpoint, UiAccess.CreateLaunchCode(File.ReadAllText(paths.UiTokenFile).Trim(), DateTimeOffset.UtcNow));
    if (!BrowserLauncher.Open(url, browser))
    {
        Console.Error.WriteLine($"Navigateur « {browser} » introuvable : ouverture avec le navigateur par défaut.");
    }

    Console.WriteLine($"Interface ouverte : {endpoint.Url}");
    return 0;
}

// Affiche un résultat dans le terminal, même pour l'exécutable Windows sans console.
static async Task<int> WriteOutputAsync(Func<TextWriter, Task<int>> produce)
{
    WindowsConsole.AttachToParentConsole();
    var output = new StringWriter();
    var exitCode = await produce(output);
    Console.Write(output.ToString());
    return exitCode;
}

// Affiche un rapport dans le terminal (même pour l'exécutable Windows sans console) et l'enregistre.
static async Task<int> WriteReportAsync(string reportFile, Func<TextWriter, Task<int>> produce)
{
    WindowsConsole.AttachToParentConsole();
    var report = new StringWriter();
    var exitCode = await produce(report);
    Console.Write(report.ToString());
    await File.WriteAllTextAsync(reportFile, report.ToString());
    return exitCode;
}
