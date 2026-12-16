using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Domain.Risk;
using ChangeIntelligence.Infrastructure.Git.Execution;
using ChangeIntelligence.Infrastructure.Git.Parsing;
using ChangeIntelligence.Infrastructure.Git.Security;

namespace ChangeIntelligence.Infrastructure.Git.Readers;

/// <summary>
/// Lit les fichiers et les lignes modifiées d'un ensemble de changements (lecture seule, une commande Git).
/// Git calcule les nombres de lignes ; l'agent ne lit ni ne stocke aucun contenu.
/// </summary>
/// <remarks>
/// Appelé après une collecte réussie, donc après les contrôles de <see cref="RepositoryGuard"/> :
/// un dépôt aux réglages refusés n'arrive jamais jusqu'ici.
/// </remarks>
public sealed class ChangeSetReader(GitRunner runner) : IChangeSetReader
{
    /// <summary>Changements en cours (index et arbre de travail), fichiers non suivis compris.</summary>
    /// <returns>Null si Git n'a pas pu les lire.</returns>
    public async Task<IReadOnlyList<FileDelta>?> ReadWorkingTreeAsync(RepositorySnapshot snapshot, CancellationToken cancellationToken)
    {
        var untracked = snapshot.Entries
            .Where(e => e.Kind == FileChangeKind.Untracked)
            .Select(e => new FileDelta(e.Path, null, null, IsUntracked: true));

        // Dépôt sans commit : rien à comparer, tout est nouveau et sans nombre de lignes.
        if (snapshot.HeadCommit is null)
        {
            return [.. snapshot.Entries.Select(e => new FileDelta(e.Path, null, null, IsUntracked: true))];
        }

        if (snapshot.IsClean)
        {
            return [];
        }

        var tracked = await RunAsync(GitCommand.DiffWorkingTree, snapshot.RepositoryPath, cancellationToken).ConfigureAwait(false);
        return tracked is null ? null : [.. tracked, .. untracked];
    }

    /// <summary>Changements apportés par les commits arrivés entre deux HEAD.</summary>
    /// <param name="from">HEAD précédent ; null pour le tout premier commit du dépôt.</param>
    public Task<IReadOnlyList<FileDelta>?> ReadCommitsAsync(string repositoryPath, string? from, string to, CancellationToken cancellationToken) =>
        RunAsync(from is null ? GitCommand.DiffRoot(to) : GitCommand.DiffRange(from, to), repositoryPath, cancellationToken);

    private async Task<IReadOnlyList<FileDelta>?> RunAsync(GitCommand command, string repositoryPath, CancellationToken cancellationToken)
    {
        try
        {
            var result = await runner.RunAsync(command, repositoryPath, cancellationToken).ConfigureAwait(false);
            return result.Succeeded ? NumstatParser.Parse(result.StandardOutput) : null;
        }
        catch (Exception ex) when (ex is GitExecutionException or FormatException)
        {
            return null;
        }
    }
}
