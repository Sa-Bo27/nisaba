using System.Diagnostics;
using System.Net;
using System.Text.Json;
using ChangeIntelligence.Application.Digests;
using ChangeIntelligence.Domain.Digests;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OllamaSharp;
using OllamaSharp.Models;

namespace ChangeIntelligence.Infrastructure.Ai.Workflows;

/// <summary>Sortie JSON attendue de l'agent RepoSummarizer (schéma imposé au modèle).</summary>
public sealed record RepoSummaryDto(string Summary, string[] Highlights, string[] Attention);

/// <summary>Sortie JSON attendue de l'agent OverviewWriter.</summary>
public sealed record OverviewDto(string Subject, string Overview);

/// <summary>Paramètres d'appel du modèle local.</summary>
public sealed record DigestModelOptions(string Model, int ContextTokens = 8_192, int MaxOutputTokens = 1_024, float Temperature = 0.2f, int MaxParallelRequests = 1);

/// <summary>
/// Crée les agents (Agent Framework) et les appelle. Chaque appel utilise un agent et une session neufs :
/// aucune conversation n'est partagée entre dépôts ni conservée. Aucun outil n'est déclaré : le modèle ne peut
/// que répondre, au format JSON imposé, puis la réponse est validée par le domaine.
/// </summary>
public sealed class DigestModelClient(HttpClient httpClient, DigestModelOptions options)
{
    private static readonly JsonSerializerOptions ParseOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly SemaphoreSlim _parallel = new(Math.Max(1, options.MaxParallelRequests));

    public string Model => options.Model;

    public async Task<(RepoSummary? Summary, string? Error, TimeSpan Duration)> SummarizeRepositoryAsync(
        string repositoryText, DigestLanguage language, CancellationToken cancellationToken)
    {
        var (text, error, duration) = await RunAsync(
            "repo-summarizer", "RepoSummarizer", DigestInstructions.RepoSummarizer(language),
            ChatResponseFormat.ForJsonSchema<RepoSummaryDto>(), repositoryText, cancellationToken).ConfigureAwait(false);
        if (text is null)
        {
            return (null, error, duration);
        }

        var dto = Parse<RepoSummaryDto>(text);
        if (dto is null)
        {
            return (null, "réponse du modèle illisible (JSON attendu)", duration);
        }

        var summary = RepoSummary.Normalize(dto.Summary, dto.Highlights, dto.Attention, out var validation);
        return (summary, validation is null ? null : $"réponse du modèle refusée ({validation})", duration);
    }

    public async Task<(DigestOverview? Overview, string? Error, TimeSpan Duration)> WriteOverviewAsync(
        string summariesText, DigestLanguage language, CancellationToken cancellationToken)
    {
        var (text, error, duration) = await RunAsync(
            "overview-writer", "OverviewWriter", DigestInstructions.OverviewWriter(language),
            ChatResponseFormat.ForJsonSchema<OverviewDto>(), summariesText, cancellationToken).ConfigureAwait(false);
        if (text is null)
        {
            return (null, error, duration);
        }

        var dto = Parse<OverviewDto>(text);
        if (dto is null)
        {
            return (null, "réponse du modèle illisible (JSON attendu)", duration);
        }

        var overview = DigestOverview.Normalize(dto.Subject, dto.Overview, out var validation);
        return (overview, validation is null ? null : $"réponse du modèle refusée ({validation})", duration);
    }

    private async Task<(string? Text, string? Error, TimeSpan Duration)> RunAsync(
        string id, string name, string instructions, ChatResponseFormat format, string data, CancellationToken cancellationToken)
    {
        await _parallel.WaitAsync(cancellationToken).ConfigureAwait(false);
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var chatOptions = new ChatOptions
            {
                Instructions = instructions,
                Temperature = options.Temperature,
                ResponseFormat = format,
                // Aucun outil : pas d'appel de fonction possible, quoi que contiennent les données.
                Tools = null,
                // Pas de « réflexion » (qwen3, deepseek-r1…) : un résumé n'en a pas besoin, et sur un poste sans GPU
                // elle multiplie la durée ; ses jetons comptent aussi dans num_predict et tronqueraient le JSON.
                // OllamaSharp l'envoie comme « think: false », ignoré par les modèles qui ne réfléchissent pas.
                Reasoning = new ReasoningOptions { Effort = ReasoningEffort.None },
            };
            chatOptions.AddOllamaOption(OllamaOption.NumCtx, options.ContextTokens);
            chatOptions.AddOllamaOption(OllamaOption.NumPredict, options.MaxOutputTokens);

            var agent = new ChatClientAgent(new OllamaApiClient(httpClient, options.Model), new ChatClientAgentOptions
            {
                Id = id,
                Name = name,
                ChatOptions = chatOptions,
            });
            var session = await agent.CreateSessionAsync(cancellationToken).ConfigureAwait(false);
            var response = await agent.RunAsync(data, session, cancellationToken: cancellationToken).ConfigureAwait(false);
            return (response.Text, null, stopwatch.Elapsed);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return (null, "délai dépassé : le modèle n'a pas répondu à temps", stopwatch.Elapsed);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return (null, $"modèle « {options.Model} » absent du serveur Ollama (ollama pull {options.Model})", stopwatch.Elapsed);
        }
        catch (HttpRequestException)
        {
            return (null, "serveur Ollama injoignable (est-il lancé ?)", stopwatch.Elapsed);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException or OllamaSharp.Models.Exceptions.OllamaException)
        {
            return (null, "erreur du serveur de modèles", stopwatch.Elapsed);
        }
        finally
        {
            _parallel.Release();
        }
    }

    /// <summary>JSON de la réponse, toléré entre balises de code (certains modèles les ajoutent malgré le format imposé).</summary>
    private static T? Parse<T>(string text)
        where T : class
    {
        var json = text.Trim();
        if (json.StartsWith("```", StringComparison.Ordinal))
        {
            var start = json.IndexOf('{');
            var end = json.LastIndexOf('}');
            json = start >= 0 && end > start ? json[start..(end + 1)] : json;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, ParseOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
