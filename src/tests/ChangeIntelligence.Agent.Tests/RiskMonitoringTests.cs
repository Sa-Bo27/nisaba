using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Application.Monitoring;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Domain.Risk;
using ChangeIntelligence.Domain.Rules;
using ChangeIntelligence.Infrastructure.Git.Execution;
using ChangeIntelligence.Infrastructure.Git.Readers;
using ChangeIntelligence.Infrastructure.Git.Tests;
using Microsoft.Extensions.Logging.Abstractions;

namespace ChangeIntelligence.Agent.Tests;

/// <summary>Analyse de risque par l'agent, sur de vrais dépôts.</summary>
public sealed class RiskMonitoringTests : IDisposable
{
    private readonly TempGitRepository _repo = TempGitRepository.Create();

    public void Dispose() => _repo.Dispose();

    private static string Lines(int count) => string.Concat(Enumerable.Range(0, count).Select(i => $"ligne {i}\n"));

    private static RepositoryMonitor Monitor(InMemoryChangeStore store, AgentOptions options)
    {
        var runner = new GitRunner("git", TimeSpan.FromSeconds(10));
        return new RepositoryMonitor(new GitProbe(runner), store, options.ToMonitoringSettings(), TimeProvider.System,
            NullLogger<RepositoryMonitor>.Instance, new CommitLogReader(runner), new ChangeSetReader(runner));
    }

    // Seuils abaissés : une modification de CI de 60 lignes suffit à atteindre « élevé ».
    private static AgentOptions LowThresholds(bool riskEnabled = true) => new()
    {
        Risk = new RiskOptions { Enabled = riskEnabled, MediumThreshold = 10, HighThreshold = 20 },
        Rules = new RulesOptions { ProtectedBranches = new() { Enabled = false } },
    };

    [Fact]
    public async Task WorkingTreeAndCommits_AreAssessed_AndHighRiskRaisesAlerts()
    {
        _repo.Write("README.md", "x");
        _repo.Commit("Base");
        var store = new InMemoryChangeStore();
        var monitor = Monitor(store, LowThresholds());
        RepositoryIdentity[] repos = [new(_repo.Path, "repo")];
        await monitor.RunCycleAsync(repos, CancellationToken.None);

        _repo.Write(".github/workflows/deploy.yml", Lines(60));
        _repo.Git("add", "-A");
        await monitor.RunCycleAsync(repos, CancellationToken.None);
        _repo.Git("commit", "-m", "Ajoute le déploiement");
        await monitor.RunCycleAsync(repos, CancellationToken.None);

        var commit = Assert.Single(store.Events, e => e.Type == EventType.NewCommit);
        Assert.NotNull(commit.Risk);
        Assert.Equal((ChangeSetKind.Commit, 60, RiskLevel.High), (commit.Risk.Kind, commit.Risk.Added, commit.Risk.Level));
        Assert.Contains(commit.Risk.Factors, f => f.Code == RiskFactorCodes.Category && f.Values["category"] == "ci");

        var alerts = store.Alerts.Where(a => a.Rule == RuleCodes.HighRiskChange).ToList();
        Assert.Equal(2, alerts.Count);
        Assert.StartsWith("working-tree:", alerts[0].Key);
        Assert.Equal(commit.AfterValue, alerts[1].Key);
    }

    [Fact]
    public async Task RiskDisabled_LeavesEventsUnassessed()
    {
        _repo.Write("README.md", "x");
        _repo.Commit("Base");
        var store = new InMemoryChangeStore();
        var monitor = Monitor(store, LowThresholds(riskEnabled: false));
        RepositoryIdentity[] repos = [new(_repo.Path, "repo")];
        await monitor.RunCycleAsync(repos, CancellationToken.None);

        _repo.Write(".github/workflows/deploy.yml", Lines(60));
        _repo.Commit("Ajoute le déploiement");
        await monitor.RunCycleAsync(repos, CancellationToken.None);

        Assert.Null(Assert.Single(store.Events, e => e.Type == EventType.NewCommit).Risk);
        Assert.DoesNotContain(store.Alerts, a => a.Rule == RuleCodes.HighRiskChange);
    }
}
