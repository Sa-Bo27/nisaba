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

    public async Task<IReadOnlyList<HistoricalCommit>?> ReadHistoryAsync(
        string repositoryPath, DateTimeOffset sinceUtc, int max, CancellationToken cancellationToken)
    {
        GitCommandResult result;
        try
        {
            result = await runner.RunAsync(GitCommand.CommitHistory(sinceUtc, max), repositoryPath, cancellationToken).ConfigureAwait(false);
        }
        catch (GitExecutionException)
        {
            return null;
        }

        return result.Succeeded ? ParseHistory(result.StandardOutput) : null;
    }

    /// <summary>Format de <see cref="GitCommand.CommitHistory"/> : sha, parents, auteur, date, message.</summary>
    internal static List<HistoricalCommit> ParseHistory(string output)
    {
        var commits = new List<HistoricalCommit>();
        foreach (var record in output.Split(GitCommand.RecordSeparator))
        {
            var fields = record.TrimStart('\n', '\r').Split(GitCommand.FieldSeparator, 5);
            if (fields.Length < 5 || fields[0].Length == 0
                || ToCommit(fields[0], fields[2], fields[3], fields[4]) is not { } commit)
            {
                continue;
            }

            // Premier parent : la branche sur laquelle le commit a été fait (pour une fusion, le reste vient d'ailleurs).
            var parent = fields[1].Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            commits.Add(new HistoricalCommit(commit, parent));
        }

        return commits;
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

            if (ToCommit(fields[0], fields[1], fields[2], fields[3]) is { } commit)
            {
                commits.Add(commit);
            }
        }

        return commits;
    }

    private static CommitInfo? ToCommit(string sha, string author, string dateText, string rawMessage)
    {
        if (!DateTimeOffset.TryParse(dateText, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return null;
        }

        var message = rawMessage.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd();
        if (message.Length > CommitLog.MaxMessageLength)
        {
            message = message[..CommitLog.MaxMessageLength] + "…";
        }

        return new CommitInfo(sha, author, date.ToUniversalTime(), message);
    }
}
