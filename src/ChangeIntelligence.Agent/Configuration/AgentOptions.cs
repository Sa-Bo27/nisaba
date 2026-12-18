using System.Text.Json;
using System.Text.Json.Serialization;
using ChangeIntelligence.Agent.Platform;
using ChangeIntelligence.Application.Digests;
using ChangeIntelligence.Application.Maintenance;
using ChangeIntelligence.Application.Monitoring;
using ChangeIntelligence.Domain.Digests;
using ChangeIntelligence.Infrastructure.Git.Discovery;
using Serilog.Events;

namespace ChangeIntelligence.Agent.Configuration;

/// <summary>Contenu de config.json. Une clé absente garde sa valeur par défaut.</summary>
public sealed record AgentOptions
{
    public int ScanIntervalSeconds { get; init; } = 20;

    public int DiscoveryIntervalMinutes { get; init; } = 10;

    public string GitExecutable { get; init; } = "git";

    public IReadOnlyList<string> Roots { get; init; } = DiscoveryOptions.DefaultRoots;

    public IReadOnlyList<string> ExcludedDirectoryNames { get; init; } = DiscoveryOptions.DefaultExcludedDirectoryNames;

    public IReadOnlyList<string> ExcludedPaths { get; init; } = [];

    public int MaxDepth { get; init; } = 6;

    /// <summary>
    /// Dépôts (ou dossiers parents) autorisés à déclarer un filtre dans leur propre configuration (git-crypt,
    /// <c>git lfs install --local</c>). Ailleurs, un tel dépôt est refusé : Git lancerait le programme du filtre.
    /// </summary>
    public IReadOnlyList<string> TrustedRepositories { get; init; } = [];

    /// <summary>Contacterait les serveurs Git : non pris en charge dans le MVP.</summary>
    public bool FetchRemotes { get; init; }

    public int MaxConcurrentRepositories { get; init; } = 2;

    public int CommandTimeoutSeconds { get; init; } = 10;

    /// <summary>Ancienne clé, remplacée par <c>retention.logDays</c> (acceptée tant que la nouvelle est absente).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LogRetentionDays { get; init; }

    public string LogLevel { get; init; } = nameof(LogEventLevel.Information);

    /// <summary>Interface web locale (127.0.0.1 uniquement). Désactivée : l'agent surveille sans rien exposer.</summary>
    public bool UiEnabled { get; init; } = true;

    /// <summary>Port de l'interface ; s'il est occupé, un port libre est choisi. 0 = toujours un port libre.</summary>
    public int UiPort { get; init; } = 47820;

    /// <summary>Navigateur utilisé par --open : default, chrome, edge ou firefox (surchargé par --browser).</summary>
    public string UiBrowser { get; init; } = "default";

    /// <summary>Règles d'alerte (V0.3) : branches protégées, fichiers sensibles, conflits, collecte en échec.</summary>
    public RulesOptions Rules { get; init; } = new();

    /// <summary>Analyse de risque des commits et du travail en cours (V0.4).</summary>
    public RiskOptions Risk { get; init; } = new();

    /// <summary>Modèle d'IA local pour les rapports d'activité (V0.5), désactivé par défaut.</summary>
    public AiOptions Ai { get; init; } = new();

    /// <summary>Rapports d'activité : conservation, préparation des emails (V0.5).</summary>
    public DigestOptions Digest { get; init; } = new();

    /// <summary>Durées de conservation de l'historique (V1.0, D30).</summary>
    public RetentionOptions Retention { get; init; } = new();

    /// <summary>Import de l'historique Git au premier passage sur un dépôt (V1.3, D35).</summary>
    public HistoryOptions History { get; init; } = new();

    /// <summary>Durée de conservation des logs : nouvelle clé, sinon l'ancienne, sinon 14 jours.</summary>
    [JsonIgnore]
    public int EffectiveLogRetentionDays => Retention.LogDays ?? LogRetentionDays ?? RetentionOptions.DefaultLogDays;

