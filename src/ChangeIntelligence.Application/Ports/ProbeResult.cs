using ChangeIntelligence.Domain.Repositories;

namespace ChangeIntelligence.Application.Ports;

/// <summary>Résultat d'une collecte Git sur un dépôt : un snapshot ou une erreur.</summary>
/// <param name="TimedOut">Échec dû au délai de Git dépassé (distingué dans les métriques de fiabilité).</param>
public sealed record ProbeResult(string RepositoryPath, RepositorySnapshot? Snapshot, string? Error, TimeSpan Duration, bool TimedOut = false)
{
    public bool IsSuccess => Snapshot is not null;

    public static ProbeResult Success(RepositorySnapshot snapshot, TimeSpan duration) =>
        new(snapshot.RepositoryPath, snapshot, null, duration);

    public static ProbeResult Failure(string repositoryPath, string error, TimeSpan duration, bool timedOut = false) =>
        new(repositoryPath, null, error, duration, timedOut);
}
