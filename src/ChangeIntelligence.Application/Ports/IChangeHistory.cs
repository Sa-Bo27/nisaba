using ChangeIntelligence.Application.ReadModels;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Monitoring;

namespace ChangeIntelligence.Application.Ports;

/// <summary>
/// Lectures de l'historique local pour l'interface, les rapports et les diagnostics. Seule écriture :
/// l'acquittement des alertes, demandé depuis l'interface.
/// </summary>
public interface IChangeHistory
{
    Task<StoreStatistics> GetStatisticsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<RepositorySummary>> GetRepositoriesAsync(CancellationToken cancellationToken);

    Task<RepositoryDetail?> GetRepositoryAsync(long id, CancellationToken cancellationToken);

    Task<EventPage> GetEventPageAsync(EventQuery query, CancellationToken cancellationToken);

    /// <summary>Événements détectés depuis la date donnée, du plus récent au plus ancien.</summary>
    Task<IReadOnlyList<ChangeEvent>> GetEventsAsync(DateTimeOffset sinceUtc, int limit, CancellationToken cancellationToken);

    /// <summary>Début du tout premier cycle conservé : l'historique ne remonte pas plus loin.</summary>
    Task<DateTimeOffset?> GetFirstRunStartAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<AgentRun>> GetRunsAsync(DateTimeOffset sinceUtc, int limit, CancellationToken cancellationToken);

    Task<IReadOnlyList<AgentRun>> GetRecentRunsAsync(int limit, CancellationToken cancellationToken);

    Task<AlertPage> GetAlertPageAsync(AlertQuery query, CancellationToken cancellationToken);

    Task<AlertSummary> GetAlertSummaryAsync(CancellationToken cancellationToken);

    Task<bool> AcknowledgeAlertAsync(long id, DateTimeOffset atUtc, CancellationToken cancellationToken);

    Task<int> AcknowledgeAllAlertsAsync(DateTimeOffset atUtc, long? repositoryId, CancellationToken cancellationToken);
}