    /// <summary>Politique de rétention effective : valeurs de config.json, anciennes clés, puis valeurs par défaut.</summary>
    public RetentionPolicy ToRetentionPolicy()
    {
        var defaults = RetentionPolicy.Default;
        return new RetentionPolicy(
            Retention.EventDays ?? defaults.EventDays,
            Retention.SnapshotDays ?? defaults.SnapshotDays,
            Retention.RunDays ?? defaults.RunDays,
            Retention.AcknowledgedAlertDays ?? defaults.AcknowledgedAlertDays,
            Retention.DigestDays ?? Digest.RetentionDays ?? defaults.DigestDays,
            Retention.ReliabilityDays ?? defaults.ReliabilityDays);
    }

    /// <summary>Anciennes clés encore utilisées : à remplacer, sans empêcher le démarrage.</summary>
    public IReadOnlyList<string> DeprecationWarnings()
    {
        var warnings = new List<string>();
        if (LogRetentionDays is not null && Retention.LogDays is null)
        {
            warnings.Add("logRetentionDays est remplacée par retention.logDays : déplacer la valeur dans la section retention.");
        }

        if (Digest.RetentionDays is not null && Retention.DigestDays is null)
        {
            warnings.Add("digest.retentionDays est remplacée par retention.digestDays : déplacer la valeur dans la section retention.");
        }

        return warnings;
    }

    [JsonIgnore]
    public TimeSpan ScanInterval => TimeSpan.FromSeconds(ScanIntervalSeconds);

    [JsonIgnore]
    public TimeSpan DiscoveryInterval => TimeSpan.FromMinutes(DiscoveryIntervalMinutes);

    [JsonIgnore]
    public TimeSpan CommandTimeout => TimeSpan.FromSeconds(CommandTimeoutSeconds);

    [JsonIgnore]
    public LogEventLevel MinimumLogLevel =>
        Enum.TryParse<LogEventLevel>(LogLevel, ignoreCase: true, out var level) ? level : LogEventLevel.Information;

    /// <summary>Paramètres de la surveillance et des rapports (couche application).</summary>
    public MonitoringSettings ToMonitoringSettings() =>
        new(ScanInterval, CommandTimeout, MaxConcurrentRepositories, Rules.ToRuleSet(), Risk.Enabled ? Risk.ToProfile() : null);

    /// <summary>Paramètres des rapports d'activité (couche application).</summary>
    public DigestSettings ToDigestSettings() => new()
    {
        Model = Ai.Model,
        MaxCodeBytes = Ai.MaxCodeBytes,
        MaxFileBytes = Ai.MaxFileBytes,
        PromptLimits = DigestPromptLimits.Default with { MaxCommits = Ai.MaxCommitsPerRepository },
        JobTimeout = TimeSpan.FromSeconds(Ai.JobTimeoutSeconds),
        SubjectPrefix = string.IsNullOrWhiteSpace(Digest.SubjectPrefix) ? null : Digest.SubjectPrefix,
        RememberRecipients = Digest.RememberRecipients,
        SensitivePatterns = Rules.ToRuleSet().SensitivePatterns,
    };

    public DiscoveryOptions ToDiscoveryOptions() => new()
    {
        Roots = Roots,
        ExcludedDirectoryNames = ExcludedDirectoryNames,
        ExcludedPaths = ExcludedPaths,
        MaxDepth = MaxDepth,
    };

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        Range(ScanIntervalSeconds, 5, 3600, nameof(ScanIntervalSeconds));
        Range(DiscoveryIntervalMinutes, 1, 1440, nameof(DiscoveryIntervalMinutes));
        Range(MaxDepth, 0, 32, nameof(MaxDepth));
        Range(MaxConcurrentRepositories, 1, 16, nameof(MaxConcurrentRepositories));
        Range(CommandTimeoutSeconds, 1, 300, nameof(CommandTimeoutSeconds));
        if (LogRetentionDays is { } logDays)
        {
            Range(logDays, 1, 365, nameof(LogRetentionDays));
        }

        foreach (var (name, value, min, max) in Retention.Bounds())
        {
            if (value is { } days && (days < min || days > max))
            {
                errors.Add($"{name} = {days} : attendu entre {min} et {max}.");
            }
        }

        // Ancienne et nouvelle clé à la fois, avec des valeurs différentes : laquelle croire ?
        if (LogRetentionDays is { } oldLog && Retention.LogDays is { } newLog && oldLog != newLog)
        {
            errors.Add($"logRetentionDays ({oldLog}) et retention.logDays ({newLog}) se contredisent : supprimer logRetentionDays.");
        }

