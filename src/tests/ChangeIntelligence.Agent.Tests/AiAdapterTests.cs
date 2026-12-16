using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Digests;
using ChangeIntelligence.Infrastructure.Ai;
using ChangeIntelligence.Infrastructure.Ai.Http;
using ChangeIntelligence.Infrastructure.Ai.Workflows;
using ChangeIntelligence.Infrastructure.Mail;

namespace ChangeIntelligence.Agent.Tests;

public sealed class AiOptionsTests
{
    [Theory]
    [InlineData("http://127.0.0.1:11434")]
    [InlineData("http://localhost:11434")]
    [InlineData("http://[::1]:11434")]
    public void LocalEndpoints_AreAccepted(string endpoint) =>
        Assert.Empty(new AiOptions { Endpoint = endpoint }.Validate());

    [Theory]
    [InlineData("http://192.168.1.10:11434")]
    [InlineData("http://example.com:11434")]
    [InlineData("https://127.0.0.1:11434")]
    [InlineData("http://user:pass@127.0.0.1:11434")]
    [InlineData("http://127.0.0.1:11434/proxy")]
    [InlineData("ftp://127.0.0.1")]
    [InlineData("pas une adresse")]
    public void RemoteOrUnusualEndpoints_AreRefused(string endpoint) =>
        Assert.Contains(new AiOptions { Endpoint = endpoint }.Validate(), e => e.StartsWith("ai.endpoint", StringComparison.Ordinal));

    [Fact]
    public void AiIsDisabledByDefault_AndDefaultsAreValid()
    {
        var options = new AgentOptions();

        Assert.False(options.Ai.Enabled);
        Assert.Empty(options.Validate());
        Assert.Contains(new AiOptions { Model = "--evil" }.Validate(), e => e.StartsWith("ai.model", StringComparison.Ordinal));
        Assert.Contains(new DigestOptions { SubjectPrefix = "a\nb" }.Validate(), e => e.StartsWith("digest.subjectPrefix", StringComparison.Ordinal));
    }

