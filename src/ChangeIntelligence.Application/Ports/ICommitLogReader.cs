using ChangeIntelligence.Domain.Changes;

namespace ChangeIntelligence.Application.Ports;

/// <summary>Lit les commits arrivés entre deux HEAD (message complet, auteur, date).</summary>
public interface ICommitLogReader
{
    /// <param name="from">HEAD précédent ; null au premier commit observé.</param>
    /// <returns>null si l'historique est illisible : l'événement est alors gardé sans ce détail.</returns>
    Task<CommitLog?> ReadAsync(string repositoryPath, string? from, string to, CancellationToken cancellationToken);

    /// <summary>
    /// Historique récent pour l'import (D35) : commits des branches locales et de HEAD depuis <paramref name="sinceUtc"/>,
    /// au plus <paramref name="max"/>, du plus récent au plus ancien.
    /// </summary>
    /// <returns>null si l'historique est illisible (dépôt sans commit, Git en échec).</returns>
    Task<IReadOnlyList<HistoricalCommit>?> ReadHistoryAsync(string repositoryPath, DateTimeOffset sinceUtc, int max, CancellationToken cancellationToken);
}
