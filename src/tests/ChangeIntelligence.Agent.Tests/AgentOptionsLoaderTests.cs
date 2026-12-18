using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Infrastructure.Git.Discovery;

namespace ChangeIntelligence.Agent.Tests;

public sealed class AgentOptionsLoaderTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ci-tests", "config-" + Guid.NewGuid().ToString("N"));

    private string ConfigPath => Path.Combine(_directory, "config.json");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private AgentOptions LoadJson(string json)
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(ConfigPath, json);
        return AgentOptionsLoader.LoadOrCreate(ConfigPath);
    }

    [Fact]
    public void MissingFile_IsCreatedWithDefaults_AndReloadable()
    {
        var options = AgentOptionsLoader.LoadOrCreate(ConfigPath);

        Assert.True(File.Exists(ConfigPath));
        Assert.Equal(new AgentOptions().ScanIntervalSeconds, options.ScanIntervalSeconds);
        Assert.Equal(DiscoveryOptions.DefaultRoots, options.Roots);

        var written = File.ReadAllText(ConfigPath);
        Assert.Contains("\"scanIntervalSeconds\": 20", written);
        // Racines du système courant (D34), écrites telles quelles (JSON échappe les barres obliques inverses).
        Assert.Contains(System.Text.Json.JsonSerializer.Serialize(DiscoveryOptions.DefaultRoots[0]), written);
        Assert.Equal(options.Roots, AgentOptionsLoader.LoadOrCreate(ConfigPath).Roots);
    }

    [Fact]
    public void NewFile_ShowsEveryRetentionDuration_WithoutTheOldKeys()
    {
        var options = AgentOptionsLoader.LoadOrCreate(ConfigPath);
        var written = File.ReadAllText(ConfigPath);

        Assert.Contains("\"retention\": {", written);
        Assert.Contains("\"eventDays\": 365", written);
        Assert.Contains("\"logDays\": 14", written);
        Assert.DoesNotContain("logRetentionDays", written);
        Assert.DoesNotContain("\"retentionDays\"", written);
        Assert.Equal(Application.Maintenance.RetentionPolicy.Default, options.ToRetentionPolicy());
        Assert.Empty(options.DeprecationWarnings());
    }

    [Fact]
    public void OldRetentionKeys_AreStillHonoured_WithAWarning()
    {
        var options = LoadJson("""{ "logRetentionDays": 30, "digest": { "retentionDays": 60 } }""");

        Assert.Equal(30, options.EffectiveLogRetentionDays);
        Assert.Equal(60, options.ToRetentionPolicy().DigestDays);
        Assert.Equal(2, options.DeprecationWarnings().Count);
    }

    [Fact]
    public void NewRetentionKeys_WinAndSilenceTheWarning_WhenBothAgree()
    {
        var options = LoadJson("""{ "logRetentionDays": 30, "retention": { "logDays": 30, "eventDays": 730, "snapshotDays": 7 } }""");

        Assert.Equal(30, options.EffectiveLogRetentionDays);
        Assert.Equal((730, 7, 30), (options.ToRetentionPolicy().EventDays, options.ToRetentionPolicy().SnapshotDays, options.ToRetentionPolicy().RunDays));
        Assert.Empty(options.DeprecationWarnings());
    }

    [Theory]
    [InlineData("""{ "logRetentionDays": 30, "retention": { "logDays": 20 } }""", "se contredisent")]
    [InlineData("""{ "digest": { "retentionDays": 30 }, "retention": { "digestDays": 20 } }""", "se contredisent")]
    [InlineData("""{ "retention": { "eventDays": 30 } }""", "retention.eventDays = 30")]
    [InlineData("""{ "retention": { "runDays": 400 } }""", "retention.runDays = 400")]
    [InlineData("""{ "retention": { "purgeEverything": true } }""", "purgeEverything")]
    public void InvalidRetention_IsRejected(string json, string expected)
    {
        var ex = Assert.Throws<AgentConfigurationException>(() => LoadJson(json));
        Assert.Contains(expected, ex.Message);
    }

    /// <summary>
    /// Mise à jour (D31) : l'agent n'écrit jamais config.json, donc le fichier créé par une version précédente
    /// doit rester valide tel quel. Ces fichiers sont ceux que chaque version publiée crée au premier lancement.
    /// </summary>
    [Theory]
    [InlineData("v0.1.0", 1)]
    [InlineData("v0.2.0", 1)]
    [InlineData("v0.3.0", 1)]
    [InlineData("v0.4.0", 1)]
    [InlineData("v0.5.0", 2)]
    public void ConfigFromEveryPreviousVersion_IsStillAccepted(string version, int deprecatedKeys)
    {
        Directory.CreateDirectory(_directory);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Configs", $"config-{version}.json"), ConfigPath);
        var before = File.ReadAllText(ConfigPath);

        var options = AgentOptionsLoader.LoadOrCreate(ConfigPath);

        Assert.Equal(before, File.ReadAllText(ConfigPath));
        Assert.Equal(deprecatedKeys, options.DeprecationWarnings().Count);
        Assert.Equal(14, options.EffectiveLogRetentionDays);
        Assert.Equal(Application.Maintenance.RetentionPolicy.Default, options.ToRetentionPolicy());
    }

    [Fact]
    public void ConfigurationFromSpecification_IsAccepted()
    {
        var options = LoadJson("""
            {
              "scanIntervalSeconds": 20,
              "gitExecutable": "git",
              "roots": [
                "%USERPROFILE%\\source",
                "%USERPROFILE%\\repos",
                "%USERPROFILE%\\Projects",
                "%USERPROFILE%\\Documents\\Git"
              ],
              "excludedDirectoryNames": ["node_modules", "bin", "obj", ".vs"],
              "fetchRemotes": false,
              "maxConcurrentRepositories": 2,
              "commandTimeoutSeconds": 10,
              "logRetentionDays": 14
            }
            """);

        Assert.Equal(4, options.ExcludedDirectoryNames.Count);
        Assert.Equal(TimeSpan.FromSeconds(10), options.CommandTimeout);
    }

    [Fact]
    public void PartialFile_OverridesOnlyGivenKeys_AndReplacesLists()
    {
        var options = LoadJson("""
            {
              // commentaire autorisé
              "ScanIntervalSeconds": 60,
              "roots": ["~/code"],
            }
            """);

        Assert.Equal(60, options.ScanIntervalSeconds);
        Assert.Equal(["~/code"], options.Roots);
        Assert.Equal(new AgentOptions().MaxConcurrentRepositories, options.MaxConcurrentRepositories);
        Assert.Equal(DiscoveryOptions.DefaultExcludedDirectoryNames, options.ExcludedDirectoryNames);
    }

    [Fact]
    public void UnknownKey_IsRejected()
    {
        var ex = Assert.Throws<AgentConfigurationException>(() => LoadJson("""{ "scanIntervalSecond": 20 }"""));

        Assert.Contains("scanIntervalSecond", ex.Message);
    }

    [Fact]
    public void MalformedJson_IsRejectedWithPath()
    {
        var ex = Assert.Throws<AgentConfigurationException>(() => LoadJson("{ \"roots\": [ "));

        Assert.Contains(ConfigPath, ex.Message);
    }

    [Theory]
    [InlineData("""{ "scanIntervalSeconds": 0 }""", "scanIntervalSeconds")]
    [InlineData("""{ "maxConcurrentRepositories": 0 }""", "maxConcurrentRepositories")]
    [InlineData("""{ "commandTimeoutSeconds": 1000 }""", "commandTimeoutSeconds")]
    [InlineData("""{ "roots": [] }""", "roots")]
    [InlineData("""{ "gitExecutable": " " }""", "gitExecutable")]
    [InlineData("""{ "logLevel": "Bavard" }""", "logLevel")]
    [InlineData("""{ "fetchRemotes": true }""", "fetchRemotes")]
    [InlineData("""{ "uiBrowser": "netscape" }""", "uiBrowser")]
    [InlineData("""{ "uiPort": 80 }""", "uiPort")]
    [InlineData("""{ "trustedRepositories": [""] }""", "trustedRepositories")]
    [InlineData("""{ "rules": { "collectionFailures": { "afterMinutes": 0 } } }""", "afterMinutes")]
    [InlineData("""{ "rules": { "sensitiveFiles": { "patterns": [""] } } }""", "patterns")]
    [InlineData("""{ "rules": { "protectedBranch": {} } }""", "protectedBranch")]
    [InlineData("""{ "risk": { "mediumThreshold": 70, "highThreshold": 60 } }""", "risk.mediumThreshold")]
    [InlineData("""{ "risk": { "categories": [{ "name": "ci", "weight": 99, "patterns": ["x"] }] } }""", "risk.categories")]
    [InlineData("""{ "risk": { "codeExtensions": ["cs"] } }""", "codeExtensions")]
    [InlineData("""{ "history": { "importDays": 400 } }""", "history.importDays")]
    [InlineData("""{ "history": { "importDays": -1 } }""", "history.importDays")]
    [InlineData("""{ "history": { "importDays": 200 }, "retention": { "eventDays": 120 } }""", "retention.eventDays")]
    [InlineData("""{ "history": { "maxCommits": 0 } }""", "history.maxCommits")]
    public void InvalidValues_AreRejectedWithClearMessage(string json, string expectedKey)
    {
        var ex = Assert.Throws<AgentConfigurationException>(() => LoadJson(json));

        Assert.Contains(expectedKey, ex.Message);
    }

    [Fact]
    public void Rules_PartialSection_KeepsOtherDefaults()
    {
        var options = LoadJson("""
            {
              "rules": {
                "protectedBranches": { "branches": ["develop"] },
                "sensitiveFiles": { "enabled": false }
              }
            }
            """);

        var rules = options.Rules.ToRuleSet();
        Assert.Equal(["develop"], rules.ProtectedBranches);
        Assert.True(rules.ProtectedBranchesEnabled);
        Assert.False(rules.SensitiveFilesEnabled);
        Assert.Equal(ChangeIntelligence.Domain.Rules.RuleSet.DefaultSensitivePatterns, rules.SensitivePatterns);
        Assert.Equal(30, rules.CollectionFailureMinutes);
    }

    [Fact]
    public void History_DefaultsToNinetyDays_AndCanBeDisabled()
    {
        var defaults = LoadJson("{}").History.ToSettings();
        Assert.Equal(new ChangeIntelligence.Application.Monitoring.HistoryImportSettings(90, 500), defaults);
        Assert.True(defaults.Enabled);

        Assert.False(LoadJson("""{ "history": { "importDays": 0 } }""").History.ToSettings().Enabled);
    }

    [Fact]
    public void UiPortVariable_ReplacesTheConfiguredPort_ForDevelopment()
    {
        var options = new AgentOptions();

        Assert.Same(options, AgentOptionsLoader.WithPortOverride(options, null));
        Assert.Same(options, AgentOptionsLoader.WithPortOverride(options, " "));
        Assert.Equal(47821, AgentOptionsLoader.WithPortOverride(options, "47821").UiPort);
        Assert.Contains("uiPort", Assert.Single(AgentOptionsLoader.WithPortOverride(options, "80").Validate()));
        Assert.Throws<AgentConfigurationException>(() => AgentOptionsLoader.WithPortOverride(options, "-1"));
        Assert.Throws<AgentConfigurationException>(() => AgentOptionsLoader.WithPortOverride(options, "abc"));
    }
}
