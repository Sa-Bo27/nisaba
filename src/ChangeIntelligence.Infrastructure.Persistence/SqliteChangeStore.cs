using System.Globalization;
using System.Text.Json;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Application.ReadModels;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Common;
using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Domain.Rules;
using Microsoft.Data.Sqlite;

namespace ChangeIntelligence.Infrastructure.Persistence;

/// <summary>Historique local dans un fichier SQLite (mode WAL), sûr pour des appels concurrents.</summary>
/// <remarks>
/// Une connexion est ouverte par opération (le pool de Microsoft.Data.Sqlite les réutilise) ;
/// chaque écriture est une transaction. Les attentes sur verrou sont bornées par <c>Default Timeout</c>.
/// </remarks>
public sealed partial class SqliteChangeStore : IChangeStore, IChangeHistory
{
    private const string DateFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly string _connectionString;

    private SqliteChangeStore(string databasePath, TimeSpan busyTimeout)
    {
        DatabasePath = databasePath;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            DefaultTimeout = Math.Max(1, (int)busyTimeout.TotalSeconds),
            Pooling = true,
        }.ToString();
    }

    public string DatabasePath { get; }

    /// <summary>Sauvegarde créée à l'ouverture, avant la mise à niveau du schéma ; null si la base était à jour.</summary>
    public string? LastBackup { get; private set; }

    /// <summary>Version du schéma que cet agent crée ou met à niveau (migrations embarquées).</summary>
    public static int LatestSchemaVersion => SchemaMigrator.LatestVersion;

    /// <summary>Ouvre (ou crée) la base et applique les migrations en attente.</summary>
    /// <param name="busyTimeout">Attente maximale quand la base est verrouillée par un autre processus (30 s par défaut).</param>
    public static async Task<SqliteChangeStore> OpenAsync(string databasePath, CancellationToken cancellationToken = default, TimeSpan? busyTimeout = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        var store = new SqliteChangeStore(databasePath, busyTimeout ?? TimeSpan.FromSeconds(30));

        await using var connection = await store.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, "PRAGMA journal_mode = WAL;", cancellationToken).ConfigureAwait(false);
        store.LastBackup = await SchemaMigrator.MigrateAsync(connection, DatabaseBackups.DirectoryFor(databasePath), cancellationToken).ConfigureAwait(false);
        return store;
    }

    /// <summary>Libère les connexions du pool, ce qui déverrouille le fichier (nécessaire sous Windows pour le supprimer).</summary>
    public static void ReleaseAllConnections() => SqliteConnection.ClearAllPools();

    public async Task<IReadOnlyDictionary<string, RepositorySnapshot>> LoadLatestSnapshotsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT r.Path, s.CapturedAtUtc, s.Branch, s.HeadCommit, s.EntriesJson
            FROM RepositorySnapshot s
            JOIN Repository r ON r.Id = s.RepositoryId
            WHERE s.Id = (SELECT MAX(Id) FROM RepositorySnapshot WHERE RepositoryId = s.RepositoryId);
            """;

        var snapshots = new Dictionary<string, RepositorySnapshot>(PathUtilities.Comparer);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var path = reader.GetString(0);
            snapshots[path] = new RepositorySnapshot
            {
                RepositoryPath = path,
                CapturedAtUtc = ParseDate(reader.GetString(1)),
                Branch = reader.IsDBNull(2) ? null : reader.GetString(2),
                HeadCommit = reader.IsDBNull(3) ? null : reader.GetString(3),
                Entries = JsonSerializer.Deserialize<List<StatusEntry>>(reader.GetString(4), JsonOptions) ?? [],
            };
        }

        return snapshots;
    }

    public async Task SaveRepositoriesAsync(IReadOnlyList<RepositoryIdentity> repositories, DateTimeOffset seenAtUtc, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        foreach (var repository in repositories)
        {
            await UpsertRepositoryAsync(connection, transaction, repository.Path, repository.DisplayName, seenAtUtc, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveObservationAsync(
        string repositoryPath,
        RepositorySnapshot? snapshot,
        IReadOnlyList<ChangeEvent> events,
        CancellationToken cancellationToken,
        IReadOnlyList<RuleAlert>? alerts = null)
    {
        alerts ??= [];
        if (snapshot is null && events.Count == 0 && alerts.Count == 0)
        {
            return;
        }

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var seenAt = snapshot?.CapturedAtUtc ?? (events.Count > 0 ? events[0].DetectedAtUtc : alerts[0].DetectedAtUtc);
        var repositoryId = await UpsertRepositoryAsync(
            connection, transaction, repositoryPath, Path.GetFileName(repositoryPath), seenAt, cancellationToken, keepDisplayName: true).ConfigureAwait(false);

        if (snapshot is not null)
        {
            await using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO RepositorySnapshot (RepositoryId, CapturedAtUtc, Branch, HeadCommit, IsDetached, StatusHash, EntriesJson, RiskJson)
                VALUES ($repositoryId, $capturedAt, $branch, $head, $isDetached, $statusHash, $entries, $risk);
                """;
            insert.Parameters.AddWithValue("$repositoryId", repositoryId);
            insert.Parameters.AddWithValue("$capturedAt", FormatDate(snapshot.CapturedAtUtc));
            insert.Parameters.AddWithValue("$branch", (object?)snapshot.Branch ?? DBNull.Value);
            insert.Parameters.AddWithValue("$head", (object?)snapshot.HeadCommit ?? DBNull.Value);
            insert.Parameters.AddWithValue("$isDetached", snapshot.IsDetached);
            insert.Parameters.AddWithValue("$statusHash", snapshot.StatusHash);
            insert.Parameters.AddWithValue("$entries", JsonSerializer.Serialize(snapshot.Entries, JsonOptions));
            insert.Parameters.AddWithValue("$risk", (object?)SerializeRisk(snapshot.Risk) ?? DBNull.Value);
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var eventIds = new List<long>(events.Count);
        await using (var insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO ChangeEvent (RepositoryId, DetectedAtUtc, Type, Summary, BeforeValue, AfterValue, FilePath, CommitsJson, RiskJson)
                VALUES ($repositoryId, $detectedAt, $type, $summary, $before, $after, $filePath, $commits, $risk)
                RETURNING Id;
                """;
            var repositoryParameter = insert.Parameters.Add("$repositoryId", SqliteType.Integer);
            var detectedAt = insert.Parameters.Add("$detectedAt", SqliteType.Text);
            var type = insert.Parameters.Add("$type", SqliteType.Text);
            var summary = insert.Parameters.Add("$summary", SqliteType.Text);
            var before = insert.Parameters.Add("$before", SqliteType.Text);
            var after = insert.Parameters.Add("$after", SqliteType.Text);
            var filePath = insert.Parameters.Add("$filePath", SqliteType.Text);
            var commits = insert.Parameters.Add("$commits", SqliteType.Text);
            var risk = insert.Parameters.Add("$risk", SqliteType.Text);
            repositoryParameter.Value = repositoryId;

            foreach (var evt in events)
            {
                detectedAt.Value = FormatDate(evt.DetectedAtUtc);
                type.Value = evt.Type.ToString();
                summary.Value = evt.Summary;
                before.Value = (object?)evt.BeforeValue ?? DBNull.Value;
                after.Value = (object?)evt.AfterValue ?? DBNull.Value;
                filePath.Value = (object?)evt.FilePath ?? DBNull.Value;
                commits.Value = (object?)SerializeCommits(evt.Commits) ?? DBNull.Value;
                risk.Value = (object?)SerializeRisk(evt.Risk) ?? DBNull.Value;
                eventIds.Add((long)(await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!);
            }
        }

        await InsertAlertsAsync(connection, transaction, repositoryId, alerts, eventIds, cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveRunAsync(AgentRun run, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AgentRun (StartedAtUtc, FinishedAtUtc, Status, RepositoryCount, FailureCount, EventCount, ErrorSummary)
            VALUES ($started, $finished, $status, $repositories, $failures, $events, $error);
            """;
        command.Parameters.AddWithValue("$started", FormatDate(run.StartedAtUtc));
        command.Parameters.AddWithValue("$finished", FormatDate(run.FinishedAtUtc));
        command.Parameters.AddWithValue("$status", run.Status.ToString());
        command.Parameters.AddWithValue("$repositories", run.RepositoryCount);
        command.Parameters.AddWithValue("$failures", run.FailureCount);
        command.Parameters.AddWithValue("$events", run.EventCount);
        command.Parameters.AddWithValue("$error", (object?)run.ErrorSummary ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> PruneRunsAsync(DateTimeOffset olderThanUtc, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM AgentRun WHERE StartedAtUtc < $limit;";
        command.Parameters.AddWithValue("$limit", FormatDate(olderThanUtc));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Événements les plus récents d'abord (diagnostic, future API locale).</summary>
    public Task<IReadOnlyList<ChangeEvent>> GetRecentEventsAsync(int limit, CancellationToken cancellationToken) =>
        GetEventsAsync(DateTimeOffset.MinValue, limit, cancellationToken);

    /// <summary>Événements détectés depuis <paramref name="sinceUtc"/>, les plus récents d'abord.</summary>
    public async Task<IReadOnlyList<ChangeEvent>> GetEventsAsync(DateTimeOffset sinceUtc, int limit, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT r.Path, e.DetectedAtUtc, e.Type, e.Summary, e.BeforeValue, e.AfterValue, e.FilePath, e.CommitsJson, e.RiskJson
            FROM ChangeEvent e
            JOIN Repository r ON r.Id = e.RepositoryId
            WHERE e.DetectedAtUtc >= $since
            ORDER BY e.DetectedAtUtc DESC, e.Id DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$since", FormatDate(sinceUtc));
        command.Parameters.AddWithValue("$limit", limit);

        var events = new List<ChangeEvent>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            events.Add(new ChangeEvent(
                reader.GetString(0),
                ParseDate(reader.GetString(1)),
                Enum.Parse<EventType>(reader.GetString(2)),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                DeserializeCommits(reader, 7),
                DeserializeRisk(reader, 8)));
        }

        return events;
    }

    public Task<IReadOnlyList<AgentRun>> GetRecentRunsAsync(int limit, CancellationToken cancellationToken) =>
        GetRunsAsync(DateTimeOffset.MinValue, limit, cancellationToken);

    /// <summary>Bilans de cycle démarrés depuis <paramref name="sinceUtc"/>, les plus récents d'abord.</summary>
    public async Task<IReadOnlyList<AgentRun>> GetRunsAsync(DateTimeOffset sinceUtc, int limit, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT StartedAtUtc, FinishedAtUtc, Status, RepositoryCount, FailureCount, EventCount, ErrorSummary
            FROM AgentRun WHERE StartedAtUtc >= $since ORDER BY StartedAtUtc DESC, Id DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$since", FormatDate(sinceUtc));
        command.Parameters.AddWithValue("$limit", limit);

        var runs = new List<AgentRun>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            runs.Add(new AgentRun(
                ParseDate(reader.GetString(0)),
                ParseDate(reader.GetString(1)),
                Enum.Parse<AgentRunStatus>(reader.GetString(2)),
                reader.GetInt32(3),
                reader.GetInt32(4),
                reader.GetInt32(5),
                reader.IsDBNull(6) ? null : reader.GetString(6)));
        }

        return runs;
    }

    public async Task<StoreStatistics> GetStatisticsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var version = await SchemaMigrator.GetVersionAsync(connection, cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT (SELECT COUNT(*) FROM Repository), (SELECT COUNT(*) FROM RepositorySnapshot),
                   (SELECT COUNT(*) FROM ChangeEvent), (SELECT COUNT(*) FROM AgentRun);
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return new StoreStatistics(version, reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3));
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, "PRAGMA foreign_keys = ON;", cancellationToken).ConfigureAwait(false);
        return connection;
    }

    private static async Task<long> UpsertRepositoryAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string path,
        string displayName,
        DateTimeOffset seenAtUtc,
        CancellationToken cancellationToken,
        bool keepDisplayName = false)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            INSERT INTO Repository (PathKey, Path, DisplayName, FirstSeenUtc, LastSeenUtc)
            VALUES ($key, $path, $name, $seen, $seen)
            ON CONFLICT (PathKey) DO UPDATE SET
                Path = excluded.Path,
                {(keepDisplayName ? "" : "DisplayName = excluded.DisplayName,")}
                LastSeenUtc = MAX(LastSeenUtc, excluded.LastSeenUtc)
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$key", PathUtilities.Key(path));
        command.Parameters.AddWithValue("$path", path);
        command.Parameters.AddWithValue("$name", displayName);
        command.Parameters.AddWithValue("$seen", FormatDate(seenAtUtc));
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string FormatDate(DateTimeOffset value) =>
        value.UtcDateTime.ToString(DateFormat, CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseDate(string value) =>
        new(DateTime.ParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal), TimeSpan.Zero);
}
