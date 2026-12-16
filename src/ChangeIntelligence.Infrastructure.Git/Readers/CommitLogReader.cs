using System.Globalization;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Infrastructure.Git.Execution;

namespace ChangeIntelligence.Infrastructure.Git.Readers;

/// <summary>Lit les commits arrivés avec un nouveau HEAD (lecture seule, une commande Git).</summary>
public sealed class CommitLogReader(GitRunner runner) : ICommitLogReader
{
    /// <param name="from">HEAD précédent ; null pour le premier commit d'un dépôt.</param>
    /// <returns>Les commits, ou null si Git n'a pas pu les lire (l'événement reste valable sans eux).</returns>
    public async Task<CommitLog?> ReadAsync(string repositoryPath, string? from, string to, CancellationToken cancellationToken)
    {
        // Un commit de plus que la limite : indique qu'il y en avait d'autres.
        var command = GitCommand.CommitLog(from, to, CommitLog.MaxCommits + 1);
        GitCommandResult result;
        try
        {
            result = await runner.RunAsync(command, repositoryPath, cancellationToken).ConfigureAwait(false);
        }
        catch (GitExecutionException)
        {
            return null;
        }

        if (!result.Succeeded)
        {
            return null;
        }

        var commits = Parse(result.StandardOutput);
        return new CommitLog([.. commits.Take(CommitLog.MaxCommits)], commits.Count > CommitLog.MaxCommits);
    }

    internal static List<CommitInfo> Parse(string output)
    {
        var commits = new List<CommitInfo>();
        foreach (var record in output.Split(GitCommand.RecordSeparator))
        {
            var fields = record.TrimStart('\n', '\r').Split(GitCommand.FieldSeparator, 4);
            if (fields.Length < 4 || fields[0].Length == 0)
            {
                continue;
            }

            if (!DateTimeOffset.TryParse(fields[2], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                continue;
            }

            var message = fields[3].Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd();
            if (message.Length > CommitLog.MaxMessageLength)
            {
                message = message[..CommitLog.MaxMessageLength] + "…";
            }

            commits.Add(new CommitInfo(fields[0], fields[1], date.ToUniversalTime(), message));
        }

        return commits;
    }
}
