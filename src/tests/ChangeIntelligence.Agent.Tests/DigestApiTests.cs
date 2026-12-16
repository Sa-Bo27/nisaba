using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Agent.Hosting;
using ChangeIntelligence.Agent.Web;
using ChangeIntelligence.Application.Digests;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Digests;
using ChangeIntelligence.Domain.Risk;
using ChangeIntelligence.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ChangeIntelligence.Agent.Tests;

/// <summary>Parcours complet d'un rapport par l'API : aperçu → génération (workflow simulé) → correction → brouillon d'email.</summary>
public sealed class DigestApiTests : IAsyncLifetime
{
    private readonly AgentPaths _paths = new(Path.Combine(Path.GetTempPath(), "ci-tests", "digest-api-" + Guid.NewGuid().ToString("N")));
    private readonly string _repo = Path.Combine(Path.GetTempPath(), "repos", "digest-api-alpha");
    private readonly string _otherRepo = Path.Combine(Path.GetTempPath(), "repos", "digest-api-beta");
    private readonly FakePipeline _pipeline = new();
    private readonly FakeLauncher _launcher = new();
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private long _repositoryId;
    private long _otherRepositoryId;

    private static readonly AgentOptions AiEnabled = new() { Ai = new AiOptions { Enabled = true } };

    public Task InitializeAsync() => StartAsync(AiEnabled);

