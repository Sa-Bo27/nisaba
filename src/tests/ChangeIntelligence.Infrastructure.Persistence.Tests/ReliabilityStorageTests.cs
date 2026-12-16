using ChangeIntelligence.Application.Monitoring;
using ChangeIntelligence.Application.Reporting;
using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Domain.Rules;
using Microsoft.Data.Sqlite;

namespace ChangeIntelligence.Infrastructure.Persistence.Tests;

public sealed class ReliabilityStorageTests : IAsyncLifetime
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly string Alpha = Path.Combine(Path.GetTempPath(), "repos", "rel-alpha");
    private static readonly string Beta = Path.Combine(Path.GetTempPath(), "repos", "rel-beta");

    private static readonly MonitoringSettings Settings = new(
        TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(30), 4, new RuleSet(), null);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ci-tests", "reliability-" + Guid.NewGuid().ToString("N"));
    private SqliteChangeStore _store = null!;

    private string DatabasePath => Path.Combine(_directory, "changes.db");

    public async Task InitializeAsync()
    {
        _store = await SqliteChangeStore.OpenAsync(DatabasePath);
        await _store.SaveRepositoriesAsync([new RepositoryIdentity(Alpha, "rel-alpha"), new RepositoryIdentity(Beta, "rel-beta")], T0, CancellationToken.None);
    }

    public Task DisposeAsync()
    {
        SqliteChangeStore.ReleaseAllConnections();
        Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }

    private static ProbeSample Sample(string repo, DateTimeOffset at, ProbeOutcome outcome = ProbeOutcome.Succeeded, double ms = 100) =>
        new(repo, at, outcome, TimeSpan.FromMilliseconds(ms));

    [Fact]
    public async Task Session_HeartbeatThenCleanEnd()
    {
        var id = await _store.StartSessionAsync("1.0.0", T0, CancellationToken.None);
        await _store.HeartbeatAsync(id, T0.AddMinutes(5), CancellationToken.None);
        await _store.EndSessionAsync(id, T0.AddMinutes(6), CancellationToken.None);

        var session = Assert.Single(await _store.GetSessionsAsync(T0.AddDays(-1), CancellationToken.None));
        Assert.Equal("1.0.0", session.Version);
        Assert.Equal(SessionEnd.Clean, session.End);
        Assert.Equal(T0.AddMinutes(6), session.EndedAtUtc);
        Assert.Equal(TimeSpan.FromMinutes(6), session.Duration);
    }

    [Fact]
    public async Task OpenSession_IsClosedAsUnclean_AtItsLastHeartbeat()
    {
        var id = await _store.StartSessionAsync("0.5.0", T0, CancellationToken.None);
        await _store.HeartbeatAsync(id, T0.AddHours(2), CancellationToken.None);

        Assert.Equal(1, await _store.CloseOpenSessionsAsync(CancellationToken.None));
        Assert.Equal(0, await _store.CloseOpenSessionsAsync(CancellationToken.None));

        var session = Assert.Single(await _store.GetSessionsAsync(T0.AddDays(-1), CancellationToken.None));
        Assert.Equal(SessionEnd.Unclean, session.End);
        Assert.Equal(T0.AddHours(2), session.EndedAtUtc);

        // Une session close n'est plus modifiée par un battement ou une fin tardive.
        await _store.EndSessionAsync(id, T0.AddHours(3), CancellationToken.None);
        Assert.Equal(SessionEnd.Unclean, Assert.Single(await _store.GetSessionsAsync(T0.AddDays(-1), CancellationToken.None)).End);
    }

    [Fact]
    public async Task Probes_AreAggregatedPerRepositoryAndHour()
    {
        await _store.RecordProbesAsync(
            [Sample(Alpha, T0.AddMinutes(1), ms: 100), Sample(Alpha, T0.AddMinutes(2), ProbeOutcome.Failed, 300), Sample(Beta, T0.AddMinutes(2))],
            CancellationToken.None);
        await _store.RecordProbesAsync(
            [Sample(Alpha, T0.AddMinutes(59), ProbeOutcome.TimedOut, 30_000), Sample(Alpha, T0.AddMinutes(61), ms: 50),
             Sample(Path.Combine(Path.GetTempPath(), "repos", "inconnu"), T0)],
            CancellationToken.None);

        var hours = await _store.GetRepositoryHealthAsync(T0.AddHours(-1), CancellationToken.None);
        var alpha = hours.Where(h => h.RepositoryName == "rel-alpha").OrderBy(h => h.HourUtc).ToList();

        Assert.Equal(2, alpha.Count);
        Assert.Equal((T0, 3, 2, 1, 30_400d, 30_000d), (alpha[0].HourUtc, alpha[0].Probes, alpha[0].Failures, alpha[0].TimedOut, alpha[0].TotalMs, alpha[0].MaxMs));
        Assert.Equal((T0.AddHours(1), 1, 0), (alpha[1].HourUtc, alpha[1].Probes, alpha[1].Failures));
        Assert.Single(hours, h => h.RepositoryName == "rel-beta");
        Assert.Equal(3, hours.Count);
    }

    [Fact]
    public async Task StorageSample_IsReplacedForTheSameDay()
    {
        var day = DateOnly.FromDateTime(T0.UtcDateTime);
        await _store.SaveStorageSampleAsync(day, 1_000, CancellationToken.None);
        await _store.SaveStorageSampleAsync(day, 2_000, CancellationToken.None);
        await _store.SaveRunAsync(new AgentRun(T0, T0.AddSeconds(1), AgentRunStatus.Succeeded, 2, 0, 0), CancellationToken.None);
        await _store.SaveStorageSampleAsync(day.AddDays(1), 3_000, CancellationToken.None);

        var samples = await _store.GetStorageSamplesAsync(day, CancellationToken.None);
        Assert.Equal([2_000L, 3_000L], samples.Select(s => s.DatabaseBytes));
        Assert.Equal([0L, 1L], samples.Select(s => s.Runs));
    }

    [Fact]
    public async Task Prune_RemovesOldMetrics_ButNeverTheRunningSession()
    {
        var old = await _store.StartSessionAsync("0.5.0", T0.AddDays(-200), CancellationToken.None);
        await _store.EndSessionAsync(old, T0.AddDays(-200), CancellationToken.None);
        await _store.StartSessionAsync("1.0.0", T0.AddDays(-150), CancellationToken.None);
        await _store.RecordProbesAsync([Sample(Alpha, T0.AddDays(-100)), Sample(Alpha, T0)], CancellationToken.None);
        await _store.SaveStorageSampleAsync(DateOnly.FromDateTime(T0.AddDays(-100).UtcDateTime), 1, CancellationToken.None);

        Assert.Equal(3, await _store.PruneReliabilityAsync(T0.AddDays(-90), CancellationToken.None));

        var session = Assert.Single(await _store.GetSessionsAsync(DateTimeOffset.MinValue, CancellationToken.None));
        Assert.True(session.IsRunning);
        Assert.Single(await _store.GetRepositoryHealthAsync(DateTimeOffset.MinValue, CancellationToken.None));
        Assert.Empty(await _store.GetStorageSamplesAsync(DateOnly.MinValue, CancellationToken.None));
    }

    [Fact]
    public async Task Schema_RefusesInconsistentHealthRows()
    {
        await using var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO RepositoryHealthHour (RepositoryId, HourUtc, Probes, Failures, TimedOut, TotalMs, MaxMs)
            VALUES ((SELECT MIN(Id) FROM Repository), '2026-11-02T09:00:00.0000000Z', 1, 2, 0, 1, 1);
            """;
        await Assert.ThrowsAsync<SqliteException>(() => command.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task Report_SummarizesSessionsCyclesRepositoriesAndVersions()
    {
        var now = T0.AddDays(1);
        // Trois sessions : 0.5.0 interrompue, puis 0.5.0 arrêtée proprement, puis 1.0.0 en cours.
        var first = await _store.StartSessionAsync("0.5.0", T0, CancellationToken.None);
        await _store.HeartbeatAsync(first, T0.AddHours(2), CancellationToken.None);
        await _store.CloseOpenSessionsAsync(CancellationToken.None);
        var second = await _store.StartSessionAsync("0.5.0", T0.AddHours(3), CancellationToken.None);
        await _store.EndSessionAsync(second, T0.AddHours(7), CancellationToken.None);
        await _store.StartSessionAsync("1.0.0", T0.AddHours(8), CancellationToken.None);

        // Alpha : en échec complet pendant 3 heures consécutives, puis rétabli. Beta : toujours sain.
        for (var hour = 0; hour < 5; hour++)
        {
            var outcome = hour is >= 1 and <= 3 ? ProbeOutcome.Failed : ProbeOutcome.Succeeded;
            await _store.RecordProbesAsync(
                [.. Enumerable.Range(0, 10).Select(i => Sample(Alpha, T0.AddHours(hour).AddMinutes(i), outcome)),
                 .. Enumerable.Range(0, 10).Select(i => Sample(Beta, T0.AddHours(hour).AddMinutes(i)))],
                CancellationToken.None);
        }

        for (var i = 0; i < 20; i++)
        {
            var status = i < 2 ? AgentRunStatus.Failed : i < 5 ? AgentRunStatus.PartialFailure : AgentRunStatus.Succeeded;
            var start = T0.AddMinutes(i);
            await _store.SaveRunAsync(new AgentRun(start, start.AddMilliseconds(100 + (i * 10)), status, 2, 0, 0), CancellationToken.None);
        }

        // Un cycle allongé par une mise en veille : exclu des durées.
        await _store.SaveRunAsync(new AgentRun(T0.AddHours(4), T0.AddHours(5), AgentRunStatus.Succeeded, 2, 0, 0), CancellationToken.None);
        await _store.SaveStorageSampleAsync(DateOnly.FromDateTime(T0.UtcDateTime), 1_000_000, CancellationToken.None);
        await _store.SaveStorageSampleAsync(DateOnly.FromDateTime(now.UtcDateTime), 1_500_000, CancellationToken.None);

        var report = await ReliabilityReport.BuildAsync(_store, _store, Settings, TimeSpan.FromDays(2), now, CancellationToken.None);

        Assert.Equal((3, 1, "1.0.0", T0.AddHours(8)), (report.Sessions.Starts, report.Sessions.Unclean, report.Sessions.CurrentVersion, report.Sessions.RunningSinceUtc));
        Assert.Equal(T0.AddHours(2), report.Sessions.LastUncleanUtc);
        Assert.Equal(VersionChangeOf("0.5.0", "1.0.0", T0.AddHours(8)), Assert.Single(report.Versions));

        var cycles = report.Cycles!;
        Assert.Equal((21, 1), (cycles.Runs, cycles.ExcludedFromDurations));
        Assert.Equal(2 / 21d, cycles.FailedRate, 6);
        Assert.Equal(3 / 21d, cycles.PartialRate, 6);
        Assert.Equal(290, cycles.MaxMs, 6);

        var alpha = report.Repositories[0];
        Assert.Equal(("rel-alpha", 50, 30, 3), (alpha.Name, alpha.Probes, alpha.Failures, alpha.LongestFailingHours));
        Assert.Equal(T0.AddHours(4), alpha.LastSuccessHourUtc);
        Assert.Equal(0, report.Repositories[1].FailureRate);

        Assert.Equal(500_000, report.Storage.GrowthBytesPerDay);
        var attention = Assert.Single(report.Attention);
        Assert.Equal(ReliabilityCodes.UnreliableRepository, attention.Code);
        Assert.Equal("rel-alpha", attention.Values["repository"]);
    }

    [Fact]
    public async Task Report_FlagsRepeatedUncleanShutdownsAndSlowCycles()
    {
        for (var i = 0; i < 3; i++)
        {
            await _store.StartSessionAsync("1.0.0", T0.AddHours(i), CancellationToken.None);
            await _store.CloseOpenSessionsAsync(CancellationToken.None);
        }

        for (var i = 0; i < 10; i++)
        {
            await _store.SaveRunAsync(new AgentRun(T0.AddMinutes(i), T0.AddMinutes(i).AddSeconds(25), AgentRunStatus.Succeeded, 2, 0, 0), CancellationToken.None);
        }

        var report = await ReliabilityReport.BuildAsync(_store, _store, Settings, TimeSpan.FromDays(1), T0.AddHours(5), CancellationToken.None);

        Assert.Equal([ReliabilityCodes.UncleanShutdowns, ReliabilityCodes.SlowCycles], report.Attention.Select(a => a.Code));
        Assert.Null(report.Sessions.RunningSinceUtc);
    }

    [Fact]
    public async Task Report_IsEmptyWithoutData()
    {
        var report = await ReliabilityReport.BuildAsync(_store, _store, Settings, TimeSpan.FromDays(7), T0, CancellationToken.None);

        Assert.Equal(0, report.Sessions.Starts);
        Assert.Null(report.Cycles);
        Assert.Empty(report.Repositories);
        Assert.Null(report.Storage.CurrentBytes);
        Assert.Empty(report.Attention);
    }

    private static VersionChange VersionChangeOf(string from, string to, DateTimeOffset at) => new(from, to, at);
}
