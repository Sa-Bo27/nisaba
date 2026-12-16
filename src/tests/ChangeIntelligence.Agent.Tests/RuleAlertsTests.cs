using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Agent.Hosting;
using ChangeIntelligence.Agent.Web;
using ChangeIntelligence.Application.Monitoring;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Domain.Rules;
using ChangeIntelligence.Infrastructure.Git.Execution;
using ChangeIntelligence.Infrastructure.Git.Readers;
using ChangeIntelligence.Infrastructure.Git.Tests;
using ChangeIntelligence.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging.Abstractions;

namespace ChangeIntelligence.Agent.Tests;

/// <summary>Règles évaluées par l'agent sur de vrais dépôts.</summary>
public sealed class RuleMonitoringTests : IDisposable
{
    private readonly TempGitRepository _repo = TempGitRepository.Create();

    public void Dispose() => _repo.Dispose();

    private sealed class ManualTime(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static RepositoryMonitor Monitor(InMemoryChangeStore store, TimeProvider? time = null, AgentOptions? options = null)
    {
        var runner = new GitRunner("git", TimeSpan.FromSeconds(10));
        return new RepositoryMonitor(new GitProbe(runner), store, (options ?? new AgentOptions()).ToMonitoringSettings(), time ?? TimeProvider.System,
            NullLogger<RepositoryMonitor>.Instance, new CommitLogReader(runner));
    }

    [Fact]
    public async Task CommitOnMain_AndSensitiveFile_RaiseOneAlertEach()
    {
        _repo.Write("a.txt", "1");
        _repo.Commit("Base");
        var store = new InMemoryChangeStore();
        var monitor = Monitor(store);
        RepositoryIdentity[] repos = [new(_repo.Path, "repo")];
        await monitor.RunCycleAsync(repos, CancellationToken.None);

        _repo.Write("a.txt", "2");
        _repo.Commit("Correctif direct sur main");
        _repo.Write(".env", "SECRET=1");
        await monitor.RunCycleAsync(repos, CancellationToken.None);
        File.SetLastWriteTimeUtc(Path.Combine(_repo.Path, ".env"), DateTime.UtcNow.AddMinutes(1));
        await monitor.RunCycleAsync(repos, CancellationToken.None);

        Assert.Equal([RuleCodes.ProtectedBranchCommit, RuleCodes.SensitiveFile], store.Alerts.Select(a => a.Rule));
        Assert.Equal("Correctif direct sur main", store.Alerts[0].Values["subject"]);
        Assert.Equal(".env", store.Alerts[1].Key);
    }

    [Fact]
    public async Task CommitOnFeatureBranch_RaisesNothing()
    {
        _repo.Write("a.txt", "1");
        _repo.Commit("Base");
        _repo.Git("checkout", "-b", "feature/x");
        var store = new InMemoryChangeStore();
        var monitor = Monitor(store);
        RepositoryIdentity[] repos = [new(_repo.Path, "repo")];
        await monitor.RunCycleAsync(repos, CancellationToken.None);

        _repo.Write("a.txt", "2");
        _repo.Commit("Travail en cours");
        await monitor.RunCycleAsync(repos, CancellationToken.None);

        Assert.Empty(store.Alerts);
    }

    [Fact]
    public async Task LongCollectionFailure_RaisesOneAlertPerEpisode()
    {
        var time = new ManualTime(new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero));
        var store = new InMemoryChangeStore();
        var monitor = Monitor(store, time);
        var missing = Path.Combine(Path.GetTempPath(), "ci-tests", "missing-" + Guid.NewGuid().ToString("N"));
        RepositoryIdentity[] repos = [new(missing, "missing")];

        await monitor.RunCycleAsync(repos, CancellationToken.None);
        time.Now = time.Now.AddMinutes(20);
        await monitor.RunCycleAsync(repos, CancellationToken.None);
        Assert.Empty(store.Alerts);

        time.Now = time.Now.AddMinutes(15);
        await monitor.RunCycleAsync(repos, CancellationToken.None);
        time.Now = time.Now.AddMinutes(30);
        await monitor.RunCycleAsync(repos, CancellationToken.None);

        var alert = Assert.Single(store.Alerts);
        Assert.Equal((RuleCodes.CollectionFailing, "35"), (alert.Rule, alert.Values["minutes"]));
    }

    [Fact]
    public async Task DisabledRules_InConfiguration_RaiseNothing()
    {
        _repo.Write("a.txt", "1");
        _repo.Commit("Base");
        var options = new AgentOptions
        {
            Rules = new RulesOptions
            {
                ProtectedBranches = new() { Enabled = false },
                SensitiveFiles = new() { Enabled = false },
            },
        };
        var store = new InMemoryChangeStore();
        var monitor = Monitor(store, options: options);
        RepositoryIdentity[] repos = [new(_repo.Path, "repo")];
        await monitor.RunCycleAsync(repos, CancellationToken.None);

        _repo.Write(".env", "x");
        _repo.Commit("Commit sur main");
        _repo.Write("id_rsa", "x");
        await monitor.RunCycleAsync(repos, CancellationToken.None);

        Assert.Empty(store.Alerts);
    }
}

