using ChangeIntelligence.Agent.Cli;
using ChangeIntelligence.Agent.Hosting;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Infrastructure.Persistence;

namespace ChangeIntelligence.Agent.Tests;

public sealed class PilotReportTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 24, 18, 0, 0, TimeSpan.Zero);

    private readonly AgentPaths _paths = new(Path.Combine(Path.GetTempPath(), "ci-tests", "report-" + Guid.NewGuid().ToString("N")));
    private readonly string _repoA = Path.Combine(Path.GetTempPath(), "repos", "alpha");
    private readonly string _repoB = Path.Combine(Path.GetTempPath(), "repos", "beta");

    public PilotReportTests() => _paths.EnsureDirectories();

    public void Dispose()
    {
        SqliteChangeStore.ReleaseAllConnections();
        Directory.Delete(_paths.Root, recursive: true);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private async Task<(int ExitCode, string Output)> Report(double hours = 24)
    {
        using var output = new StringWriter();
        var exitCode = await PilotReport.RunAsync(_paths, TimeSpan.FromHours(hours), new FixedTime(Now), output);
        return (exitCode, output.ToString());
    }

    private async Task<SqliteChangeStore> SeedRunsAsync(DateTimeOffset from, int count, TimeSpan every, AgentRunStatus status = AgentRunStatus.Succeeded)
    {
        var store = await SqliteChangeStore.OpenAsync(_paths.DatabaseFile);
        for (var i = 0; i < count; i++)
        {
            var start = from + every * i;
            await store.SaveRunAsync(new AgentRun(start, start.AddMilliseconds(100 + i), status, 2, 0, 0), CancellationToken.None);
        }

        return store;
    }

    private static Task Save(SqliteChangeStore store, ChangeEvent evt) =>
        store.SaveObservationAsync(evt.RepositoryPath, null, [evt], CancellationToken.None);

    [Fact]
    public async Task MissingDatabase_ReportsAndFails()
    {
        var (exitCode, output) = await Report();

        Assert.Equal(1, exitCode);
        Assert.Contains("Aucune base", output);
    }

    [Fact]
    public async Task HealthyPilot_HasNoAttentionPoints()
    {
        var store = await SeedRunsAsync(Now.AddHours(-2), 360, TimeSpan.FromSeconds(20));
        await Save(store, new ChangeEvent(_repoA, Now.AddHours(-2), EventType.FirstObserved, "Première observation : main"));
        await Save(store, new ChangeEvent(_repoA, Now.AddHours(-1), EventType.NewCommit, "HEAD : aaaaaaa → bbbbbbb", "a", "b"));
        await Save(store, new ChangeEvent(_repoA, Now.AddMinutes(-30), EventType.FileModified, "Modifié : x.cs", null, "Modified", "x.cs"));

        var (exitCode, output) = await Report(hours: 2);

        Assert.Equal(0, exitCode);
        Assert.Contains("360 cycle(s)", output);
        Assert.Contains("agent actif 100 %", output);
        Assert.Contains("Succeeded 360", output);
        Assert.Contains("Événements : 3", output);
        Assert.Contains("HEAD : aaaaaaa → bbbbbbb", output);
        Assert.DoesNotContain("Interruptions", output);
        Assert.Contains("Aucun : agent actif", output);
    }

    [Fact]
    public async Task Anomalies_AreListedAsAttentionPoints()
    {
        var store = await SeedRunsAsync(Now.AddHours(-3), 30, TimeSpan.FromSeconds(20));
        await SeedRunsAsync(Now.AddHours(-1), 30, TimeSpan.FromSeconds(20)); // ~2 h sans cycle : veille
        await SeedRunsAsync(Now.AddMinutes(-5), 1, TimeSpan.FromSeconds(20), AgentRunStatus.Failed);

        await Save(store, new ChangeEvent(_repoA, Now.AddHours(-3), EventType.FirstObserved, "Première observation"));
        await Save(store, new ChangeEvent(_repoA, Now.AddHours(-1), EventType.FirstObserved, "Première observation"));
        for (var i = 0; i < 12; i++)
        {
            await Save(store, new ChangeEvent(_repoB, Now.AddMinutes(-50 + i), EventType.FileModified, "Modifié à nouveau : obj/cache.json",
                nameof(FileChangeKind.Modified), nameof(FileChangeKind.Modified), "obj/cache.json"));
        }

        await Save(store, new ChangeEvent(_repoB, Now.AddMinutes(-10), EventType.ProbeFailed, "Collecte impossible : délai", AfterValue: "délai de 10 s dépassé"));

        var (exitCode, output) = await Report();

        Assert.Equal(0, exitCode);
        Assert.Contains("Couverture : agent actif", output);
        Assert.Contains("Agent actif seulement", output);
        Assert.Contains("cycle(s) entièrement en échec", output);
        Assert.Contains("alpha : 2 « premières observations »", output);
        Assert.Contains("12  beta/obj/cache.json", output);
        Assert.Contains("délai de 10 s dépassé", output);
        Assert.DoesNotContain("Aucun : agent actif", output);
    }

    [Fact]
    public async Task RecentInstallation_CoverageStartsAtFirstCycle()
    {
        // Agent installé il y a 10 min et actif depuis : la fenêtre de 24 h ne doit pas compter comme interrompue.
        await SeedRunsAsync(Now.AddMinutes(-10), 30, TimeSpan.FromSeconds(20));

        var (_, output) = await Report(hours: 24);

        Assert.Contains("agent actif 100 %", output);
        Assert.Contains("Aucun : agent actif", output);
    }

    [Fact]
    public async Task CycleStretchedBySleep_IsExcludedFromDurations()
    {
        var store = await SeedRunsAsync(Now.AddMinutes(-10), 30, TimeSpan.FromSeconds(20));
        // Mise en veille pendant un cycle : 591 s mesurées (cas réel du pilote).
        await store.SaveRunAsync(new AgentRun(Now.AddMinutes(-1), Now.AddMinutes(-1).AddSeconds(591), AgentRunStatus.Succeeded, 2, 0, 0), CancellationToken.None);

        var (_, output) = await Report(hours: 0.2);

        Assert.Contains("1 cycle(s) allongé(s) par une mise en veille", output);
        Assert.Contains("max 129 ms", output);
    }

    [Fact]
    public async Task Period_FiltersOlderData()
    {
        var store = await SeedRunsAsync(Now.AddHours(-30), 3, TimeSpan.FromSeconds(20));
        await Save(store, new ChangeEvent(_repoA, Now.AddHours(-30), EventType.FirstObserved, "ancien"));

        var (_, output) = await Report(hours: 24);

        Assert.Contains("Aucun cycle sur la période", output);
        Assert.Contains("Événements : 0", output);
    }
}
