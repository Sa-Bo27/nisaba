using ChangeIntelligence.Application.Ports;
using Microsoft.Data.Sqlite;

namespace ChangeIntelligence.Infrastructure.Persistence;

/// <summary>Purges par lots de la politique de rétention (D30) et récupération de l'espace disque.</summary>
public sealed partial class SqliteChangeStore : IRetentionStore
{
    /// <summary>Tables présentées dans la vue Stockage, dans cet ordre.</summary>
    private static readonly string[] SizedTables =
    [
        "Repository", "RepositorySnapshot", "ChangeEvent", "Alert", "AgentRun", "Digest", "Recipient",
        "AgentSession", "RepositoryHealthHour", "StorageSample",
    ];

    public Task<int> PruneEventsAsync(DateTimeOffset olderThanUtc, int batchSize, CancellationToken cancellationToken) =>
        DeleteInBatchesAsync("""
            DELETE FROM ChangeEvent WHERE Id IN (
                SELECT e.Id FROM ChangeEvent e
                WHERE e.DetectedAtUtc < $limit
                  AND NOT EXISTS (SELECT 1 FROM Alert a WHERE a.EventId = e.Id AND a.AcknowledgedAtUtc IS NULL)
                LIMIT $batch);
            """, olderThanUtc, batchSize, cancellationToken);

    // « Dernier » snapshot = plus grand Id du dépôt, comme au rechargement (LoadLatestSnapshotsAsync).
    public Task<int> PruneSnapshotsAsync(DateTimeOffset olderThanUtc, int batchSize, CancellationToken cancellationToken) =>
        DeleteInBatchesAsync("""
            DELETE FROM RepositorySnapshot WHERE Id IN (
                SELECT s.Id FROM RepositorySnapshot s
                WHERE s.CapturedAtUtc < $limit
                  AND s.Id <> (SELECT MAX(Id) FROM RepositorySnapshot WHERE RepositoryId = s.RepositoryId)
                LIMIT $batch);
            """, olderThanUtc, batchSize, cancellationToken);

    public Task<int> PruneAcknowledgedAlertsAsync(DateTimeOffset acknowledgedBeforeUtc, int batchSize, CancellationToken cancellationToken) =>
        DeleteInBatchesAsync("""
            DELETE FROM Alert WHERE Id IN (
                SELECT Id FROM Alert WHERE AcknowledgedAtUtc IS NOT NULL AND AcknowledgedAtUtc < $limit LIMIT $batch);
            """, acknowledgedBeforeUtc, batchSize, cancellationToken);

    public async Task<bool> EnsureIncrementalVacuumAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA auto_vacuum;";
        if (Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)) == 2)
        {
            return false;
        }

        // Le mode ne change qu'après un VACUUM complet, hors transaction : la base est réécrite une fois.
        command.CommandText = "PRAGMA auto_vacuum = INCREMENTAL; VACUUM;";
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task ReclaimSpaceAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        // incremental_vacuum rend les pages libres au système de fichiers ; le point de contrôle vide ensuite
        // le journal WAL, qui sinon garde la taille atteinte pendant la purge.
        await ExecuteAsync(connection, "PRAGMA incremental_vacuum;", cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, "PRAGMA wal_checkpoint(TRUNCATE);", cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, "PRAGMA optimize;", cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TableSize>> GetTableSizesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        // Noms de tables issus d'une liste fixe, jamais d'une entrée : la concaténation est sans risque.
        command.CommandText = "SELECT " + string.Join(", ", SizedTables.Select(t => $"(SELECT COUNT(*) FROM {t})")) + ";";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return [.. SizedTables.Select((table, i) => new TableSize(table, reader.GetInt64(i)))];
    }

    /// <summary>Répète la suppression d'au plus <paramref name="batchSize"/> lignes, chacune dans sa transaction, jusqu'à épuisement.</summary>
    private async Task<int> DeleteInBatchesAsync(string sql, DateTimeOffset limit, int batchSize, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
        var total = 0;
        while (true)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            command.Parameters.AddWithValue("$limit", FormatDate(limit));
            command.Parameters.AddWithValue("$batch", batchSize);
            var deleted = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

            total += deleted;
            if (deleted < batchSize)
            {
                return total;
            }
        }
    }
}
