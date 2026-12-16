using ChangeIntelligence.Application.ReadModels;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Domain.Risk;

namespace ChangeIntelligence.Infrastructure.Persistence.Tests;

public sealed class RiskStorageTests : IAsyncLifetime
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 7, 10, 0, 0, TimeSpan.Zero);
    private static readonly string Repo = Path.Combine(Path.GetTempPath(), "repos", "alpha");

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ci-tests", "risk-" + Guid.NewGuid().ToString("N"));
    private SqliteChangeStore _store = null!;

    private static readonly RiskAssessment Assessment = new RiskAnalyzer(new RiskProfile()).Analyze(ChangeSetKind.Commit,
        [new FileDelta(".github/workflows/ci.yml", 40, 2), new FileDelta("src/Auth/Login.cs", 300, 10), new FileDelta("logo.png", null, null)],
        onProtectedBranch: true);

    public async Task InitializeAsync() => _store = await SqliteChangeStore.OpenAsync(Path.Combine(_directory, "changes.db"));

    public Task DisposeAsync()
    {
        SqliteChangeStore.ReleaseAllConnections();
        Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task CommitRisk_RoundTripsThroughBothReadPaths()
    {
        await _store.SaveObservationAsync(Repo, null,
            [new ChangeEvent(Repo, T0, EventType.NewCommit, "HEAD", "a", "b", Risk: Assessment)], CancellationToken.None);

        var recent = Assert.Single(await _store.GetRecentEventsAsync(10, CancellationToken.None)).Risk;
        var page = Assert.Single((await _store.GetEventPageAsync(new EventQuery(), CancellationToken.None)).Items).Risk;

        foreach (var risk in new[] { recent, page })
        {
            Assert.NotNull(risk);
            Assert.Equal((Assessment.Score, Assessment.Level, Assessment.Files), (risk.Score, risk.Level, risk.Files));
            Assert.Equal(Assessment.Factors.Select(f => (f.Code, f.Points)), risk.Factors.Select(f => (f.Code, f.Points)));
            Assert.Equal(Assessment.ImpactedFiles.Select(f => f.Path), risk.ImpactedFiles.Select(f => f.Path));
            Assert.Equal(["security", "ci"], risk.ImpactedFiles.Take(2).SelectMany(f => f.Categories));
        }
    }

    [Fact]
    public async Task WorkingTreeRisk_IsExposedOnRepositorySummaryAndDetail()
    {
        await _store.SaveObservationAsync(Repo, new RepositorySnapshot
        {
            RepositoryPath = Repo,
            CapturedAtUtc = T0,
            Branch = "main",
            HeadCommit = "abc",
            Entries = [new StatusEntry("src/Auth/Login.cs", FileChangeKind.Modified)],
            Risk = Assessment with { Kind = ChangeSetKind.WorkingTree },
        }, [new ChangeEvent(Repo, T0, EventType.FileModified, "Modifié", FilePath: "src/Auth/Login.cs")], CancellationToken.None);

        var summary = Assert.Single(await _store.GetRepositoriesAsync(CancellationToken.None));
        var detail = await _store.GetRepositoryAsync(summary.Id, CancellationToken.None);

        Assert.Equal((Assessment.Score, Assessment.Level), (summary.PendingRiskScore, summary.PendingRiskLevel));
        Assert.Equal(ChangeSetKind.WorkingTree, detail!.Risk!.Kind);
    }

    [Fact]
    public async Task RepositoryWithoutRisk_HasNoPendingScore()
    {
        await _store.SaveObservationAsync(Repo, new RepositorySnapshot { RepositoryPath = Repo, CapturedAtUtc = T0, Branch = "main", HeadCommit = "abc" },
            [new ChangeEvent(Repo, T0, EventType.FirstObserved, "Première observation")], CancellationToken.None);

        var summary = Assert.Single(await _store.GetRepositoriesAsync(CancellationToken.None));

        Assert.Null(summary.PendingRiskScore);
        Assert.Null(summary.PendingRiskLevel);
    }
}
