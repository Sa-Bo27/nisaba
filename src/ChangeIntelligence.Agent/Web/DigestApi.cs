using System.Text.RegularExpressions;
using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Agent.Hosting;
using ChangeIntelligence.Application.Digests;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Digests;

namespace ChangeIntelligence.Agent.Web;

public sealed record DigestPreviewRequest(DateTimeOffset From, DateTimeOffset To, long[]? RepositoryIds, bool IncludeCode, string? Language);

public sealed record DigestJobRequest(string? PreviewId);

public sealed record DigestEditRequest(string? Subject, string? Overview, SectionEdit[]? Sections);

public sealed record DigestEmailRequest(string[]? To, string[]? Cc);

/// <summary>État de l'IA tel que l'interface le connaît (sans appel réseau : /status est interrogé en continu).</summary>
public sealed record AiSummary(bool Enabled, string Model);

/// <summary>
/// Rapports d'activité (V0.5). Lectures dans le groupe authentifié ; toute action (aperçu, génération,
/// modification, export) dans le groupe d'écriture protégé (en-tête dédié, même origine). Sans IA activée,
/// l'historique reste lisible et modifiable, mais aucune génération n'est possible.
/// </summary>
public static partial class DigestApi
{
    public static void MapDigestApi(RouteGroupBuilder secured, RouteGroupBuilder writes)
    {
        secured.MapGet("/ai/status", async (AgentOptions options, IAiModelStatus status, CancellationToken cancellationToken) =>
        {
            if (!options.Ai.Enabled)
            {
                return Results.Ok(new { enabled = false, model = options.Ai.Model, endpoint = options.Ai.Endpoint, reachable = false, modelInstalled = false, error = (string?)null });
            }

            var result = await status.GetStatusAsync(cancellationToken);
            return Results.Ok(new { enabled = true, model = options.Ai.Model, endpoint = options.Ai.Endpoint, result.Reachable, result.ModelInstalled, result.Error });
        });

        secured.MapGet("/digests", async (int? limit, IDigestStore store, CancellationToken cancellationToken) =>
            await store.GetDigestsAsync(limit ?? 50, cancellationToken));

        secured.MapGet("/digests/{id:long}", async (long id, IDigestStore store, CancellationToken cancellationToken) =>
            await store.GetDigestAsync(id, cancellationToken) is { } digest ? Results.Ok(digest) : Results.NotFound());

        secured.MapGet("/digests/jobs/{jobId}", (string jobId, DigestJobQueue queue) =>
            queue.Get(jobId) is { } job ? Results.Ok(job) : Results.NotFound());

        // Secours si aucun client mail ne s'est ouvert : téléchargement du brouillon déjà créé (nom fourni par l'export).
        secured.MapGet("/digests/{id:long}/eml/{fileName}", (long id, string fileName, AgentPaths paths) =>
        {
            if (!DraftFileName().IsMatch(fileName) || !fileName.StartsWith($"digest-{id}-", StringComparison.Ordinal))
            {
                return Results.NotFound();
            }

            var path = Path.Combine(paths.OutboxDirectory, fileName);
            return File.Exists(path) ? Results.File(path, "message/rfc822", fileName) : Results.NotFound();
        });

        secured.MapGet("/recipients", async (string? repositoryIds, IDigestStore store, CancellationToken cancellationToken) =>
            await store.GetRecipientSuggestionsAsync(ParseIds(repositoryIds), 50, cancellationToken));

        writes.MapPost("/digests/preview", async (DigestPreviewRequest request, AgentOptions options, DigestPreviewService previews, CancellationToken cancellationToken) =>
        {
            if (!options.Ai.Enabled)
            {
                return Results.NotFound();
            }

            if (!TryParseLanguage(request.Language, out var language))
            {
                return Problem("language", "Langue attendue : fr ou en.");
            }

            var digestRequest = new DigestRequest(
                new DigestPeriod(request.From.ToUniversalTime(), request.To.ToUniversalTime()), request.RepositoryIds ?? [], request.IncludeCode, language);
            var errors = previews.Validate(digestRequest);
            return errors.Count > 0
                ? Problem("request", [.. errors])
                : Results.Ok(await previews.PrepareAsync(digestRequest, cancellationToken));
        });

        // Réessai du résumé d'un dépôt dans un rapport existant : renvoie l'aperçu à valider, puis POST /digests/jobs.
        writes.MapPost("/digests/{id:long}/sections/{repositoryId:long}/retry", async (
            long id, long repositoryId, AgentOptions options, DigestService digests, CancellationToken cancellationToken) =>
        {
            if (!options.Ai.Enabled)
            {
                return Results.NotFound();
            }

            return await digests.PrepareRetryAsync(id, repositoryId, cancellationToken) is { } preview ? Results.Ok(preview) : Results.NotFound();
        });

        writes.MapPost("/digests/jobs", async (DigestJobRequest request, AgentOptions options, DigestJobQueue queue, CancellationToken cancellationToken) =>
        {
            if (!options.Ai.Enabled)
            {
                return Results.NotFound();
            }

            var (job, error) = await queue.EnqueueAsync(request.PreviewId ?? string.Empty, cancellationToken);
            return error switch
            {
                null => Results.Accepted($"/api/digests/jobs/{job!.Id}", job.ToView()),
                DigestEnqueueError.PreviewExpired => Results.Problem("Aperçu expiré ou déjà utilisé : refaire l'aperçu.", statusCode: StatusCodes.Status410Gone),
                DigestEnqueueError.NoActivity => Results.Problem("Aucun commit sur cette période pour les dépôts choisis.", statusCode: StatusCodes.Status422UnprocessableEntity),
                DigestEnqueueError.Busy => Results.Problem("Un rapport sur l'un de ces dépôts est déjà en cours.", statusCode: StatusCodes.Status409Conflict),
                _ => Results.Problem("Trop de rapports en attente.", statusCode: StatusCodes.Status429TooManyRequests),
            };
        });

        writes.MapPost("/digests/jobs/{jobId}/cancel", async (string jobId, DigestJobQueue queue, CancellationToken cancellationToken) =>
            await queue.CancelAsync(jobId, cancellationToken) ? Results.NoContent() : Results.NotFound());

        writes.MapPut("/digests/{id:long}", async (long id, DigestEditRequest request, DigestService digests, CancellationToken cancellationToken) =>
        {
            var (digest, errors) = await digests.SaveEditsAsync(id, request.Subject ?? string.Empty, request.Overview ?? string.Empty, request.Sections ?? [], cancellationToken);
            return digest is null ? Results.NotFound() : errors.Count > 0 ? Problem("draft", [.. errors]) : Results.Ok(digest);
        });

        writes.MapPost("/digests/{id:long}/email", async (long id, DigestEmailRequest request, DigestService digests, CancellationToken cancellationToken) =>
        {
            var result = await digests.ExportAsync(id, request.To, request.Cc, cancellationToken);
            return !result.Found ? Results.NotFound()
                : result.Errors.Count > 0 ? Problem("recipients", [.. result.Errors])
                : Results.Ok(new { result.FileName, result.Opened });
        });

        writes.MapDelete("/digests/{id:long}", async (long id, IDigestStore store, CancellationToken cancellationToken) =>
            await store.DeleteDigestAsync(id, cancellationToken) ? Results.NoContent() : Results.NotFound());

        writes.MapDelete("/recipients/{id:long}", async (long id, IDigestStore store, CancellationToken cancellationToken) =>
            await store.ForgetRecipientAsync(id, cancellationToken) ? Results.NoContent() : Results.NotFound());
    }

    private static bool TryParseLanguage(string? value, out DigestLanguage language)
    {
        language = DigestLanguage.Fr;
        return string.IsNullOrEmpty(value) || (Enum.TryParse(value, ignoreCase: true, out language) && Enum.IsDefined(language));
    }

    private static List<long> ParseIds(string? value) =>
        [.. (value ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(v => long.TryParse(v, out var id) ? id : (long?)null)
            .Where(id => id is not null)
            .Select(id => id!.Value)
            .Take(100)];

    private static IResult Problem(string field, params string[] errors) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = errors });

    [GeneratedRegex(@"^digest-\d+-\d{8}-\d{6}\.eml$")]
    private static partial Regex DraftFileName();
}
