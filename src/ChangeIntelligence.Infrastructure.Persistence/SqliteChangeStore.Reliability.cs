using System.Globalization;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Common;
using ChangeIntelligence.Domain.Monitoring;
using Microsoft.Data.Sqlite;

namespace ChangeIntelligence.Infrastructure.Persistence;

/// <summary>Métriques de fiabilité (migration 007) : sessions, agrégats horaires par dépôt, relevés de volume.</summary>
public sealed partial class SqliteChangeStore : IReliabilityStore
{
    private const string DayFormat = "yyyy-MM-dd";

    public async Task<int> CloseOpenSessionsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE AgentSession SET EndedAtUtc = LastHeartbeatUtc, EndReason = 'Unclean'
            WHERE EndReason IS NULL;
            """;
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<long> StartSessionAsync(string version, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AgentSession (Version, StartedAtUtc, LastHeartbeatUtc) VALUES ($version, $now, $now)
            RETURNING Id;
            """;
        command.Parameters.AddWithValue("$version", version);
        command.Parameters.AddWithValue("$now", FormatDate(nowUtc));
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    public async Task HeartbeatAsync(long sessionId, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE AgentSession SET LastHeartbeatUtc = MAX(LastHeartbeatUtc, $now)
            WHERE Id = $id AND EndReason IS NULL;
            """;
        command.Parameters.AddWithValue("$id", sessionId);
        command.Parameters.AddWithValue("$now", FormatDate(nowUtc));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task EndSessionAsync(long sessionId, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE AgentSession SET LastHeartbeatUtc = MAX(LastHeartbeatUtc, $now), EndedAtUtc = MAX(LastHeartbeatUtc, $now), EndReason = 'Clean'
            WHERE Id = $id AND EndReason IS NULL;
            """;
        command.Parameters.AddWithValue("$id", sessionId);
        command.Parameters.AddWithValue("$now", FormatDate(nowUtc));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RecordProbesAsync(IReadOnlyCollection<ProbeSample> samples, CancellationToken cancellationToken)
    {
        // Pré-agrégation : une seule écriture par dépôt et par heure, quel que soit le nombre de collectes.
        var groups = samples
            .GroupBy(s => (Key: PathUtilities.Key(s.RepositoryPath), Hour: TruncateToHour(s.AtUtc)))
            .ToList();
        if (groups.Count == 0)
        {
            return;
        }

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        // Le WHERE lève l'ambiguïté de syntaxe entre INSERT … SELECT et ON CONFLICT (exigé par SQLite).
        command.CommandText = """
            INSERT INTO RepositoryHealthHour (RepositoryId, HourUtc, Probes, Failures, TimedOut, TotalMs, MaxMs)
            SELECT Id, $hour, $probes, $failures, $timedOut, $total, $max FROM Repository WHERE PathKey = $key
            ON CONFLICT (RepositoryId, HourUtc) DO UPDATE SET
                Probes = Probes + excluded.Probes,
                Failures = Failures + excluded.Failures,
                TimedOut = TimedOut + excluded.TimedOut,
                TotalMs = TotalMs + excluded.TotalMs,
                MaxMs = MAX(MaxMs, excluded.MaxMs);
            """;
        var key = command.Parameters.Add("$key", SqliteType.Text);
        var hour = command.Parameters.Add("$hour", SqliteType.Text);
        var probes = command.Parameters.Add("$probes", SqliteType.Integer);
        var failures = command.Parameters.Add("$failures", SqliteType.Integer);
        var timedOut = command.Parameters.Add("$timedOut", SqliteType.Integer);
        var total = command.Parameters.Add("$total", SqliteType.Real);
        var max = command.Parameters.Add("$max", SqliteType.Real);

        foreach (var group in groups)
        {
            key.Value = group.Key.Key;
            hour.Value = FormatDate(group.Key.Hour);
            probes.Value = group.Count();
            failures.Value = group.Count(s => s.Outcome != ProbeOutcome.Succeeded);
            timedOut.Value = group.Count(s => s.Outcome == ProbeOutcome.TimedOut);
            total.Value = group.Sum(s => s.Duration.TotalMilliseconds);
            max.Value = group.Max(s => s.Duration.TotalMilliseconds);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveStorageSampleAsync(DateOnly date, long databaseBytes, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR REPLACE INTO StorageSample (DateUtc, DatabaseBytes, Snapshots, Events, Runs)
            VALUES ($date, $bytes,
                    (SELECT COUNT(*) FROM RepositorySnapshot), (SELECT COUNT(*) FROM ChangeEvent), (SELECT COUNT(*) FROM AgentRun));
            """;
        command.Parameters.AddWithValue("$date", date.ToString(DayFormat, CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$bytes", databaseBytes);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AgentSession>> GetSessionsAsync(DateTimeOffset sinceUtc, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        // Une session commencée avant la période mais encore active pendant celle-ci en fait partie.
        command.CommandText = """
            SELECT Id, Version, StartedAtUtc, LastHeartbeatUtc, EndedAtUtc, EndReason FROM AgentSession
            WHERE COALESCE(EndedAtUtc, LastHeartbeatUtc) >= $since OR EndReason IS NULL
            ORDER BY StartedAtUtc, Id;
            """;
        command.Parameters.AddWithValue("$since", FormatDate(sinceUtc));

        var sessions = new List<AgentSession>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            sessions.Add(new AgentSession(
                reader.GetInt64(0),
                reader.GetString(1),
                ParseDate(reader.GetString(2)),
                ParseDate(reader.GetString(3)),
                reader.IsDBNull(4) ? null : ParseDate(reader.GetString(4)),
                reader.IsDBNull(5) ? null : Enum.Parse<SessionEnd>(reader.GetString(5))));
        }

        return sessions;
    }

    public async Task<IReadOnlyList<RepositoryHealthHour>> GetRepositoryHealthAsync(DateTimeOffset sinceUtc, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT h.RepositoryId, r.DisplayName, h.HourUtc, h.Probes, h.Failures, h.TimedOut, h.TotalMs, h.MaxMs
            FROM RepositoryHealthHour h
            JOIN Repository r ON r.Id = h.RepositoryId
            WHERE h.HourUtc >= $since
            ORDER BY h.RepositoryId, h.HourUtc;
            """;
        command.Parameters.AddWithValue("$since", FormatDate(TruncateToHour(sinceUtc)));

        var hours = new List<RepositoryHealthHour>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            hours.Add(new RepositoryHealthHour(
                reader.GetInt64(0),
                reader.GetString(1),
                ParseDate(reader.GetString(2)),
                reader.GetInt32(3),
                reader.GetInt32(4),
                reader.GetInt32(5),
                reader.GetDouble(6),
                reader.GetDouble(7)));
        }

        return hours;
    }

    public async Task<IReadOnlyList<StorageSample>> GetStorageSamplesAsync(DateOnly since, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT DateUtc, DatabaseBytes, Snapshots, Events, Runs FROM StorageSample
            WHERE DateUtc >= $since ORDER BY DateUtc;
            """;
        command.Parameters.AddWithValue("$since", since.ToString(DayFormat, CultureInfo.InvariantCulture));

        var samples = new List<StorageSample>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            samples.Add(new StorageSample(
                DateOnly.ParseExact(reader.GetString(0), DayFormat, CultureInfo.InvariantCulture),
                reader.GetInt64(1),
                reader.GetInt64(2),
                reader.GetInt64(3),
                reader.GetInt64(4)));
        }

        return samples;
    }

    public async Task<int> PruneReliabilityAsync(DateTimeOffset olderThanUtc, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        // La session en cours n'est jamais supprimée.
        command.CommandText = """
            DELETE FROM AgentSession WHERE EndReason IS NOT NULL AND EndedAtUtc < $limit;
            DELETE FROM RepositoryHealthHour WHERE HourUtc < $limit;
            DELETE FROM StorageSample WHERE DateUtc < $day;
            """;
        command.Parameters.AddWithValue("$limit", FormatDate(olderThanUtc));
        command.Parameters.AddWithValue("$day", DateOnly.FromDateTime(olderThanUtc.UtcDateTime).ToString(DayFormat, CultureInfo.InvariantCulture));
        var deleted = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return deleted;
    }

    private static DateTimeOffset TruncateToHour(DateTimeOffset value)
    {
        var utc = value.UtcDateTime;
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, TimeSpan.Zero);
    }
}