    [Fact]
    public void ConfigFile_WithAnUnknownAiKey_IsRejected()
    {
        var path = Path.Combine(Path.GetTempPath(), "ci-tests", "ai-config-" + Guid.NewGuid().ToString("N") + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{ "ai": { "enabled": true, "apiKey": "x" } }""");
        try
        {
            Assert.Throws<AgentConfigurationException>(() => AgentOptionsLoader.LoadOrCreate(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public sealed class AgentFrameworkPipelineTests
{
    private static readonly DigestPeriod Week = new(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 11, 8, 0, 0, 0, TimeSpan.Zero));

    private static (AgentFrameworkDigestPipeline Pipeline, FakeOllama Ollama) Create(Func<string, string>? answer = null)
    {
        var ollama = new FakeOllama(answer);
        var http = LoopbackHttpClient.Create("http://127.0.0.1:11434", TimeSpan.FromSeconds(30), ollama);
        return (new AgentFrameworkDigestPipeline(new DigestModelClient(http, new DigestModelOptions("llama3.2:3b"))), ollama);
    }

    private static DigestPipelineInput Input(params string[] names) =>
        new(DigestLanguage.Fr, Week, [.. names.Select((n, i) => new RepositoryPrompt(i + 1, n, $"<<<DATA\nDépôt: {n}\nHISTORIQUE-BRUT-{n}\nDATA>>>"))]);

    [Fact]
    public async Task EachRepositoryIsSummarizedOnce_ThenTheOverviewUsesOnlyTheSummaries()
    {
        var (pipeline, ollama) = Create();
        var updates = new ConcurrentQueue<DigestStepUpdate>();

        var result = await pipeline.RunAsync(Input("alpha", "beta"), new SyncProgress(updates), CancellationToken.None);

        Assert.Equal([1L, 2L], result.Repositories.Select(r => r.RepositoryId));
        Assert.All(result.Repositories, r => Assert.Equal("Résumé du dépôt", r.Summary!.Summary));
        Assert.Equal("Objet du rapport", result.Overview!.Subject);
        Assert.Equal(3, ollama.Requests.Count);
        var overview = ollama.Requests.Single(r => r.Contains("\"overview\"", StringComparison.Ordinal));
        Assert.Contains("Résumé du dépôt", overview);
        Assert.DoesNotContain("HISTORIQUE-BRUT", overview);
        Assert.Equal(2, ollama.Requests.Count(r => r.Contains("HISTORIQUE-BRUT", StringComparison.Ordinal)));
        Assert.Contains(updates, u => u.RepositoryId is null && u.State == DigestStepState.Succeeded);
    }

    [Fact]
    public async Task Requests_ImposeAJsonSchema_LocalOptions_AndNeverDeclareTools()
    {
        var (pipeline, ollama) = Create();

        await pipeline.RunAsync(Input("alpha"), new SyncProgress(new ConcurrentQueue<DigestStepUpdate>()), CancellationToken.None);

        var request = JsonDocument.Parse(Assert.Single(ollama.Requests)).RootElement;
        Assert.Equal("llama3.2:3b", request.GetProperty("model").GetString());
        Assert.Equal(JsonValueKind.Object, request.GetProperty("format").ValueKind);
        Assert.Equal(8192, request.GetProperty("options").GetProperty("num_ctx").GetInt32());
        Assert.False(request.GetProperty("think").GetBoolean());
        Assert.False(request.TryGetProperty("tools", out var tools) && tools.ValueKind == JsonValueKind.Array && tools.GetArrayLength() > 0);
        Assert.Equal("system", request.GetProperty("messages")[0].GetProperty("role").GetString());
        Assert.All(ollama.Hosts, h => Assert.Equal("127.0.0.1", h));
    }

    [Fact]
    public async Task InvalidOutputForOneRepository_GivesAPartialResult()
    {
        var (pipeline, _) = Create(prompt => prompt.Contains("beta", StringComparison.Ordinal) ? "ceci n'est pas du JSON" : FakeOllama.DefaultAnswer(prompt));

        var result = await pipeline.RunAsync(Input("alpha", "beta"), new SyncProgress(new ConcurrentQueue<DigestStepUpdate>()), CancellationToken.None);

        Assert.NotNull(result.Repositories[0].Summary);
        Assert.Null(result.Repositories[1].Summary);
        Assert.Contains("illisible", result.Repositories[1].Error);
        Assert.Null(result.Overview); // Une seule synthèse valide : pas de synthèse globale.
    }

    [Fact]
    public async Task UnreachableServer_IsReportedPerRepository()
    {
        var http = LoopbackHttpClient.Create("http://127.0.0.1:11434", TimeSpan.FromSeconds(5), new FailingHandler());
        var pipeline = new AgentFrameworkDigestPipeline(new DigestModelClient(http, new DigestModelOptions("llama3.2:3b")));

        var result = await pipeline.RunAsync(Input("alpha"), new SyncProgress(new ConcurrentQueue<DigestStepUpdate>()), CancellationToken.None);

        Assert.Contains("injoignable", Assert.Single(result.Repositories).Error);
    }

    [Fact]
    public async Task Cancellation_StopsTheWorkflow()
    {
        var (pipeline, _) = Create();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            pipeline.RunAsync(Input("alpha"), new SyncProgress(new ConcurrentQueue<DigestStepUpdate>()), cancelled.Token));
    }

    [Fact]
    public async Task ModelStatus_DetectsTheInstalledModel()
    {
        var http = LoopbackHttpClient.Create("http://127.0.0.1:11434", TimeSpan.FromSeconds(5), new FakeOllama(null));

        Assert.True((await new OllamaModelStatus(http, "llama3.2:3b").GetStatusAsync(CancellationToken.None)).ModelInstalled);
        Assert.False((await new OllamaModelStatus(http, "mistral").GetStatusAsync(CancellationToken.None)).ModelInstalled);
        Assert.True(OllamaModelStatus.IsSameModel("llama3.2:latest", "llama3.2"));
    }

    private sealed class SyncProgress(ConcurrentQueue<DigestStepUpdate> updates) : IProgress<DigestStepUpdate>
    {
        public void Report(DigestStepUpdate value) => updates.Enqueue(value);
    }

    /// <summary>Serveur Ollama simulé : /api/tags et /api/chat (réponse non diffusée).</summary>
    private sealed class FakeOllama(Func<string, string>? answer) : HttpMessageHandler
    {
        public ConcurrentQueue<string> Requests { get; } = new();

        public ConcurrentQueue<string> Hosts { get; } = new();

        public static string DefaultAnswer(string request) => request.Contains("\"overview\"", StringComparison.Ordinal)
            ? """{"subject":"Objet du rapport","overview":"Synthèse des dépôts."}"""
            : """{"summary":"Résumé du dépôt","highlights":["Fait marquant"],"attention":[]}""";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Hosts.Enqueue(request.RequestUri!.Host);
            if (request.RequestUri.AbsolutePath == "/api/tags")
            {
                return Ok("""{"models":[{"name":"llama3.2:3b","model":"llama3.2:3b","size":1}]}""");
            }

            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            Requests.Enqueue(body);
            var content = (answer ?? DefaultAnswer)(body);
            return Ok(JsonSerializer.Serialize(new
            {
                model = "llama3.2:3b",
                created_at = "2026-11-08T00:00:00Z",
                message = new { role = "assistant", content },
                done = true,
                done_reason = "stop",
            }));
        }

        private static HttpResponseMessage Ok(string json) =>
            new(HttpStatusCode.OK) { Content = new StringContent(json + "\n", Encoding.UTF8, "application/json") };
    }

    private sealed class FailingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("Connection refused");
    }
}

public sealed class EmlDraftWriterTests
{
    private static readonly EmailRecipients Recipients = EmailRecipients.Parse(["equipe@exemple.fr"], ["chef@exemple.fr"], out _)!;

    [Fact]
    public void Draft_IsMarkedUnsent_WithEncodedSubject_AndNoSenderNorMessageId()
    {
        var text = EmlDraftWriter.ToText(EmlDraftWriter.Build(
            new EmailContent("[CI] Activité « été » — semaine 45", "Texte é\nligne 2", "<p>Texte é</p>"), Recipients, DateTimeOffset.UnixEpoch));
        var headers = text[..text.IndexOf("\r\n\r\n", StringComparison.Ordinal)];

        // Relu par un parseur MIME complet : ce qu'Outlook lira.
        var parsed = MimeKit.MimeMessage.Load(new MemoryStream(Encoding.UTF8.GetBytes(text)));
        Assert.Equal("1", parsed.Headers["X-Unsent"]);
        Assert.Equal(["equipe@exemple.fr"], parsed.To.Mailboxes.Select(m => m.Address));
        Assert.Equal(["chef@exemple.fr"], parsed.Cc.Mailboxes.Select(m => m.Address));
        Assert.Empty(parsed.From);
        Assert.Null(parsed.MessageId);
        Assert.Equal("[CI] Activité « été » — semaine 45", parsed.Subject);
        Assert.Equal("Texte é\nligne 2", parsed.TextBody?.ReplaceLineEndings("\n").TrimEnd());
        Assert.Contains("<p>Texte é</p>", parsed.HtmlBody);
        // Fichier en 7 bits, fins de ligne CRLF : aucun octet non ASCII brut, aucun en-tête en clair accentué.
        Assert.All(text, c => Assert.True(c < 128));
        Assert.DoesNotContain("\n", text.Replace("\r\n", "", StringComparison.Ordinal));
        Assert.DoesNotContain("From:", headers);
    }

    [Fact]
    public void HeaderInjection_IsImpossible()
    {
        Assert.Throws<ArgumentException>(() => EmlDraftWriter.Build(new EmailContent("Objet\r\nBcc: pirate@exemple.fr", "x", "x"), Recipients, DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public async Task Export_WritesIntoTheOutbox_AndOldDraftsArePurged()
    {
        var outbox = Path.Combine(Path.GetTempPath(), "ci-tests", "outbox-" + Guid.NewGuid().ToString("N"));
        var writer = new EmlDraftWriter(outbox, TimeProvider.System);
        try
        {
            var path = await writer.ExportAsync(new EmailContent("Objet", "x", "x"), Recipients, "digest-1-20261108-101500", CancellationToken.None);

            Assert.Equal(Path.Combine(outbox, "digest-1-20261108-101500.eml"), path);
            Assert.Equal("Objet", MimeKit.MimeMessage.Load(path).Subject);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-2));
            Assert.Equal(1, writer.Purge(TimeSpan.FromDays(1)));
            Assert.False(File.Exists(path));
        }
        finally
        {
            Directory.Delete(outbox, recursive: true);
        }
    }
}

public sealed class LayeringTests
{
    /// <summary>Agent Framework et OllamaSharp restent dans l'adaptateur : le domaine et les cas d'usage n'en dépendent pas.</summary>
    [Theory]
    [InlineData(typeof(ChangeIntelligence.Domain.Digests.DigestDraft))]
    [InlineData(typeof(ChangeIntelligence.Application.Digests.DigestService))]
    public void CoreLayers_DoNotReferenceAiLibraries(Type marker)
    {
        var references = marker.Assembly.GetReferencedAssemblies().Select(a => a.Name ?? "").ToList();

        Assert.DoesNotContain(references, r => r.StartsWith("Microsoft.Agents", StringComparison.Ordinal) || r.StartsWith("OllamaSharp", StringComparison.Ordinal) || r.StartsWith("Microsoft.Extensions.AI", StringComparison.Ordinal));
    }
}
