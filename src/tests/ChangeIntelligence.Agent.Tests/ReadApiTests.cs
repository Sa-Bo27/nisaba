using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Agent.Hosting;
using ChangeIntelligence.Application.Monitoring;
using ChangeIntelligence.Application.Reporting;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ChangeIntelligence.Agent.Tests;

/// <summary>Endpoints de lecture de l'interface, sur une base remplie de données de test.</summary>
public sealed class ReadApiTests : IAsyncLifetime
{
    private readonly AgentPaths _paths = new(Path.Combine(Path.GetTempPath(), "ci-tests", "readapi-" + Guid.NewGuid().ToString("N")));
    private readonly string _alpha = Path.Combine(Path.GetTempPath(), "repos", "alpha");
    private readonly string _beta = Path.Combine(Path.GetTempPath(), "repos", "beta");
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _paths.EnsureDirectories();
        var store = await SqliteChangeStore.OpenAsync(_paths.DatabaseFile);
        var now = DateTimeOffset.UtcNow;

        await store.SaveRepositoriesAsync([new RepositoryIdentity(_alpha, "alpha"), new RepositoryIdentity(_beta, "beta")], now, CancellationToken.None);
        await store.SaveObservationAsync(_alpha, Snapshot(_alpha, now.AddMinutes(-5), new StatusEntry("app.cs", FileChangeKind.Modified)),
            [new ChangeEvent(_alpha, now.AddMinutes(-5), EventType.FirstObserved, "Première observation")], CancellationToken.None);
        for (var i = 0; i < 3; i++)
        {
            await store.SaveObservationAsync(_beta, null,
                [new ChangeEvent(_beta, now.AddMinutes(-4 + i), EventType.NewCommit, $"HEAD commit {i}", $"h{i}", $"h{i + 1}")], CancellationToken.None);
        }

        // Deux cycles séparés de 54 min : l'agent a été interrompu pendant presque toute l'heure.
        await store.SaveRunAsync(new AgentRun(now.AddMinutes(-55), now.AddMinutes(-55).AddMilliseconds(90), AgentRunStatus.Succeeded, 2, 0, 0), CancellationToken.None);
        await store.SaveRunAsync(new AgentRun(now.AddMinutes(-1), now.AddMinutes(-1).AddMilliseconds(120), AgentRunStatus.Succeeded, 2, 0, 0), CancellationToken.None);

        _ = await store.StartSessionAsync("1.0.0", now.AddHours(-2), CancellationToken.None);
        await store.RecordProbesAsync(
            [new ProbeSample(_beta, now.AddMinutes(-3), ProbeOutcome.TimedOut, TimeSpan.FromSeconds(30)), new ProbeSample(_alpha, now.AddMinutes(-3), ProbeOutcome.Succeeded, TimeSpan.FromMilliseconds(80))],
            CancellationToken.None);

        _app = AgentApplication.Build([], _paths, new AgentOptions(), store, includeWorker: false,
            configure: builder => builder.WebHost.UseTestServer());
        _app.Services.GetRequiredService<AgentState>().RecordDiscovery([new RepositoryIdentity(_alpha, "alpha")]);
        await _app.StartAsync();

