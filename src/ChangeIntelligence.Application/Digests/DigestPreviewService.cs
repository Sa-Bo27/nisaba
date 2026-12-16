using System.Collections.Concurrent;
using System.Text;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.AI;
using ChangeIntelligence.Domain.Digests;
using ChangeIntelligence.Domain.Risk;

namespace ChangeIntelligence.Application.Digests;

/// <summary>Demande de rapport : période, dépôts, langue, et choix explicite d'inclure le code.</summary>
public sealed record DigestRequest(DigestPeriod Period, IReadOnlyList<long> RepositoryIds, bool IncludeCode, DigestLanguage Language);

/// <summary>Ce qui sera envoyé au modèle pour un dépôt : le texte exact, et les fichiers dont le code est écarté.</summary>
/// <param name="CodeUnavailable">Code demandé mais illisible (dépôt déplacé, refusé par les contrôles de sécurité…).</param>
public sealed record PreviewRepository(
    long RepositoryId,
    string RepositoryName,
    string Text,
    DigestStatistics Statistics,
    IReadOnlyList<AiExclusion> Excluded,
    int CodeBytes,
    bool CodeUnavailable);

/// <summary>Réessai du résumé d'un dépôt dans un rapport existant (le reste du rapport ne change pas).</summary>
public sealed record DigestRetryTarget(long DigestId, long RepositoryId);

/// <summary>Aperçu figé d'un rapport : la génération enverra exactement ces textes, sans relire l'historique ni Git.</summary>
/// <param name="EmptyRepositories">Dépôts sans aucun commit sur la période (absents du rapport).</param>
/// <param name="OverviewPlanned">Vrai si une synthèse globale sera rédigée (plusieurs dépôts), à partir des seuls résumés.</param>
public sealed record DigestPreview(
    string Id,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    DigestRequest Request,
    string Model,
    IReadOnlyList<PreviewRepository> Repositories,
    IReadOnlyList<string> EmptyRepositories,
    int TotalBytes,
    string PromptHash,
    DigestRetryTarget? Retry = null)
{
    public bool OverviewPlanned => Retry is null && Repositories.Count > 1;
}

/// <summary>
/// Prépare l'aperçu d'un rapport (étape de consentement) et le garde en mémoire, peu de temps et pour un seul usage.
/// Les métadonnées viennent de l'historique local ; le code n'est lu que si l'utilisateur l'a demandé,
/// seulement pour les fichiers autorisés, et dans la limite du budget.
/// </summary>
public sealed class DigestPreviewService(IActivityHistory history, IDiffContentReader diffs, DigestSettings settings, TimeProvider timeProvider)
{
    private readonly ConcurrentDictionary<string, DigestPreview> _previews = new(StringComparer.Ordinal);

    public IReadOnlyList<string> Validate(DigestRequest request)
    {
        var errors = new List<string>();
        if (DigestPeriod.Validate(request.Period.FromUtc, request.Period.ToUtc) is { } periodError)
        {
            errors.Add(periodError);
        }

        if (request.RepositoryIds.Count == 0)
        {
            errors.Add("Choisir au moins un dépôt.");
        }
        else if (request.RepositoryIds.Distinct().Count() > settings.MaxRepositories)
        {
            errors.Add($"Au plus {settings.MaxRepositories} dépôts par rapport.");
        }

        return errors;
    }

