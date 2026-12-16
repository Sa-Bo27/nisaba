using ChangeIntelligence.Application.Ports;
using OllamaSharp;

namespace ChangeIntelligence.Infrastructure.Ai;

/// <summary>Interroge le serveur Ollama local : joignable, et modèle configuré installé (<c>GET /api/tags</c>).</summary>
public sealed class OllamaModelStatus(HttpClient httpClient, string model) : IAiModelStatus
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    public async Task<AiModelStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            var client = new OllamaApiClient(httpClient, model);
            var models = await client.ListLocalModelsAsync(timeout.Token).ConfigureAwait(false);
            return new AiModelStatus(true, models.Any(m => IsSameModel(m.Name, model)), null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new AiModelStatus(false, false, "serveur Ollama sans réponse");
        }
        catch (HttpRequestException)
        {
            return new AiModelStatus(false, false, "serveur Ollama injoignable (est-il lancé ?)");
        }
    }

    /// <summary>« llama3.2 » désigne « llama3.2:latest ».</summary>
    public static bool IsSameModel(string? installed, string configured)
    {
        if (string.IsNullOrEmpty(installed))
        {
            return false;
        }

        static string Normalize(string name) => name.Contains(':') ? name : name + ":latest";
        return string.Equals(Normalize(installed), Normalize(configured), StringComparison.OrdinalIgnoreCase);
    }
}