/// <summary>Endpoints des alertes : lecture, règles, et seule écriture de l'API (acquittement).</summary>
public sealed class AlertApiTests : IAsyncLifetime
{
    private readonly AgentPaths _paths = new(Path.Combine(Path.GetTempPath(), "ci-tests", "alertapi-" + Guid.NewGuid().ToString("N")));
    private readonly string _repo = Path.Combine(Path.GetTempPath(), "repos", "alpha");
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private string _token = null!;

    public async Task InitializeAsync()
    {
        _paths.EnsureDirectories();
        var store = await SqliteChangeStore.OpenAsync(_paths.DatabaseFile);
        var now = DateTimeOffset.UtcNow;
        await store.SaveObservationAsync(_repo, null, [], CancellationToken.None,
        [
            new RuleAlert(_repo, now, RuleCodes.SensitiveFile, AlertSeverity.Critical, ".env", new Dictionary<string, string> { ["file"] = ".env" }),
            new RuleAlert(_repo, now, RuleCodes.MergeConflict, AlertSeverity.Warning, "a.cs", new Dictionary<string, string> { ["file"] = "a.cs" }),
        ]);

        _app = AgentApplication.Build([], _paths, new AgentOptions(), store, includeWorker: false,
            configure: builder => builder.WebHost.UseTestServer());
        await _app.StartAsync();
        _client = _app.GetTestClient();
        _token = File.ReadAllText(_paths.UiTokenFile);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
        SqliteChangeStore.ReleaseAllConnections();
        Directory.Delete(_paths.Root, recursive: true);
    }

    private async Task<JsonElement> Json(string path) =>
        JsonDocument.Parse(await (await _client.GetAsync(path)).Content.ReadAsStringAsync()).RootElement;

    private HttpRequestMessage Write(string path, string? origin = null, bool withHeader = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (withHeader)
        {
            request.Headers.Add(LocalWebApi.WriteHeader, "1");
        }

        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        return request;
    }

    private async Task<long> FirstOpenAlertId() =>
        (await Json("/api/alerts?open=true")).GetProperty("items")[0].GetProperty("id").GetInt64();

    [Fact]
    public async Task Alerts_AreListedAndSummarized_AlsoInStatus()
    {
        var alerts = await Json("/api/alerts?open=true");
        var critical = await Json("/api/alerts?severity=critical");
        var status = await Json("/api/status");

        Assert.Equal(2, alerts.GetProperty("items").GetArrayLength());
        Assert.Equal("sensitiveFile", Assert.Single(critical.GetProperty("items").EnumerateArray()).GetProperty("rule").GetString());
        Assert.Equal(2, status.GetProperty("alerts").GetProperty("open").GetInt32());
        Assert.Equal(1, status.GetProperty("alerts").GetProperty("critical").GetInt32());
    }

    [Fact]
    public async Task Rules_ExposeTheActiveConfiguration()
    {
        var rules = await Json("/api/rules");

        Assert.True(rules.GetProperty("protectedBranchesEnabled").GetBoolean());
        Assert.Contains("main", rules.GetProperty("protectedBranches").EnumerateArray().Select(b => b.GetString()));
        Assert.Equal(30, rules.GetProperty("collectionFailureMinutes").GetInt32());
    }

    [Fact]
    public async Task Acknowledge_Succeeds_WithHeaderFromTheSameOrigin()
    {
        var id = await FirstOpenAlertId();

        Assert.Equal(HttpStatusCode.NoContent, (await _client.SendAsync(Write($"/api/alerts/{id}/acknowledge", "http://localhost"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(Write($"/api/alerts/{id}/acknowledge"))).StatusCode);
        Assert.Equal(1, (await Json("/api/alerts/summary")).GetProperty("open").GetInt32());
    }

    [Fact]
    public async Task Write_WithoutDedicatedHeader_IsForbidden()
    {
        var id = await FirstOpenAlertId();

        var response = await _client.SendAsync(Write($"/api/alerts/{id}/acknowledge", withHeader: false));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(2, (await Json("/api/alerts/summary")).GetProperty("open").GetInt32());
    }

    [Fact]
    public async Task Write_FromForeignOrigin_IsForbidden()
    {
        var response = await _client.SendAsync(Write("/api/alerts/acknowledge-all", origin: "http://evil.example"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Write_WithoutSession_IsUnauthorized()
    {
        using var anonymous = _app.GetTestClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(Write("/api/alerts/acknowledge-all"))).StatusCode);
    }

    [Fact]
    public async Task AcknowledgeAll_ReturnsTheCount()
    {
        var response = await _client.SendAsync(Write("/api/alerts/acknowledge-all"));
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

        Assert.Equal(2, body.GetProperty("acknowledged").GetInt32());
        Assert.Equal(0, (await Json("/api/alerts/summary")).GetProperty("open").GetInt32());
    }
}
