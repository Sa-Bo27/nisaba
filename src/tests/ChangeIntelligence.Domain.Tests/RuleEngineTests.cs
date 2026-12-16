using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Domain.Rules;

namespace ChangeIntelligence.Domain.Tests;

public class GlobPatternTests
{
    [Theory]
    [InlineData("*.pem", "server.pem", true)]
    [InlineData("*.pem", "certs/deep/server.PEM", true)]
    [InlineData("*.pem", "server.pem.bak", false)]
    [InlineData(".env", "app/.env", true)]
    [InlineData(".env.*", "app/.env.local", true)]
    [InlineData(".env", "app/.environment", false)]
    [InlineData("id_rsa*", ".ssh/id_rsa.pub", true)]
    [InlineData("config/*.json", "config/prod.json", true)]
    [InlineData("config/*.json", "src/config/prod.json", false)]
    [InlineData("**/secrets/*.json", "a/b/secrets/db.json", true)]
    [InlineData("**/secrets/*.json", "secrets/db.json", true)]
    [InlineData("deploy/**", "deploy/k8s/prod/values.yaml", true)]
    [InlineData("appsettings.?.json", "appsettings.X.json", true)]
    [InlineData("a+b(c).txt", "a+b(c).txt", true)]
    public void Matches_LikeGitignore_CaseInsensitive(string pattern, string path, bool expected)
    {
        Assert.Equal(expected, new GlobPattern(pattern).IsMatch(path));
    }

    [Fact]
    public void UntrackedFolderEntry_IsMatchedOnItsName()
    {
        Assert.True(new GlobPattern("secrets").IsMatch("config/secrets/"));
    }
}

public class RuleEngineTests
{
    private const string Repo = "/repos/alpha";
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);

    private static ChangeEvent Commit(string before = "a1", string after = "b2", string? subject = "Corrige le build") =>
        new(Repo, T0, EventType.NewCommit, "HEAD", before, after,
            Commits: subject is null ? null : new CommitLog([new CommitInfo(after, "Zoé", T0, subject + "\n\nDétail")], false));

    private static ChangeEvent File(EventType type, string path) => new(Repo, T0, type, "x", null, type.ToString(), path);

    private static RuleEngine Engine(RuleSet? rules = null) => new(rules ?? new RuleSet());

    [Fact]
    public void CommitOnProtectedBranch_RaisesWarning_WithCommitDetails()
    {
        var alert = Assert.Single(Engine().Evaluate(Repo, "main", [Commit()]));

        Assert.Equal((RuleCodes.ProtectedBranchCommit, AlertSeverity.Warning, "b2", 0), (alert.Rule, alert.Severity, alert.Key, alert.EventIndex));
        Assert.Equal("main", alert.Values["branch"]);
        Assert.Equal("Corrige le build", alert.Values["subject"]);
        Assert.Equal("1", alert.Values["commits"]);
    }

    [Theory]
    [InlineData("feature/login")]
    [InlineData(null)]
    public void CommitElsewhere_OrDetached_RaisesNothing(string? branch)
    {
        Assert.Empty(Engine().Evaluate(Repo, branch, [Commit()]));
    }

    [Fact]
    public void ProtectedBranches_AreConfigurable_CaseInsensitive()
    {
        var rules = new RuleSet { ProtectedBranches = ["develop", "release"] };

        Assert.Single(Engine(rules).Evaluate(Repo, "Develop", [Commit()]));
        Assert.Empty(Engine(rules).Evaluate(Repo, "main", [Commit()]));
    }

    [Theory]
    [InlineData(EventType.FileModified, ".env")]
    [InlineData(EventType.FileAdded, "deploy/certs/server.key")]
    [InlineData(EventType.FileUntracked, "id_ed25519")]
    [InlineData(EventType.FileDeleted, "keys/store.pfx")]
    public void SensitiveFileChange_RaisesCritical(EventType type, string path)
    {
        var alert = Assert.Single(Engine().Evaluate(Repo, "main", [File(type, path)]));

        Assert.Equal((RuleCodes.SensitiveFile, AlertSeverity.Critical, path), (alert.Rule, alert.Severity, alert.Key));
        Assert.Equal(type.ToString(), alert.Values["change"]);
    }

    [Fact]
    public void OrdinaryFiles_AndRevertedChanges_RaiseNothing()
    {
        Assert.Empty(Engine().Evaluate(Repo, "main",
            [File(EventType.FileModified, "src/app.cs"), File(EventType.FileReverted, ".env"), File(EventType.FileModified, "appsettings.json")]));
    }

    [Fact]
    public void ConflictOnSensitiveFile_RaisesBothAlerts_LinkedToTheirEvents()
    {
        var alerts = Engine().Evaluate(Repo, "main", [File(EventType.FileModified, "a.cs"), File(EventType.FileConflicted, ".env")]);

        Assert.Equal([RuleCodes.MergeConflict, RuleCodes.SensitiveFile], alerts.Select(a => a.Rule));
        Assert.All(alerts, a => Assert.Equal(1, a.EventIndex));
    }

    [Fact]
    public void DisabledRules_RaiseNothing()
    {
        var rules = new RuleSet { ProtectedBranchesEnabled = false, SensitiveFilesEnabled = false, MergeConflictsEnabled = false };

        Assert.Empty(Engine(rules).Evaluate(Repo, "main", [Commit(), File(EventType.FileConflicted, ".env")]));
    }

    [Fact]
    public void CollectionFailure_AlertsOnlyAfterTheConfiguredDuration()
    {
        var engine = Engine(new RuleSet { CollectionFailureMinutes = 30 });

        Assert.Null(engine.EvaluateFailure(Repo, T0, T0.AddMinutes(29), "délai dépassé"));
        var alert = engine.EvaluateFailure(Repo, T0, T0.AddMinutes(31), "délai dépassé");

        Assert.NotNull(alert);
        Assert.Equal((RuleCodes.CollectionFailing, "31", "délai dépassé"), (alert.Rule, alert.Values["minutes"], alert.Values["error"]));
        Assert.Null(alert.EventIndex);
    }
}

