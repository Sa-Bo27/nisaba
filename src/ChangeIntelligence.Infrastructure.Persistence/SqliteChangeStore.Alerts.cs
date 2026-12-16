using System.Text;
using System.Text.Json;
using ChangeIntelligence.Application.ReadModels;
using ChangeIntelligence.Domain.Rules;
using Microsoft.Data.Sqlite;

namespace ChangeIntelligence.Infrastructure.Persistence;

/// <summary>Alertes des règles : enregistrement (sans doublon d'une alerte ouverte), lecture, acquittement.</summary>
public sealed partial class SqliteChangeStore
{
    private static readonly JsonSerializerOptions AlertJsonOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static async Task InsertAlertsAsync(
        SqliteConnection connection, SqliteTransaction transaction, long repositoryId, IReadOnlyList<RuleAlert> alerts,
        IReadOnlyList<long> eventIds, CancellationToken cancellationToken)
    {
        if (alerts.Count == 0)
        {
            return;
        }

        await using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        // Pas de nouvelle alerte tant qu'une alerte de même dépôt, règle et clé est ouverte.
        insert.CommandText = """
            INSERT INTO Alert (RepositoryId, EventId, DetectedAtUtc, Rule, Severity, Key, ValuesJson)
            SELECT $repositoryId, $eventId, $detectedAt, $rule, $severity, $key, $values
            WHERE NOT EXISTS (
                SELECT 1 FROM Alert
                WHERE RepositoryId = $repositoryId AND Rule = $rule AND Key = $key AND AcknowledgedAtUtc IS NULL);
            """;
        insert.Parameters.AddWithValue("$repositoryId", repositoryId);
        var eventId = insert.Parameters.Add("$eventId", SqliteType.Integer);
        var detectedAt = insert.Parameters.Add("$detectedAt", SqliteType.Text);
        var rule = insert.Parameters.Add("$rule", SqliteType.Text);
        var severity = insert.Parameters.Add("$severity", SqliteType.Text);
        var key = insert.Parameters.Add("$key", SqliteType.Text);
        var values = insert.Parameters.Add("$values", SqliteType.Text);

        foreach (var alert in alerts)
        {
            eventId.Value = alert.EventIndex is { } index && index < eventIds.Count ? eventIds[index] : DBNull.Value;
            detectedAt.Value = FormatDate(alert.DetectedAtUtc);
            rule.Value = alert.Rule;
            severity.Value = alert.Severity.ToString();
            key.Value = alert.Key;
            values.Value = JsonSerializer.Serialize(alert.Values, AlertJsonOptions);
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<AlertPage> GetAlertPageAsync(AlertQuery query, CancellationToken cancellationToken)
    {
        var limit = Math.Clamp(query.Limit, 1, MaxPageSize);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        var sql = new StringBuilder("""
            SELECT a.Id, a.RepositoryId, r.DisplayName, r.Path, a.EventId, a.DetectedAtUtc, a.Rule, a.Severity, a.Key, a.ValuesJson, a.AcknowledgedAtUtc
            FROM Alert a
            JOIN Repository r ON r.Id = a.RepositoryId
            WHERE 1 = 1
            """);

        if (query.OnlyOpen)
        {
            sql.Append(" AND a.AcknowledgedAtUtc IS NULL");
        }

        if (query.RepositoryId is { } repositoryId)
        {
            sql.Append(" AND a.RepositoryId = $repository");
            command.Parameters.AddWithValue("$repository", repositoryId);
        }

        if (query.Rule is { } rule)
        {
            sql.Append(" AND a.Rule = $rule");
            command.Parameters.AddWithValue("$rule", rule);
        }

        if (query.Severity is { } severity)
        {
            sql.Append(" AND a.Severity = $severity");
            command.Parameters.AddWithValue("$severity", severity.ToString());
        }

        if (query.Before is { } before)
        {
            sql.Append(" AND a.Id < $before");
            command.Parameters.AddWithValue("$before", before);
        }

        sql.Append(" ORDER BY a.Id DESC LIMIT $limit;");
        command.Parameters.AddWithValue("$limit", limit + 1);
        command.CommandText = sql.ToString();

        var items = new List<AlertRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new AlertRecord(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetInt64(4),
                ParseDate(reader.GetString(5)),
                reader.GetString(6),
                Enum.Parse<AlertSeverity>(reader.GetString(7)),
                reader.GetString(8),
                JsonSerializer.Deserialize<Dictionary<string, string>>(reader.GetString(9), AlertJsonOptions) ?? [],
                reader.IsDBNull(10) ? null : ParseDate(reader.GetString(10))));
        }

        var hasMore = items.Count > limit;
        if (hasMore)
        {
            items.RemoveAt(items.Count - 1);
        }

        return new AlertPage(items, hasMore ? items[^1].Id : null);
    }

    public async Task<AlertSummary> GetAlertSummaryAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*),
                   COALESCE(SUM(Severity = 'Critical'), 0),
                   COALESCE(SUM(Severity = 'Warning'), 0),
                   COALESCE(SUM(Severity = 'Info'), 0)
            FROM Alert WHERE AcknowledgedAtUtc IS NULL;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return new AlertSummary(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3));
    }

    /// <returns>Vrai si l'alerte existait et était encore ouverte.</returns>
    public async Task<bool> AcknowledgeAlertAsync(long id, DateTimeOffset atUtc, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Alert SET AcknowledgedAtUtc = $at WHERE Id = $id AND AcknowledgedAtUtc IS NULL;";
        command.Parameters.AddWithValue("$at", FormatDate(atUtc));
        command.Parameters.AddWithValue("$id", id);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <returns>Nombre d'alertes acquittées.</returns>
    public async Task<int> AcknowledgeAllAlertsAsync(DateTimeOffset atUtc, long? repositoryId, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Alert SET AcknowledgedAtUtc = $at WHERE AcknowledgedAtUtc IS NULL AND ($repository IS NULL OR RepositoryId = $repository);";
        command.Parameters.AddWithValue("$at", FormatDate(atUtc));
        command.Parameters.AddWithValue("$repository", (object?)repositoryId ?? DBNull.Value);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
