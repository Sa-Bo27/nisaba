namespace ChangeIntelligence.Application.Ports;

/// <summary>Suivi de l'import de l'historique Git (D35) : une seule fois par dépôt.</summary>
public interface IHistoryImportStore
{
    /// <summary>Chemins des dépôts connus dont l'historique n'a pas encore été importé.</summary>
    Task<IReadOnlyList<string>> GetRepositoriesAwaitingHistoryImportAsync(CancellationToken cancellationToken);

    /// <summary>Commits déjà enregistrés pour ce dépôt depuis la date donnée : ils ne sont pas importés une seconde fois.</summary>
    Task<IReadOnlySet<string>> GetKnownCommitShasAsync(string repositoryPath, DateTimeOffset sinceUtc, CancellationToken cancellationToken);

    Task MarkHistoryImportedAsync(string repositoryPath, DateTimeOffset importedAtUtc, CancellationToken cancellationToken);
}