    private async Task StartAsync(AgentOptions options, bool seed = true)
    {
        _paths.EnsureDirectories();
        var store = await SqliteChangeStore.OpenAsync(_paths.DatabaseFile);
        var now = DateTimeOffset.UtcNow;
        if (seed)
        {
            foreach (var (repo, message) in new[] { (_repo, "Ajoute l'export"), (_otherRepo, "Corrige la page") })
            {
                await store.SaveObservationAsync(repo, null,
                [
                    new ChangeEvent(repo, now.AddHours(-2), EventType.NewCommit, "HEAD", "a1a1a1a1", "b2b2b2b2",
                        Commits: new CommitLog([new CommitInfo("b2b2b2b2", "Alice", now.AddHours(-2), message)], false),
                        Risk: new RiskAssessment(ChangeSetKind.Commit, 10, RiskLevel.Low, 1, 12, 3, [], [], [new ImpactedFile("src/export.cs", 12, 3, [])])),
                ], CancellationToken.None);
            }
        }

        var repositories = (await store.GetRepositoriesAsync(CancellationToken.None)).ToDictionary(r => r.Path, r => r.Id);
        _repositoryId = repositories[_repo];
        _otherRepositoryId = repositories[_otherRepo];

        _app = AgentApplication.Build([], _paths, options, store, includeWorker: false, configure: builder =>
        {
            builder.WebHost.UseTestServer();
            builder.Services.AddSingleton<IDigestPipeline>(_pipeline);
            builder.Services.AddSingleton<IFileLauncher>(_launcher);
        });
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

    private Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body = null, bool withHeader = true)
    {
        var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        if (withHeader)
        {
            request.Headers.Add(LocalWebApi.WriteHeader, "1");
        }

        return _client.SendAsync(request);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private object PreviewBody(bool includeCode = false, long[]? repositoryIds = null) => new
    {
        from = DateTimeOffset.UtcNow.AddDays(-7),
        to = DateTimeOffset.UtcNow.AddMinutes(1),
        repositoryIds = repositoryIds ?? new[] { _repositoryId },
        includeCode,
        language = "fr",
    };

    /// <summary>Traite les jobs en attente comme le ferait DigestWorker (les tests n'en lancent pas).</summary>
    private async Task ProcessQueueAsync()
    {
        var queue = _app.Services.GetRequiredService<DigestJobQueue>();
        var processor = _app.Services.GetRequiredService<DigestJobProcessor>();
        while (queue.Reader.TryRead(out var job))
        {
            await processor.ProcessAsync(job, CancellationToken.None);
        }
    }

    private async Task<long> GenerateDigestAsync(long[]? repositoryIds = null)
    {
        var preview = await Json(await Send(HttpMethod.Post, "/api/digests/preview", PreviewBody(repositoryIds: repositoryIds)));
        var accepted = await Send(HttpMethod.Post, "/api/digests/jobs", new { previewId = preview.GetProperty("id").GetString() });
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var jobId = (await Json(accepted)).GetProperty("id").GetString();
        await ProcessQueueAsync();
        var job = await Json(await _client.GetAsync($"/api/digests/jobs/{jobId}"));
        Assert.Equal("Succeeded", job.GetProperty("state").GetString());
        return job.GetProperty("digestId").GetInt64();
    }

    [Fact]
    public async Task Preview_ShowsTheExactText_SentToThePipeline()
    {
        var preview = await Json(await Send(HttpMethod.Post, "/api/digests/preview", PreviewBody()));
        var text = preview.GetProperty("repositories")[0].GetProperty("text").GetString();

        await Send(HttpMethod.Post, "/api/digests/jobs", new { previewId = preview.GetProperty("id").GetString() });
        await ProcessQueueAsync();

        Assert.Contains("Ajoute l'export", text);
        Assert.Equal(text, Assert.Single(_pipeline.Received!.Repositories).Text);
        Assert.Equal(DigestLanguage.Fr, _pipeline.Received.Language);
    }

    [Fact]
    public async Task Preview_CanOnlyBeUsedOnce()
    {
        var preview = await Json(await Send(HttpMethod.Post, "/api/digests/preview", PreviewBody()));
        var body = new { previewId = preview.GetProperty("id").GetString() };

        Assert.Equal(HttpStatusCode.Accepted, (await Send(HttpMethod.Post, "/api/digests/jobs", body)).StatusCode);
        // Consommé dès que le job est accepté : ni pendant le traitement, ni après.
        Assert.Equal(HttpStatusCode.Gone, (await Send(HttpMethod.Post, "/api/digests/jobs", body)).StatusCode);
        await ProcessQueueAsync();
        Assert.Equal(HttpStatusCode.Gone, (await Send(HttpMethod.Post, "/api/digests/jobs", body)).StatusCode);
    }

    [Fact]
    public async Task SecondReportOnTheSameRepository_IsRefused_WhileTheFirstIsPending()
    {
        var first = await Json(await Send(HttpMethod.Post, "/api/digests/preview", PreviewBody()));
        var second = await Json(await Send(HttpMethod.Post, "/api/digests/preview", PreviewBody()));

        await Send(HttpMethod.Post, "/api/digests/jobs", new { previewId = first.GetProperty("id").GetString() });
        var busy = await Send(HttpMethod.Post, "/api/digests/jobs", new { previewId = second.GetProperty("id").GetString() });

        Assert.Equal(HttpStatusCode.Conflict, busy.StatusCode);
    }

    [Fact]
    public async Task Writes_RequireTheDedicatedHeader()
    {
        var response = await Send(HttpMethod.Post, "/api/digests/preview", PreviewBody(), withHeader: false);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Draft_IsEditable_ThenExportedAsAnEmailDraft_AndRecipientsAreRemembered()
    {
        var id = await GenerateDigestAsync();
        var draft = (await Json(await _client.GetAsync($"/api/digests/{id}"))).GetProperty("draft");
        Assert.Equal("Résumé simulé", draft.GetProperty("sections")[0].GetProperty("summary").GetString());

        var edit = await Send(HttpMethod.Put, $"/api/digests/{id}", new
        {
            subject = "Activité corrigée",
            overview = "",
            sections = new[] { new { repositoryId = _repositoryId, summary = "Résumé relu", highlights = new[] { "Export ajouté" }, attention = Array.Empty<string>() } },
        });
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);

        var invalid = await Send(HttpMethod.Post, $"/api/digests/{id}/email", new { to = new[] { "pas une adresse" } });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var export = await Send(HttpMethod.Post, $"/api/digests/{id}/email", new { to = new[] { "equipe@exemple.fr" }, cc = new[] { "chef@exemple.fr" } });
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        var fileName = (await Json(export)).GetProperty("fileName").GetString()!;
        var eml = await File.ReadAllTextAsync(Path.Combine(_paths.OutboxDirectory, fileName));
        Assert.Contains("X-Unsent: 1", eml);
        Assert.Contains("To: equipe@exemple.fr", eml);
        Assert.Contains("Cc: chef@exemple.fr", eml);
        Assert.Equal(Path.Combine(_paths.OutboxDirectory, fileName), _launcher.Opened);

        var digest = await Json(await _client.GetAsync($"/api/digests/{id}"));
        Assert.Equal("Exported", digest.GetProperty("status").GetString());
        Assert.Equal(2, digest.GetProperty("recipientCount").GetInt32());
        var download = await _client.GetAsync($"/api/digests/{id}/eml/{fileName}");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/digests/{id}/eml/..%2Fconfig.json")).StatusCode);
        var suggestions = await Json(await _client.GetAsync($"/api/recipients?repositoryIds={_repositoryId}"));
        Assert.Equal(["equipe@exemple.fr", "chef@exemple.fr"], suggestions.EnumerateArray().Select(s => s.GetProperty("address").GetString()).Order().Reverse());
    }

    [Fact]
    public async Task FailedPipeline_FailsTheJob_WithoutSavingADigest()
    {
        _pipeline.Fail = true;
        var preview = await Json(await Send(HttpMethod.Post, "/api/digests/preview", PreviewBody()));
        var jobId = (await Json(await Send(HttpMethod.Post, "/api/digests/jobs", new { previewId = preview.GetProperty("id").GetString() }))).GetProperty("id").GetString();
        await ProcessQueueAsync();

        var job = await Json(await _client.GetAsync($"/api/digests/jobs/{jobId}"));
        Assert.Equal("Failed", job.GetProperty("state").GetString());
        Assert.Equal("serveur Ollama injoignable", job.GetProperty("error").GetString());
        Assert.Equal(0, (await Json(await _client.GetAsync("/api/digests"))).GetArrayLength());
    }

    [Fact]
    public async Task FailedRepository_CanBeRetried_WithoutTouchingTheOtherSections()
    {
        _pipeline.FailingRepositories.Add(_otherRepositoryId);
        var id = await GenerateDigestAsync([_repositoryId, _otherRepositoryId]);
        var before = (await Json(await _client.GetAsync($"/api/digests/{id}"))).GetProperty("draft").GetProperty("sections");
        Assert.False(before[1].GetProperty("generated").GetBoolean());

        // Le modèle répond cette fois : aperçu du réessai (ce seul dépôt, mêmes paramètres), puis génération.
        _pipeline.FailingRepositories.Clear();
        var preview = await Json(await Send(HttpMethod.Post, $"/api/digests/{id}/sections/{_otherRepositoryId}/retry"));
        Assert.Equal(_otherRepositoryId, Assert.Single(preview.GetProperty("repositories").EnumerateArray()).GetProperty("repositoryId").GetInt64());
        Assert.False(preview.GetProperty("overviewPlanned").GetBoolean());
        var accepted = await Send(HttpMethod.Post, "/api/digests/jobs", new { previewId = preview.GetProperty("id").GetString() });
        var jobId = (await Json(accepted)).GetProperty("id").GetString();
        await ProcessQueueAsync();

        var job = await Json(await _client.GetAsync($"/api/digests/jobs/{jobId}"));
        Assert.Equal("Succeeded", job.GetProperty("state").GetString());
        Assert.Equal(id, job.GetProperty("digestId").GetInt64());
        var sections = (await Json(await _client.GetAsync($"/api/digests/{id}"))).GetProperty("draft").GetProperty("sections");
        Assert.True(sections[1].GetProperty("generated").GetBoolean());
        Assert.Equal("Résumé simulé", sections[1].GetProperty("summary").GetString());
        Assert.Equal(before[0].GetProperty("summary").GetString(), sections[0].GetProperty("summary").GetString());
        Assert.Equal(1, (await Json(await _client.GetAsync("/api/digests"))).GetArrayLength());
    }

    [Fact]
    public async Task Retry_OfAnUnknownSection_IsNotFound()
    {
        var id = await GenerateDigestAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Post, $"/api/digests/{id}/sections/999/retry")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Post, $"/api/digests/999/sections/{_repositoryId}/retry")).StatusCode);
    }

    [Fact]
    public async Task PendingJob_SurvivesARestart_AndIsCompletedAfterwards()
    {
        var preview = await Json(await Send(HttpMethod.Post, "/api/digests/preview", PreviewBody()));
        var jobId = (await Json(await Send(HttpMethod.Post, "/api/digests/jobs", new { previewId = preview.GetProperty("id").GetString() }))).GetProperty("id").GetString();

        // L'agent s'arrête avant d'avoir traité le job, puis redémarre sur la même base.
        _client.Dispose();
        await _app.DisposeAsync();
        await StartAsync(AiEnabled, seed: false);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/digests/jobs/{jobId}")).StatusCode);

        Assert.Equal(1, await _app.Services.GetRequiredService<DigestJobQueue>().RestoreAsync(CancellationToken.None));
        await ProcessQueueAsync();

        var job = await Json(await _client.GetAsync($"/api/digests/jobs/{jobId}"));
        Assert.Equal("Succeeded", job.GetProperty("state").GetString());
        Assert.Equal(1, (await Json(await _client.GetAsync("/api/digests"))).GetArrayLength());
        Assert.Contains("Ajoute l'export", Assert.Single(_pipeline.Received!.Repositories).Text);
    }

    [Fact]
    public async Task Status_ExposesWhetherAiIsEnabled()
    {
        var status = await Json(await _client.GetAsync("/api/status"));

        Assert.True(status.GetProperty("ai").GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task WithAiDisabled_GenerationIsUnavailable_ButHistoryIsReadable()
    {
        await _app.DisposeAsync();
        SqliteChangeStore.ReleaseAllConnections();
        Directory.Delete(_paths.Root, recursive: true);
        await StartAsync(new AgentOptions());

        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Post, "/api/digests/preview", PreviewBody())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/api/digests")).StatusCode);
        Assert.False((await Json(await _client.GetAsync("/api/status"))).GetProperty("ai").GetProperty("enabled").GetBoolean());
    }

    private sealed class FakePipeline : IDigestPipeline
    {
        public bool Fail { get; set; }

        public HashSet<long> FailingRepositories { get; } = [];

        public DigestPipelineInput? Received { get; private set; }

        public Task<DigestPipelineResult> RunAsync(DigestPipelineInput input, IProgress<DigestStepUpdate> progress, CancellationToken cancellationToken)
        {
            Received = input;
            return Task.FromResult(new DigestPipelineResult(
                [.. input.Repositories.Select(r => Fail || FailingRepositories.Contains(r.RepositoryId)
                    ? new RepoSummaryOutcome(r.RepositoryId, null, "serveur Ollama injoignable", TimeSpan.Zero)
                    : new RepoSummaryOutcome(r.RepositoryId, new RepoSummary("Résumé simulé", ["Fait"], []), null, TimeSpan.FromSeconds(1)))],
                null,
                null,
                TimeSpan.Zero));
        }
    }

    private sealed class FakeLauncher : IFileLauncher
    {
        public string? Opened { get; private set; }

        public bool Open(string path)
        {
            Opened = path;
            return true;
        }
    }
}
