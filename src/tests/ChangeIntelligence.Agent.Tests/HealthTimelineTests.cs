using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Application.Reporting;
using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Infrastructure.Persistence;

namespace ChangeIntelligence.Agent.Tests;

public sealed class HealthTimelineTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 10, 29, 12, 0, 0, TimeSpan.Zero);
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ci-tests", "health-" + Guid.NewGuid().ToString("N"));
    private SqliteChangeStore _store = null!;

    public async Task InitializeAsync() => _store = await SqliteChangeStore.OpenAsync(Path.Combine(_directory, "changes.db"));

    public Task DisposeAsync()
    {
        SqliteChangeStore.ReleaseAllConnections();
        Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }

    private Task Run(DateTimeOffset start, double milliseconds, AgentRunStatus status = AgentRunStatus.Succeeded) =>
        _store.SaveRunAsync(new AgentRun(start, start.AddMilliseconds(milliseconds), status, 2, 0, 0), CancellationToken.None);

    [Fact]
    public async Task Buckets_AggregateDurationsAndStatuses_AndExcludeSleepStretchedCycles()
    {
        // Première heure : cycles toutes les 20 s, dont un échec et un cycle « allongé par la veille ».
        for (var i = 0; i < 180; i++)
        {
            await Run(Now.AddHours(-2).AddSeconds(20 * i), 100 + (i % 3) * 10, i == 5 ? AgentRunStatus.Failed : AgentRunStatus.Succeeded);
        }

        await Run(Now.AddHours(-1).AddSeconds(-30), 600_000);
        // Deuxième heure : aucun cycle (poste en veille), puis reprise.
        await Run(Now.AddMinutes(-1), 90);

        var timeline = await HealthTimeline.BuildAsync(_store, new AgentOptions().ToMonitoringSettings(), TimeSpan.FromHours(2), Now, 12, CancellationToken.None);

        Assert.Equal(12, timeline.Buckets.Count);
        Assert.Equal(600, timeline.BucketSeconds);
        Assert.Equal(182, timeline.Buckets.Sum(b => b.Runs));
        Assert.Equal(1, timeline.Buckets.Sum(b => b.Failed));
        Assert.All(timeline.Buckets.Where(b => b.MaxMs is not null), b => Assert.True(b.MaxMs < 1_000));
        Assert.Equal(110, timeline.Buckets[0].MedianMs);
        Assert.Null(timeline.Buckets[8].MedianMs);
    }

    [Fact]
    public async Task Gaps_ListEveryInterruption_InChronologicalOrder()
    {
        await Run(Now.AddHours(-3), 100);
        await Run(Now.AddHours(-2), 100);
        await Run(Now.AddMinutes(-30), 100);
        await Run(Now.AddMinutes(-29).AddSeconds(-40), 100);

        var timeline = await HealthTimeline.BuildAsync(_store, new AgentOptions().ToMonitoringSettings(), TimeSpan.FromHours(24), Now, 24, CancellationToken.None);

        // L'historique commence au premier cycle (il y a 3 h), pas 24 h plus tôt.
        Assert.Equal(Now.AddHours(-3), timeline.SinceUtc);
        Assert.Equal(3, timeline.TotalGaps);
        Assert.Equal([Now.AddHours(-3), Now.AddHours(-2), Now.AddMinutes(-29).AddSeconds(-40)], timeline.Gaps.Select(g => g.FromUtc));
    }

    [Fact]
    public async Task EmptyHistory_ReturnsEmptyBuckets()
    {
        var timeline = await HealthTimeline.BuildAsync(_store, new AgentOptions().ToMonitoringSettings(), TimeSpan.FromHours(24), Now, 96, CancellationToken.None);

        Assert.Equal(96, timeline.Buckets.Count);
        Assert.All(timeline.Buckets, b => Assert.Equal(0, b.Runs));
        Assert.Equal(1, timeline.TotalGaps);
    }
}
