using ChangeIntelligence.Application.ReadModels;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Rules;

namespace ChangeIntelligence.Infrastructure.Persistence.Tests;

public sealed class AlertStorageTests : IAsyncLifetime
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly string Alpha = Path.Combine(Path.GetTempPath(), "repos", "alpha");
    private static readonly string Beta = Path.Combine(Path.GetTempPath(), "repos", "beta");

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ci-tests", "alerts-" + Guid.NewGuid().ToString("N"));
    private SqliteChangeStore _store = null!;

    public async Task InitializeAsync() => _store = await SqliteChangeStore.OpenAsync(Path.Combine(_directory, "changes.db"));

    public Task DisposeAsync()
    {
        SqliteChangeStore.ReleaseAllConnections();
        Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }

    private static ChangeEvent EnvModified(string repo, DateTimeOffset at) => new(repo, at, EventType.FileModified, "Modifié : .env", null, "Modified", ".env");

    private static RuleAlert SensitiveAlert(string repo, DateTimeOffset at, int? eventIndex = 0) =>
        new(repo, at, RuleCodes.SensitiveFile, AlertSeverity.Critical, ".env",
            new Dictionary<string, string> { ["file"] = ".env", ["change"] = "FileModified", ["pattern"] = ".env" }, eventIndex);

    private Task Save(string repo, DateTimeOffset at) =>
        _store.SaveObservationAsync(repo, null, [EnvModified(repo, at)], CancellationToken.None, [SensitiveAlert(repo, at)]);

    [Fact]
    public async Task Alert_IsStored_WithItsValues_AndLinkedToItsEvent()
    {
        await Save(Alpha, T0);

        var alert = Assert.Single((await _store.GetAlertPageAsync(new AlertQuery(), CancellationToken.None)).Items);
        var evt = Assert.Single((await _store.GetEventPageAsync(new EventQuery(), CancellationToken.None)).Items);

        Assert.Equal((RuleCodes.SensitiveFile, AlertSeverity.Critical, ".env", "alpha"), (alert.Rule, alert.Severity, alert.Key, alert.RepositoryName));
        Assert.Equal(evt.Id, alert.EventId);
        Assert.Equal(".env", alert.Values["pattern"]);
        Assert.Null(alert.AcknowledgedAtUtc);
    }

    [Fact]
    public async Task SameOpenAlert_IsNotDuplicated_ButComesBackAfterAcknowledgement()
    {
        await Save(Alpha, T0);
        await Save(Alpha, T0.AddMinutes(1));
        await Save(Beta, T0.AddMinutes(2));

        Assert.Equal(2, (await _store.GetAlertSummaryAsync(CancellationToken.None)).Open);

        var alphaAlert = (await _store.GetAlertPageAsync(new AlertQuery(), CancellationToken.None)).Items.Single(a => a.RepositoryName == "alpha");
        Assert.True(await _store.AcknowledgeAlertAsync(alphaAlert.Id, T0.AddMinutes(3), CancellationToken.None));
        Assert.False(await _store.AcknowledgeAlertAsync(alphaAlert.Id, T0.AddMinutes(4), CancellationToken.None));

        await Save(Alpha, T0.AddMinutes(5));

        var all = (await _store.GetAlertPageAsync(new AlertQuery(), CancellationToken.None)).Items;
        Assert.Equal(3, all.Count);
        Assert.Equal(2, (await _store.GetAlertPageAsync(new AlertQuery(OnlyOpen: true), CancellationToken.None)).Items.Count);
    }

    [Fact]
    public async Task FailureAlert_WithoutEvent_IsStored()
    {
        var alert = new RuleAlert(Alpha, T0, RuleCodes.CollectionFailing, AlertSeverity.Warning, "collection",
            new Dictionary<string, string> { ["minutes"] = "31", ["error"] = "délai dépassé" });

        await _store.SaveObservationAsync(Alpha, null, [], CancellationToken.None, [alert]);

        var stored = Assert.Single((await _store.GetAlertPageAsync(new AlertQuery(), CancellationToken.None)).Items);
        Assert.Null(stored.EventId);
        Assert.Equal("délai dépassé", stored.Values["error"]);
    }

    [Fact]
    public async Task Summary_CountsOpenAlertsBySeverity_AndAcknowledgeAllScopesByRepository()
    {
        await Save(Alpha, T0);
        await _store.SaveObservationAsync(Beta, null, [], CancellationToken.None,
            [new RuleAlert(Beta, T0, RuleCodes.MergeConflict, AlertSeverity.Warning, "a.cs", new Dictionary<string, string> { ["file"] = "a.cs" })]);

        Assert.Equal(new AlertSummary(2, 1, 1, 0), await _store.GetAlertSummaryAsync(CancellationToken.None));

        var betaId = (await _store.GetRepositoriesAsync(CancellationToken.None)).Single(r => r.DisplayName == "beta").Id;
        Assert.Equal(1, await _store.AcknowledgeAllAlertsAsync(T0.AddMinutes(1), betaId, CancellationToken.None));
        Assert.Equal(new AlertSummary(1, 1, 0, 0), await _store.GetAlertSummaryAsync(CancellationToken.None));

        Assert.Equal(1, await _store.AcknowledgeAllAlertsAsync(T0.AddMinutes(2), null, CancellationToken.None));
        Assert.Equal(new AlertSummary(0, 0, 0, 0), await _store.GetAlertSummaryAsync(CancellationToken.None));
    }

    [Fact]
    public async Task AlertPage_FiltersAndPaginates()
    {
        for (var i = 0; i < 5; i++)
        {
            await _store.SaveObservationAsync(Alpha, null, [], CancellationToken.None,
                [new RuleAlert(Alpha, T0.AddMinutes(i), RuleCodes.MergeConflict, AlertSeverity.Warning, $"f{i}.cs", new Dictionary<string, string>())]);
        }

        await Save(Alpha, T0.AddMinutes(10));

        var conflicts = await _store.GetAlertPageAsync(new AlertQuery(Rule: RuleCodes.MergeConflict, Limit: 3), CancellationToken.None);
        var next = await _store.GetAlertPageAsync(new AlertQuery(Rule: RuleCodes.MergeConflict, Limit: 3, Before: conflicts.NextBefore), CancellationToken.None);
        var critical = await _store.GetAlertPageAsync(new AlertQuery(Severity: AlertSeverity.Critical), CancellationToken.None);

        Assert.Equal(3, conflicts.Items.Count);
        Assert.Equal(2, next.Items.Count);
        Assert.Null(next.NextBefore);
        Assert.Equal(RuleCodes.SensitiveFile, Assert.Single(critical.Items).Rule);
    }
}
