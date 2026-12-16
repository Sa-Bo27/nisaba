using System.Text;
using System.Text.Json;
using ChangeIntelligence.Application.ReadModels;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Domain.Risk;
using Microsoft.Data.Sqlite;

namespace ChangeIntelligence.Infrastructure.Persistence;

/// <summary>Lectures pour l'interface locale (API en lecture seule).</summary>
public sealed partial class SqliteChangeStore
{
    public const int MaxPageSize = 500;

    /// <summary>Début du tout premier cycle conservé : l'historique ne remonte pas plus loin.</summary>
    public async Task<DateTimeOffset?> GetFirstRunStartAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT MIN(StartedAtUtc) FROM AgentRun;";
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is string first ? ParseDate(first) : null;
    }

    public async Task<IReadOnlyList<RepositorySummary>> GetRepositoriesAsync(CancellationToken cancellationToken) =>
        await QueryRepositoriesAsync(null, cancellationToken).ConfigureAwait(false);

    public async Task<RepositoryDetail?> GetRepositoryAsync(long id, CancellationToken cancellationToken)
    {
        var summary = (await QueryRepositoriesAsync(id, cancellationToken).ConfigureAwait(false)).FirstOrDefault();
        if (summary is null)
        {
            return null;
        }

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EntriesJson, RiskJson FROM RepositorySnapshot WHERE RepositoryId = $id ORDER BY Id DESC LIMIT 1;";
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return new RepositoryDetail(summary, []);
        }

        var entries = JsonSerializer.Deserialize<List<StatusEntry>>(reader.GetString(0), JsonOptions) ?? [];
        return new RepositoryDetail(summary, entries, DeserializeRisk(reader, 1));
    }

    /// <summary>Événements du plus récent au plus ancien, filtrés, par pages (pagination par curseur).</summary>
    public async Task<EventPage> GetEventPageAsync(EventQuery query, CancellationToken cancellationToken)
    {
        var limit = Math.Clamp(query.Limit, 1, MaxPageSize);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        var sql = new StringBuilder("""
            SELECT e.Id, e.RepositoryId, r.DisplayName, r.Path, e.DetectedAtUtc, e.Type, e.Summary, e.BeforeValue, e.AfterValue, e.FilePath,
                   e.CommitsJson, e.RiskJson
            FROM ChangeEvent e
            JOIN Repository r ON r.Id = e.RepositoryId
            WHERE 1 = 1
            """);

        if (query.RepositoryId is { } repositoryId)
        {
            sql.Append(" AND e.RepositoryId = $repository");
            command.Parameters.AddWithValue("$repository", repositoryId);
        }

        if (query.SinceUtc is { } since)
        {
            sql.Append(" AND e.DetectedAtUtc >= $since");
            command.Parameters.AddWithValue("$since", FormatDate(since));
        }

        if (query.UntilUtc is { } until)
        {
            sql.Append(" AND e.DetectedAtUtc < $until");
            command.Parameters.AddWithValue("$until", FormatDate(until));
        }

        if (query.Before is { } before)
        {
            sql.Append(" AND e.Id < $before");
            command.Parameters.AddWithValue("$before", before);
        }

        if (query.Types is { Count: > 0 } types)
        {
            var names = types.Distinct().Select((type, i) =>
            {
                command.Parameters.AddWithValue($"$type{i}", type.ToString());
                return $"$type{i}";
            });
            sql.Append($" AND e.Type IN ({string.Join(", ", names)})");
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            // Le JSON des commits est stocké sans échappement des accents : la recherche porte aussi sur les messages.
            sql.Append(@" AND (e.Summary LIKE $search ESCAPE '\' OR e.FilePath LIKE $search ESCAPE '\' OR e.CommitsJson LIKE $search ESCAPE '\')");
            command.Parameters.AddWithValue("$search", "%" + EscapeLike(query.Search.Trim()) + "%");
        }

        // Une ligne de plus que demandé : indique s'il existe une page suivante.
        sql.Append(" ORDER BY e.Id DESC LIMIT $limit;");
        command.Parameters.AddWithValue("$limit", limit + 1);
        command.CommandText = sql.ToString();

        var items = new List<EventRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new EventRecord(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetString(2),
                reader.GetString(3),
                ParseDate(reader.GetString(4)),
                Enum.Parse<EventType>(reader.GetString(5)),
                reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                DeserializeCommits(reader, 10),
                DeserializeRisk(reader, 11)));
        }

        var hasMore = items.Count > limit;
        if (hasMore)
        {
            items.RemoveAt(items.Count - 1);
        }

        return new EventPage(items, hasMore ? items[^1].Id : null);
    }

    private async Task<List<RepositorySummary>> QueryRepositoriesAsync(long? id, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT r.Id, r.Path, r.DisplayName, r.FirstSeenUtc, r.LastSeenUtc, r.IsEnabled,
                   s.CapturedAtUtc, s.Branch, s.HeadCommit, s.IsDetached, json_array_length(s.EntriesJson),
                   (SELECT COUNT(*) FROM ChangeEvent e WHERE e.RepositoryId = r.Id),
                   (SELECT MAX(e.DetectedAtUtc) FROM ChangeEvent e WHERE e.RepositoryId = r.Id),
                   (SELECT e.Type FROM ChangeEvent e WHERE e.RepositoryId = r.Id ORDER BY e.Id DESC LIMIT 1),
                   json_extract(s.RiskJson, '$.score'), json_extract(s.RiskJson, '$.level')
            FROM Repository r
            LEFT JOIN RepositorySnapshot s ON s.Id = (SELECT MAX(Id) FROM RepositorySnapshot WHERE RepositoryId = r.Id)
            WHERE $id IS NULL OR r.Id = $id
            ORDER BY r.DisplayName COLLATE NOCASE, r.Path;
            """;
        command.Parameters.AddWithValue("$id", (object?)id ?? DBNull.Value);

        var repositories = new List<RepositorySummary>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var hasSnapshot = !reader.IsDBNull(6);
            repositories.Add(new RepositorySummary(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                ParseDate(reader.GetString(3)),
                ParseDate(reader.GetString(4)),
                reader.GetInt64(5) == 1,
                hasSnapshot ? ParseDate(reader.GetString(6)) : null,
                reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                hasSnapshot && reader.GetInt64(9) == 1,
                hasSnapshot ? reader.GetInt32(10) : 0,
                reader.GetInt64(11),
                reader.IsDBNull(12) ? null : ParseDate(reader.GetString(12)),
                reader.IsDBNull(13) ? null : Enum.Parse<EventType>(reader.GetString(13)),
                reader.IsDBNull(14) ? null : reader.GetInt32(14),
                reader.IsDBNull(15) ? null : Enum.Parse<RiskLevel>(reader.GetString(15))));
        }

        return repositories;
    }

    /// <summary>
    /// Sans échappement des caractères non ASCII (« é » reste « é ») : le texte n'est jamais injecté dans
    /// du HTML côté serveur, et la recherche LIKE sur les messages de commit fonctionne avec les accents.
    /// </summary>
    private static readonly JsonSerializerOptions CommitJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Énumérations en texte (« High ») : lisibles en SQL (json_extract) et stables si l'ordre change.</summary>
    private static readonly JsonSerializerOptions RiskJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    private static string? SerializeRisk(RiskAssessment? risk) =>
        risk is null ? null : JsonSerializer.Serialize(risk, RiskJsonOptions);

    private static RiskAssessment? DeserializeRisk(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : JsonSerializer.Deserialize<RiskAssessment>(reader.GetString(ordinal), RiskJsonOptions);

    private static string? SerializeCommits(CommitLog? commits) =>
        commits is null ? null : JsonSerializer.Serialize(commits, CommitJsonOptions);

    private static CommitLog? DeserializeCommits(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : JsonSerializer.Deserialize<CommitLog>(reader.GetString(ordinal), CommitJsonOptions);

    private static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\", StringComparison.Ordinal).Replace("%", @"\%", StringComparison.Ordinal).Replace("_", @"\_", StringComparison.Ordinal);
}
