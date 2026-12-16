using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Application.Monitoring;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Infrastructure.Git.Execution;
using ChangeIntelligence.Infrastructure.Git.Readers;
using ChangeIntelligence.Infrastructure.Git.Tests;
using Microsoft.Extensions.Logging.Abstractions;

namespace ChangeIntelligence.Agent.Tests;

public sealed class CommitEnrichmentTests : IDisposable
{
    private readonly TempGitRepository _repo = TempGitRepository.Create();

    public void Dispose() => _repo.Dispose();

    private static RepositoryMonitor Monitor(InMemoryChangeStore store, string git = "git")
    {
        var runner = new GitRunner(git, TimeSpan.FromSeconds(10));
        return new RepositoryMonitor(new GitProbe(new GitRunner("git", TimeSpan.FromSeconds(10))), store, new AgentOptions().ToMonitoringSettings(), TimeProvider.System,
            NullLogger<RepositoryMonitor>.Instance, new CommitLogReader(runner));
    }

    [Fact]
    public async Task NewCommitEvent_CarriesTheCommitsThatArrived()
    {
        _repo.Write("a.txt", "1");
        _repo.Commit("Base");
        var store = new InMemoryChangeStore();
        var monitor = Monitor(store);
        RepositoryIdentity[] repos = [new(_repo.Path, "repo")];
        await monitor.RunCycleAsync(repos, CancellationToken.None);

        _repo.Write("a.txt", "2");
        _repo.Git("add", "-A");
        _repo.Git("commit", "-m", "Ajoute la fonctionnalité", "-m", "Explication détaillée.");
        _repo.Write("b.txt", "3");
        _repo.Commit("Deuxième commit");
        await monitor.RunCycleAsync(repos, CancellationToken.None);

        var commitEvent = Assert.Single(store.Events, e => e.Type == EventType.NewCommit);
        Assert.NotNull(commitEvent.Commits);
        Assert.Equal(["Deuxième commit", "Ajoute la fonctionnalité\n\nExplication détaillée."], commitEvent.Commits.Commits.Select(c => c.Message));
        Assert.All(commitEvent.Commits.Commits, c => Assert.Equal("Test", c.Author));
        Assert.Null(Assert.Single(store.Events, e => e.Type == EventType.FirstObserved).Commits);
    }

    [Fact]
    public async Task UnreadableCommits_KeepTheEvent_WithoutDetails()
    {
        _repo.Write("a.txt", "1");
        _repo.Commit("Base");
        var store = new InMemoryChangeStore();
        // Le lecteur de commits utilise un Git introuvable ; la collecte, elle, fonctionne.
        var monitor = Monitor(store, git: "git-introuvable-" + Guid.NewGuid().ToString("N"));
        RepositoryIdentity[] repos = [new(_repo.Path, "repo")];
        await monitor.RunCycleAsync(repos, CancellationToken.None);

        _repo.Write("a.txt", "2");
        _repo.Commit("Suite");
        var run = await monitor.RunCycleAsync(repos, CancellationToken.None);

        Assert.Equal(AgentRunStatus.Succeeded, run.Status);
        Assert.Null(Assert.Single(store.Events, e => e.Type == EventType.NewCommit).Commits);
    }
}