    public async Task<DigestPreview> PrepareAsync(DigestRequest request, CancellationToken cancellationToken, DigestRetryTarget? retry = null)
    {
        var ids = request.RepositoryIds.Distinct().ToList();
        var activity = await history.GetActivityAsync(ids, request.Period, cancellationToken).ConfigureAwait(false);
        var built = activity
            .Select(a => (Source: a, Activity: RepositoryActivity.From(a.RepositoryId, a.RepositoryName, a.Events)))
            .ToList();
        var active = built.Where(b => !b.Activity.IsEmpty).ToList();
        var perRepositoryBudget = active.Count == 0 ? 0 : settings.MaxCodeBytes / active.Count;

        var repositories = new List<PreviewRepository>();
        foreach (var (source, repository) in active)
        {
            IReadOnlyList<AiFileDiff>? code = null;
            IReadOnlyList<AiExclusion> excluded = [];
            var codeBytes = 0;
            var unavailable = false;
            if (request.IncludeCode && perRepositoryBudget > 0)
            {
                (code, excluded, codeBytes, unavailable) = await ReadCodeAsync(source.RepositoryPath, repository, perRepositoryBudget, cancellationToken).ConfigureAwait(false);
            }

            var text = DigestPromptBuilder.BuildRepositoryView(repository, request.Period, request.Language, settings.PromptLimits, code);
            repositories.Add(new PreviewRepository(repository.RepositoryId, repository.RepositoryName, text, repository.Statistics, excluded, codeBytes, unavailable));
        }

        var now = timeProvider.GetUtcNow();
        Purge(now);
        var preview = new DigestPreview(
            Guid.NewGuid().ToString("N"),
            now,
            now + settings.PreviewLifetime,
            request with { RepositoryIds = ids },
            settings.Model,
            repositories,
            [.. built.Where(b => b.Activity.IsEmpty).Select(b => b.Activity.RepositoryName)],
            repositories.Sum(r => Encoding.UTF8.GetByteCount(r.Text)),
            DigestPromptBuilder.Hash(repositories.Select(r => r.Text)),
            retry);
        _previews[preview.Id] = preview;
        return preview;
    }

    /// <summary>Aperçu encore valide, sans le consommer.</summary>
    public DigestPreview? Peek(string previewId) =>
        _previews.TryGetValue(previewId, out var preview) && preview.ExpiresAtUtc > timeProvider.GetUtcNow() ? preview : null;

    /// <summary>Retire l'aperçu (usage unique) ; null s'il est inconnu ou expiré.</summary>
    public DigestPreview? TryConsume(string previewId) =>
        _previews.TryRemove(previewId, out var preview) && preview.ExpiresAtUtc > timeProvider.GetUtcNow() ? preview : null;

    private async Task<(IReadOnlyList<AiFileDiff>, IReadOnlyList<AiExclusion>, int, bool)> ReadCodeAsync(
        string repositoryPath, RepositoryActivity repository, int budget, CancellationToken cancellationToken)
    {
        var selection = AiCodeFilter.Select(repository.Files.Select(f => f.ToDelta()), settings.SensitivePatterns);
        if (selection.Paths.Count == 0)
        {
            return ([], selection.Excluded, 0, false);
        }

        var allowed = selection.Paths.ToHashSet(StringComparer.Ordinal);
        var collected = new List<AiFileDiff>();
        var rawBytes = 0;
        var unavailable = false;
        foreach (var range in repository.Ranges)
        {
            // Inutile de lire davantage de diffs que le budget ne peut en contenir.
            if (rawBytes >= budget)
            {
                break;
            }

            var result = await diffs.ReadCommitRangeAsync(repositoryPath, range.FromSha, range.ToSha, selection.Paths, cancellationToken).ConfigureAwait(false);
            if (result is null)
            {
                unavailable = true;
                break;
            }

            // Défense en profondeur : seuls les fichiers autorisés, même si Git renvoyait autre chose.
            foreach (var diff in result.Where(d => allowed.Contains(d.Path)))
            {
                collected.Add(diff);
                rawBytes += Encoding.UTF8.GetByteCount(diff.Patch);
            }
        }

        var budgeted = AiCodeFilter.ApplyBudget(collected, settings.MaxFileBytes, budget);
        var excluded = selection.Excluded
            .Concat(budgeted.Excluded)
            .GroupBy(e => e.Path, StringComparer.Ordinal)
            .Select(g => g.First())
            .Where(e => e.Reason != AiExclusionReason.BudgetExceeded || !budgeted.Diffs.Any(d => d.Path == e.Path))
            .ToList();
        return (budgeted.Diffs, excluded, budgeted.Bytes, unavailable);
    }

    private void Purge(DateTimeOffset now)
    {
        foreach (var (id, preview) in _previews)
        {
            if (preview.ExpiresAtUtc <= now)
            {
                _previews.TryRemove(id, out _);
            }
        }
    }
}
