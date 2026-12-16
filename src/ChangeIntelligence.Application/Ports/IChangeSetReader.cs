using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Domain.Risk;

namespace ChangeIntelligence.Application.Ports;

/// <summary>Lignes ajoutées et supprimées par fichier, pour l'analyse de risque.</summary>
public interface IChangeSetReader
{
    /// <summary>Changements en cours (index et copie de travail) ; null si illisibles.</summary>
    Task<IReadOnlyList<FileDelta>?> ReadWorkingTreeAsync(RepositorySnapshot snapshot, CancellationToken cancellationToken);

    /// <summary>Changements apportés par les commits entre deux HEAD ; null si illisibles.</summary>
    Task<IReadOnlyList<FileDelta>?> ReadCommitsAsync(string repositoryPath, string? from, string to, CancellationToken cancellationToken);
}
