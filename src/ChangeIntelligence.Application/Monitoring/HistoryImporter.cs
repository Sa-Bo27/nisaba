using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Common;
using ChangeIntelligence.Domain.Risk;
using Microsoft.Extensions.Logging;

namespace ChangeIntelligence.Application.Monitoring;

/// <summary>Import de l'historique Git (D35).</summary>
/// <param name="Days">Profondeur de l'import en jours ; 0 le désactive.</param>
/// <param name="MaxCommits">Nombre maximal de commits importés par dépôt (les plus récents).</param>
public sealed record HistoryImportSettings(int Days, int MaxCommits)
{
    public static readonly HistoryImportSettings Default = new(90, 500);

    public bool Enabled => Days > 0;
}

/// <summary>
/// Importe l'historique récent des dépôts observés, un dépôt par appel (D35) : l'agent reste discret au démarrage,
/// même avec beaucoup de dépôts. Les commits importés sont datés de leur date d'auteur, mesurés comme les commits
/// vus arriver (risque), mais ne déclenchent aucune alerte : ce sont des faits passés.
/// </summary>
public sealed class HistoryImporter(
    ICommitLogReader commitLogReader,
    IHistoryImportStore importStore,
    IChangeStore store,
    HistoryImportSettings settings,
    MonitoringSettings monitoring,
    TimeProvider timeProvider,
    ILogger<HistoryImporter> logger,
    IChangeSetReader? changeSetReader = null)
{
    private readonly RiskAnalyzer? _risk = monitoring.Risk is { } profile && changeSetReader is not null ? new RiskAnalyzer(profile) : null;

    // Dépôts dont l'historique est illisible (ex. aucun commit) : pas de nouvel essai avant le prochain démarrage.
    private readonly HashSet<string> _unreadable = new(PathUtilities.Comparer);

    /// <summary>
    /// Importe l'historique du prochain dépôt en attente parmi ceux que la surveillance a déjà observés
    /// (un dépôt refusé ou en échec n'est jamais lu).
    /// </summary>
    /// <returns>Le nombre de commits importés ; 0 s'il n'y avait rien à faire.</returns>
    public async Task<int> ImportNextAsync(IReadOnlyCollection<string> observedRepositoryPaths, CancellationToken cancellationToken)
    {
        if (!settings.Enabled || observedRepositoryPaths.Count == 0)
        {
            return 0;
        }

        var observed = new HashSet<string>(observedRepositoryPaths, PathUtilities.Comparer);
        var pending = await importStore.GetRepositoriesAwaitingHistoryImportAsync(cancellationToken).ConfigureAwait(false);
        var path = pending.FirstOrDefault(p => observed.Contains(p) && !_unreadable.Contains(p));
        if (path is null)
        {
            return 0;
        }

        var sinceUtc = timeProvider.GetUtcNow().AddDays(-settings.Days);
        var history = await commitLogReader.ReadHistoryAsync(path, sinceUtc, settings.MaxCommits, cancellationToken).ConfigureAwait(false);
        if (history is null)
        {
            _unreadable.Add(path);
            logger.LogInformation("Historique Git illisible pour {Repository} (aucun commit ?) : import reporté au prochain démarrage", path);
            return 0;
        }

        // Après la lecture : un commit vu arriver entre-temps est déjà connu et n'est pas importé deux fois.
        var known = await importStore.GetKnownCommitShasAsync(path, sinceUtc, cancellationToken).ConfigureAwait(false);
        var events = HistoryImport.ToEvents(path, history, known);
        if (events.Count > 0)
        {
            events = await AssessRiskAsync(path, events, cancellationToken).ConfigureAwait(false);
            await store.SaveObservationAsync(path, null, events, cancellationToken).ConfigureAwait(false);
        }

        await importStore.MarkHistoryImportedAsync(path, timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Historique Git importé pour {Repository} : {Count} commit(s) des {Days} derniers jours{Limit}",
            path, events.Count, settings.Days, history.Count >= settings.MaxCommits ? $" (limite de {settings.MaxCommits} atteinte)" : "");
        return events.Count;
    }

    /// <summary>Risque de chaque commit (une commande Git par commit), sans le bonus « branche protégée » : inconnu après coup.</summary>
    private async Task<IReadOnlyList<ChangeEvent>> AssessRiskAsync(string path, IReadOnlyList<ChangeEvent> events, CancellationToken cancellationToken)
    {
        if (_risk is null || changeSetReader is null)
        {
            return events;
        }

        var assessed = new List<ChangeEvent>(events.Count);
        foreach (var evt in events)
        {
            var files = await changeSetReader.ReadCommitsAsync(path, evt.BeforeValue, evt.AfterValue!, cancellationToken).ConfigureAwait(false);
            assessed.Add(files is null ? evt : evt with { Risk = _risk.Analyze(ChangeSetKind.Commit, files) });
        }

        return assessed;
    }
}
