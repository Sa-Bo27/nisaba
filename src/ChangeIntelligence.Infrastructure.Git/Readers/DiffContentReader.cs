using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.AI;
using ChangeIntelligence.Infrastructure.Git.Execution;
using ChangeIntelligence.Infrastructure.Git.Parsing;
using ChangeIntelligence.Infrastructure.Git.Security;

namespace ChangeIntelligence.Infrastructure.Git.Readers;

/// <summary>
/// Lit le texte des diffs (lecture seule) pour l'option « inclure le code » des rapports d'activité.
/// La demande arrive longtemps après la collecte : le dépôt a pu changer. Chaque lecture refait donc d'abord la
/// collecte complète (<see cref="IRepositoryProbe"/> : <see cref="RepositoryGuard"/>, configuration refusée…) ;
/// un dépôt refusé n'est jamais lu.
/// </summary>
public sealed class DiffContentReader(GitRunner runner, IRepositoryProbe probe) : IDiffContentReader
{
    public async Task<IReadOnlyList<AiFileDiff>?> ReadCommitRangeAsync(
        string repositoryPath, string? fromSha, string toSha, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        if (paths.Count == 0)
        {
            return [];
        }

        var check = await probe.ProbeAsync(repositoryPath, cancellationToken).ConfigureAwait(false);
        if (!check.IsSuccess)
        {
            return null;
        }

        try
        {
            var diffs = new List<AiFileDiff>();
            foreach (var chunk in paths.Chunk(GitCommand.MaxPathsPerCommand))
            {
                var command = fromSha is null ? GitCommand.DiffContentRoot(toSha, chunk) : GitCommand.DiffContentRange(fromSha, toSha, chunk);
                var result = await runner.RunAsync(command, repositoryPath, cancellationToken).ConfigureAwait(false);
                if (!result.Succeeded)
                {
                    return null;
                }

                diffs.AddRange(PatchParser.Parse(result.StandardOutput));
            }

            return diffs;
        }
        catch (Exception ex) when (ex is GitExecutionException or ArgumentException or FormatException)
        {
            return null;
        }
    }
}