public class HighRiskRuleTests
{
    private const string Repo = "/repos/alpha";
    private static readonly DateTimeOffset T0 = new(2026, 11, 7, 10, 0, 0, TimeSpan.Zero);

    private static ChangeIntelligence.Domain.Risk.RiskAssessment Risk(int score, ChangeIntelligence.Domain.Risk.RiskLevel level) =>
        new(ChangeIntelligence.Domain.Risk.ChangeSetKind.Commit, score, level, 12, 900, 40,
            [new ChangeIntelligence.Domain.Risk.RiskFactor("category", 15, new Dictionary<string, string> { ["category"] = "ci", ["files"] = "1" }),
             new ChangeIntelligence.Domain.Risk.RiskFactor("size", 22, new Dictionary<string, string> { ["lines"] = "940" })],
            [], []);

    [Fact]
    public void HighRiskCommit_RaisesAnAlert_WithItsMainFactors()
    {
        var commit = new ChangeEvent(Repo, T0, EventType.NewCommit, "HEAD", "a1", "b2", Risk: Risk(72, ChangeIntelligence.Domain.Risk.RiskLevel.High));

        var alert = Assert.Single(new RuleEngine(new RuleSet { ProtectedBranchesEnabled = false }).Evaluate(Repo, "feature/x", [commit]));

        Assert.Equal((RuleCodes.HighRiskChange, "b2", "72"), (alert.Rule, alert.Key, alert.Values["score"]));
        Assert.Equal("size,category:ci", alert.Values["factors"]);
    }

    [Fact]
    public void MediumRiskCommit_RaisesNothing()
    {
        var commit = new ChangeEvent(Repo, T0, EventType.NewCommit, "HEAD", "a1", "b2", Risk: Risk(45, ChangeIntelligence.Domain.Risk.RiskLevel.Medium));

        Assert.Empty(new RuleEngine(new RuleSet()).Evaluate(Repo, "feature/x", [commit]));
    }

    [Fact]
    public void HighRiskWorkingTree_IsKeyedByItsBaseCommit()
    {
        var snapshot = new RepositorySnapshot
        {
            RepositoryPath = Repo,
            CapturedAtUtc = T0,
            Branch = "feature/x",
            HeadCommit = "c3",
            Risk = Risk(65, ChangeIntelligence.Domain.Risk.RiskLevel.High),
        };

        var alert = Assert.Single(new RuleEngine(new RuleSet()).Evaluate(Repo, "feature/x", [], snapshot));
        var disabled = new RuleEngine(new RuleSet { HighRiskEnabled = false }).Evaluate(Repo, "feature/x", [], snapshot);

        Assert.Equal("working-tree:c3", alert.Key);
        Assert.Null(alert.EventIndex);
        Assert.Empty(disabled);
    }
}