        _client = _app.GetTestClient();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", File.ReadAllText(_paths.UiTokenFile));
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
        SqliteChangeStore.ReleaseAllConnections();
        Directory.Delete(_paths.Root, recursive: true);
    }

    private static RepositorySnapshot Snapshot(string repo, DateTimeOffset at, params StatusEntry[] entries) => new()
    {
        RepositoryPath = repo,
        CapturedAtUtc = at,
        Branch = "main",
        HeadCommit = "abc",
        Entries = entries,
    };

    private async Task<JsonElement> GetJson(string path, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await _client.GetAsync(path);
        Assert.Equal(expected, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
    }

    [Fact]
    public async Task Reliability_ReportsSessionsAndRepositoryHealth()
    {
        var root = await GetJson("/api/reliability?days=7");

        Assert.Equal("1.0.0", root.GetProperty("sessions").GetProperty("currentVersion").GetString());
        var repositories = root.GetProperty("repositories").EnumerateArray().ToList();
        Assert.Equal("beta", repositories[0].GetProperty("name").GetString());
        Assert.Equal(1, repositories[0].GetProperty("timedOut").GetInt32());
        Assert.Equal(2, root.GetProperty("cycles").GetProperty("runs").GetInt32());
    }

    [Fact]
    public async Task Storage_ShowsPolicyTablesAndVolumes()
    {
        var root = await GetJson("/api/storage");

        Assert.Equal(365, root.GetProperty("policy").GetProperty("eventDays").GetInt32());
        Assert.Equal(14, root.GetProperty("logDays").GetInt32());
        var tables = root.GetProperty("tables").EnumerateArray().ToDictionary(t => t.GetProperty("table").GetString()!, t => t.GetProperty("rows").GetInt64());
        Assert.Equal(4, tables["ChangeEvent"]);
        Assert.True(root.GetProperty("volumes").GetProperty("databaseBytes").GetInt64() > 0);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, root.GetProperty("lastPurge").ValueKind);
    }

    [Theory]
    [InlineData("/api/reliability?days=0")]
    [InlineData("/api/reliability?days=91")]
    public async Task Reliability_RejectsInvalidPeriod(string path) => await GetJson(path, HttpStatusCode.BadRequest);

    [Theory]
    [InlineData("/api/repositories")]
    [InlineData("/api/repositories/1")]
    [InlineData("/api/events")]
    [InlineData("/api/runs")]
    [InlineData("/api/report")]
    [InlineData("/api/health")]
    public async Task AllReadEndpoints_RequireAuthentication(string path)
    {
        using var anonymous = _app.GetTestClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task Repositories_ListStateActivityAndMonitoring()
    {
        var repositories = await GetJson("/api/repositories");

        Assert.Equal(2, repositories.GetArrayLength());
        var alpha = repositories[0];
        Assert.Equal("alpha", alpha.GetProperty("displayName").GetString());
        Assert.Equal("main", alpha.GetProperty("branch").GetString());
        Assert.Equal(1, alpha.GetProperty("pendingChanges").GetInt32());
        Assert.True(alpha.GetProperty("isMonitored").GetBoolean());
        Assert.Equal("FirstObserved", alpha.GetProperty("lastEventType").GetString());

        var beta = repositories[1];
        Assert.False(beta.GetProperty("isMonitored").GetBoolean());
        Assert.Equal(3, beta.GetProperty("eventCount").GetInt32());
    }

    [Fact]
    public async Task RepositoryDetail_ReturnsEntries_Or404()
    {
        var id = (await GetJson("/api/repositories"))[0].GetProperty("id").GetInt64();

        var detail = await GetJson($"/api/repositories/{id}");

        Assert.Equal("alpha", detail.GetProperty("repository").GetProperty("displayName").GetString());
        var entry = detail.GetProperty("entries")[0];
        Assert.Equal(("app.cs", "Modified"), (entry.GetProperty("path").GetString(), entry.GetProperty("kind").GetString()));
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/repositories/9999")).StatusCode);
    }

    [Fact]
    public async Task Events_FilterAndPaginate()
    {
        var firstPage = await GetJson("/api/events?types=NewCommit&limit=2");
        var nextBefore = firstPage.GetProperty("nextBefore").GetInt64();
        var secondPage = await GetJson($"/api/events?types=newcommit&limit=2&before={nextBefore}");

        Assert.Equal(["HEAD commit 2", "HEAD commit 1"], firstPage.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("summary").GetString()));
        Assert.Equal("HEAD commit 0", Assert.Single(secondPage.GetProperty("items").EnumerateArray()).GetProperty("summary").GetString());
        Assert.Equal(JsonValueKind.Null, secondPage.GetProperty("nextBefore").ValueKind);
    }

    [Fact]
    public async Task Events_SearchAndRepositoryFilter()
    {
        var alphaId = (await GetJson("/api/repositories"))[0].GetProperty("id").GetInt64();

        var search = await GetJson("/api/events?search=commit%201");
        var byRepository = await GetJson($"/api/events?repositoryId={alphaId}");

        Assert.Equal("HEAD commit 1", Assert.Single(search.GetProperty("items").EnumerateArray()).GetProperty("summary").GetString());
        Assert.Equal("FirstObserved", Assert.Single(byRepository.GetProperty("items").EnumerateArray()).GetProperty("type").GetString());
    }

    [Fact]
    public async Task Events_UnknownType_IsValidationProblem()
    {
        var problem = await GetJson("/api/events?types=NewCommit,Bogus", HttpStatusCode.BadRequest);

        Assert.Contains("Bogus", problem.GetProperty("errors").GetProperty("types")[0].GetString());
    }

    [Fact]
    public async Task Runs_ReturnRecentCycles()
    {
        var runs = await GetJson("/api/runs?hours=1");

        Assert.Equal(2, runs.GetArrayLength());
        Assert.All(runs.EnumerateArray(), run => Assert.Equal("Succeeded", run.GetProperty("status").GetString()));
    }

    [Theory]
    [InlineData("/api/runs?hours=0")]
    [InlineData("/api/runs?hours=1000")]
    [InlineData("/api/report?hours=-3")]
    public async Task InvalidPeriod_IsValidationProblem(string path)
    {
        var problem = await GetJson(path, HttpStatusCode.BadRequest);

        Assert.True(problem.GetProperty("errors").TryGetProperty("hours", out _));
    }

    [Fact]
    public async Task Report_IsStructuredJson_WithAttentionCodes()
    {
        var report = await GetJson("/api/report?hours=1");

        Assert.Equal(4, report.GetProperty("eventCount").GetInt32());
        Assert.Equal(2, report.GetProperty("runs").GetProperty("count").GetInt32());
        Assert.Equal(2, report.GetProperty("runs").GetProperty("statuses").GetProperty("Succeeded").GetInt32());
        Assert.Equal("NewCommit", report.GetProperty("eventTypes")[0].GetProperty("type").GetString());
        // 54 min sans cycle sur 55 min d'historique : couverture faible signalée par code.
        var attention = report.GetProperty("attention").EnumerateArray().Select(a => a.GetProperty("code").GetString()).ToList();
        Assert.Contains(AttentionCodes.LowCoverage, attention);
    }
}