        if (Digest.RetentionDays is { } oldDigest && Retention.DigestDays is { } newDigest && oldDigest != newDigest)
        {
            errors.Add($"digest.retentionDays ({oldDigest}) et retention.digestDays ({newDigest}) se contredisent : supprimer digest.retentionDays.");
        }

        if (string.IsNullOrWhiteSpace(GitExecutable))
        {
            errors.Add("gitExecutable ne peut pas être vide.");
        }

        if (Roots.Count == 0 || Roots.Any(string.IsNullOrWhiteSpace))
        {
            errors.Add("roots doit contenir au moins un chemin non vide.");
        }

        if (TrustedRepositories.Any(string.IsNullOrWhiteSpace))
        {
            errors.Add("trustedRepositories ne peut pas contenir de chemin vide.");
        }

        if (!Enum.TryParse<LogEventLevel>(LogLevel, ignoreCase: true, out _))
        {
            errors.Add($"logLevel « {LogLevel} » invalide (attendu : {string.Join(", ", Enum.GetNames<LogEventLevel>())}).");
        }

        if (UiPort != 0 && (UiPort < 1024 || UiPort > 65535))
        {
            errors.Add($"uiPort = {UiPort} : attendu 0 (port libre) ou entre 1024 et 65535.");
        }

        if (!BrowserLauncher.IsKnown(UiBrowser))
        {
            errors.Add($"uiBrowser « {UiBrowser} » invalide (attendu : {string.Join(", ", BrowserLauncher.Names)}).");
        }

        errors.AddRange(Rules.Validate());
        errors.AddRange(Risk.Validate());
        errors.AddRange(Ai.Validate());
        errors.AddRange(Digest.Validate());
        errors.AddRange(History.Validate(ToRetentionPolicy().EventDays));

        if (FetchRemotes)
        {
            errors.Add("fetchRemotes n'est pas encore pris en charge : laisser à false.");
        }

        return errors;

        void Range(int value, int min, int max, string name)
        {
            if (value < min || value > max)
            {
                errors.Add($"{JsonNamingPolicy.CamelCase.ConvertName(name)} = {value} : attendu entre {min} et {max}.");
            }
        }
    }
}

public sealed class AgentConfigurationException(string message, Exception? inner = null) : Exception(message, inner);

public static class AgentOptionsLoader
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true,
    };

    /// <summary>
    /// Développement (D36) : remplace <c>uiPort</c>, pour qu'un agent lancé depuis le code ne prenne pas le port de la
    /// version installée (qui tourne en permanence). Utilisé par launchSettings.json et l'AppHost Aspire.
    /// </summary>
    public const string UiPortVariable = "NISABA_UI_PORT";

    /// <summary>Applique <see cref="UiPortVariable"/> s'il est défini ; les bornes sont vérifiées par <see cref="AgentOptions.Validate"/>.</summary>
    public static AgentOptions WithPortOverride(AgentOptions options, string? portText)
    {
        if (string.IsNullOrWhiteSpace(portText))
        {
            return options;
        }

        return int.TryParse(portText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port)
            ? options with { UiPort = port }
            : throw new AgentConfigurationException($"{UiPortVariable} = « {portText} » : attendu un numéro de port.");
    }

    /// <summary>Lit config.json, après l'avoir créé avec les valeurs par défaut s'il n'existe pas.</summary>
    /// <exception cref="AgentConfigurationException">Fichier illisible, clé inconnue ou valeur invalide.</exception>
    public static AgentOptions LoadOrCreate(string path)
    {
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(new AgentOptions { Retention = RetentionOptions.Defaults }, SerializerOptions));
        }

        AgentOptions? options;
        try
        {
            options = JsonSerializer.Deserialize<AgentOptions>(File.ReadAllText(path), SerializerOptions);
        }
        catch (JsonException ex)
        {
            throw new AgentConfigurationException($"{path} : {ex.Message}", ex);
        }

        if (options is null)
        {
            throw new AgentConfigurationException($"{path} : le fichier ne contient pas d'objet JSON.");
        }

        options = WithPortOverride(options, Environment.GetEnvironmentVariable(UiPortVariable));
        var errors = options.Validate();
        if (errors.Count > 0)
        {
            throw new AgentConfigurationException($"{path} : configuration invalide.{Environment.NewLine}- {string.Join(Environment.NewLine + "- ", errors)}");
        }

        return options;
    }
}
