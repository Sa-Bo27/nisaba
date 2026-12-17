using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Common;

namespace ChangeIntelligence.Infrastructure.Persistence;

/// <summary>Suivi de l'import de l'historique Git (D35, migration 009).</summary>
public sealed partial class SqliteChangeStore : IHistoryImportStore
{
    public async Task<IReadOnlyList<string>> GetRepositoriesAwaitingHistoryImportAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Path FROM Repository WHERE HistoryImportedAtUtc IS NULL AND IsEnabled = 1 ORDER BY Id;";
        var paths = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            paths.Add(reader.GetString(0));
        }

        return paths;
    }

    public async Task<IReadOnlySet<string>> GetKnownCommitShasAsync(string repositoryPath, DateTimeOffset sinceUtc, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        // Un commit de la période a été vu arriver à sa date ou après : DetectedAtUtc >= sinceUtc suffit.
        command.CommandText = """
            SELECT e.CommitsJson
            FROM ChangeEvent e
            JOIN Repository r ON r.Id = e.RepositoryId
            WHERE r.PathKey = $key AND e.Type = 'NewCommit' AND e.CommitsJson IS NOT NULL AND e.DetectedAtUtc >= $since;
            """;
        command.Parameters.AddWithValue("$key", PathUtilities.Key(repositoryPath));
        command.Parameters.AddWithValue("$since", FormatDate(sinceUtc));
        var shas = new HashSet<string>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (DeserializeCommits(reader, 0) is { } log)
            {
                shas.UnionWith(log.Commits.Select(c => c.Sha));
            }
        }

        return shas;
    }

    public async Task MarkHistoryImportedAsync(string repositoryPath, DateTimeOffset importedAtUtc, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Repository SET HistoryImportedAtUtc = $at WHERE PathKey = $key;";
        command.Parameters.AddWithValue("$at", FormatDate(importedAtUtc));
        command.Parameters.AddWithValue("$key", PathUtilities.Key(repositoryPath));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
