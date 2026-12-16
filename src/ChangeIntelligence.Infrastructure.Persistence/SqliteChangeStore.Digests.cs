using System.Text.Json;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Digests;
using Microsoft.Data.Sqlite;

namespace ChangeIntelligence.Infrastructure.Persistence;

/// <summary>Rapports d'activité (V0.5) : activité sur une période, brouillons, adresses mémorisées.</summary>
public sealed partial class SqliteChangeStore : IActivityHistory, IDigestStore
{
    /// <summary>Au-delà, une période contient plus d'événements qu'un rapport ne peut en résumer.</summary>
    private const int MaxActivityEvents = 5_000;

    public async Task<IReadOnlyList<RepositoryEvents>> GetActivityAsync(IReadOnlyList<long> repositoryIds, DigestPeriod period, CancellationToken cancellationToken)
    {
        var result = new List<RepositoryEvents>();
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        foreach (var id in repositoryIds.Distinct())
        {
            await using var repository = connection.CreateCommand();
            repository.CommandText = "SELECT DisplayName, Path FROM Repository WHERE Id = $id;";
            repository.Parameters.AddWithValue("$id", id);
            string name, path;
            await using (var reader = await repository.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    continue;
                }

                (name, path) = (reader.GetString(0), reader.GetString(1));
            }

            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT DetectedAtUtc, Type, Summary, BeforeValue, AfterValue, CommitsJson, RiskJson
                FROM ChangeEvent
                WHERE RepositoryId = $id AND DetectedAtUtc >= $from AND DetectedAtUtc < $to AND Type IN ('NewCommit', 'BranchChanged')
                ORDER BY DetectedAtUtc, Id
                LIMIT $limit;
                """;
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$from", FormatDate(period.FromUtc));
            command.Parameters.AddWithValue("$to", FormatDate(period.ToUtc));
            command.Parameters.AddWithValue("$limit", MaxActivityEvents);

            var events = new List<ChangeEvent>();
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    events.Add(new ChangeEvent(
                        path,
                        ParseDate(reader.GetString(0)),
                        Enum.Parse<EventType>(reader.GetString(1)),
                        reader.GetString(2),
                        reader.IsDBNull(3) ? null : reader.GetString(3),
                        reader.IsDBNull(4) ? null : reader.GetString(4),
                        Commits: DeserializeCommits(reader, 5),
                        Risk: DeserializeRisk(reader, 6)));
                }
            }

            result.Add(new RepositoryEvents(id, name, path, events));
        }

        return result;
    }

    public async Task<long> SaveDigestAsync(DigestRecord digest, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        long id;
        await using (var insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO Digest (CreatedAtUtc, FromUtc, ToUtc, RepositoryIdsJson, Language, Model, IncludedCode, PromptHash, PromptBytes,
                                    Status, DraftJson, Error, DurationMs, EditedAtUtc, ExportedAtUtc, RecipientCount)
                VALUES ($created, $from, $to, $repositories, $language, $model, $code, $hash, $bytes, $status, $draft, $error, $duration, $edited, $exported, $recipients)
                RETURNING Id;
                """;
            insert.Parameters.AddWithValue("$created", FormatDate(digest.CreatedAtUtc));
            insert.Parameters.AddWithValue("$from", FormatDate(digest.Period.FromUtc));
            insert.Parameters.AddWithValue("$to", FormatDate(digest.Period.ToUtc));
            insert.Parameters.AddWithValue("$repositories", JsonSerializer.Serialize(digest.RepositoryIds));
            insert.Parameters.AddWithValue("$language", digest.Language.ToString());
            insert.Parameters.AddWithValue("$model", digest.Model);
            insert.Parameters.AddWithValue("$code", digest.IncludedCode);
            insert.Parameters.AddWithValue("$hash", digest.PromptHash);
            insert.Parameters.AddWithValue("$bytes", digest.PromptBytes);
            insert.Parameters.AddWithValue("$status", digest.Status.ToString());
            insert.Parameters.AddWithValue("$draft", (object?)SerializeDraft(digest.Draft) ?? DBNull.Value);
            insert.Parameters.AddWithValue("$error", (object?)digest.Error ?? DBNull.Value);
            insert.Parameters.AddWithValue("$duration", digest.DurationMs);
            insert.Parameters.AddWithValue("$edited", digest.EditedAtUtc is { } edited ? FormatDate(edited) : DBNull.Value);
            insert.Parameters.AddWithValue("$exported", digest.ExportedAtUtc is { } exported ? FormatDate(exported) : DBNull.Value);
            insert.Parameters.AddWithValue("$recipients", digest.RecipientCount);
            id = (long)(await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        foreach (var step in digest.Steps ?? [])
        {
            await using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO DigestStep (DigestId, RepositoryId, Role, State, DurationMs, Error)
                VALUES ($digest, $repository, $role, $state, $duration, $error);
                """;
            insert.Parameters.AddWithValue("$digest", id);
            insert.Parameters.AddWithValue("$repository", (object?)step.RepositoryId ?? DBNull.Value);
            insert.Parameters.AddWithValue("$role", step.Role);
            insert.Parameters.AddWithValue("$state", step.State.ToString());
            insert.Parameters.AddWithValue("$duration", step.DurationMs);
            insert.Parameters.AddWithValue("$error", (object?)step.Error ?? DBNull.Value);
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return id;
    }

    public async Task<DigestRecord?> GetDigestAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, CreatedAtUtc, FromUtc, ToUtc, RepositoryIdsJson, Language, Model, IncludedCode, PromptHash, PromptBytes,
                   Status, DraftJson, Error, DurationMs, EditedAtUtc, ExportedAtUtc, RecipientCount
            FROM Digest WHERE Id = $id;
            """;
        command.Parameters.AddWithValue("$id", id);

        DigestRecord digest;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            digest = new DigestRecord(
                reader.GetInt64(0),
                ParseDate(reader.GetString(1)),
                new DigestPeriod(ParseDate(reader.GetString(2)), ParseDate(reader.GetString(3))),
                JsonSerializer.Deserialize<List<long>>(reader.GetString(4)) ?? [],
                Enum.Parse<DigestLanguage>(reader.GetString(5)),
                reader.GetString(6),
                reader.GetInt64(7) == 1,
                reader.GetString(8),
                reader.GetInt32(9),
                Enum.Parse<DigestStatus>(reader.GetString(10)),
                reader.IsDBNull(11) ? null : JsonSerializer.Deserialize<DigestDraft>(reader.GetString(11), RiskJsonOptions),
                reader.IsDBNull(12) ? null : reader.GetString(12),
                reader.GetInt64(13),
                reader.IsDBNull(14) ? null : ParseDate(reader.GetString(14)),
                reader.IsDBNull(15) ? null : ParseDate(reader.GetString(15)),
                reader.GetInt32(16));
        }

        await using var steps = connection.CreateCommand();
        steps.CommandText = "SELECT RepositoryId, Role, State, DurationMs, Error FROM DigestStep WHERE DigestId = $id ORDER BY Id;";
        steps.Parameters.AddWithValue("$id", id);
        var list = new List<DigestStepRecord>();
        await using (var reader = await steps.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                list.Add(new DigestStepRecord(
                    reader.IsDBNull(0) ? null : reader.GetInt64(0),
                    reader.GetString(1),
                    Enum.Parse<DigestStepState>(reader.GetString(2)),
                    reader.GetInt64(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4)));
            }
        }

        return digest with { Steps = list };
    }

    public async Task<IReadOnlyList<DigestListItem>> GetDigestsAsync(int limit, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT d.Id, d.CreatedAtUtc, d.FromUtc, d.ToUtc, d.Status, json_extract(d.DraftJson, '$.subject'), d.IncludedCode, d.ExportedAtUtc, d.RecipientCount,
                   (SELECT json_group_array(r.DisplayName) FROM json_each(d.RepositoryIdsJson) j JOIN Repository r ON r.Id = j.value)
            FROM Digest d
            ORDER BY d.Id DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, MaxPageSize));

        var items = new List<DigestListItem>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new DigestListItem(
                reader.GetInt64(0),
                ParseDate(reader.GetString(1)),
                new DigestPeriod(ParseDate(reader.GetString(2)), ParseDate(reader.GetString(3))),
                reader.IsDBNull(9) ? [] : JsonSerializer.Deserialize<List<string>>(reader.GetString(9)) ?? [],
                Enum.Parse<DigestStatus>(reader.GetString(4)),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.GetInt64(6) == 1,
                reader.IsDBNull(7) ? null : ParseDate(reader.GetString(7)),
                reader.GetInt32(8)));
        }

        return items;
    }

    public async Task<bool> UpdateDraftAsync(long id, DigestDraft draft, DateTimeOffset editedAtUtc, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Digest SET DraftJson = $draft, EditedAtUtc = $edited WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$draft", SerializeDraft(draft));
        command.Parameters.AddWithValue("$edited", FormatDate(editedAtUtc));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> MarkExportedAsync(long id, DateTimeOffset exportedAtUtc, int recipientCount, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Digest SET Status = $status, ExportedAtUtc = $exported, RecipientCount = $count WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$status", nameof(DigestStatus.Exported));
        command.Parameters.AddWithValue("$exported", FormatDate(exportedAtUtc));
        command.Parameters.AddWithValue("$count", recipientCount);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> DeleteDigestAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Digest WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<int> PruneDigestsAsync(DateTimeOffset olderThanUtc, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Digest WHERE CreatedAtUtc < $limit;";
        command.Parameters.AddWithValue("$limit", FormatDate(olderThanUtc));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<RecipientSuggestion>> GetRecipientSuggestionsAsync(IReadOnlyList<long> repositoryIds, int limit, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        // Adresses utilisées pour ces dépôts d'abord, puis les autres, les plus récentes en premier.
        command.CommandText = """
            SELECT r.Id, r.Address, r.LastUsedUtc,
                   EXISTS (SELECT 1 FROM RecipientRepository rr JOIN json_each($repositories) j ON rr.RepositoryId = j.value WHERE rr.RecipientId = r.Id) AS Related
            FROM Recipient r
            ORDER BY Related DESC, r.LastUsedUtc DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$repositories", JsonSerializer.Serialize(repositoryIds));
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 200));

        var suggestions = new List<RecipientSuggestion>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            suggestions.Add(new RecipientSuggestion(reader.GetInt64(0), reader.GetString(1), ParseDate(reader.GetString(2))));
        }

        return suggestions;
    }

    public async Task RememberRecipientsAsync(IEnumerable<string> addresses, IReadOnlyList<long> repositoryIds, DateTimeOffset usedAtUtc, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        foreach (var address in addresses)
        {
            await using var upsert = connection.CreateCommand();
            upsert.Transaction = transaction;
            upsert.CommandText = """
                INSERT INTO Recipient (Address, LastUsedUtc) VALUES ($address, $used)
                ON CONFLICT (Address) DO UPDATE SET LastUsedUtc = excluded.LastUsedUtc
                RETURNING Id;
                """;
            upsert.Parameters.AddWithValue("$address", address);
            upsert.Parameters.AddWithValue("$used", FormatDate(usedAtUtc));
            var recipientId = (long)(await upsert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;

            foreach (var repositoryId in repositoryIds)
            {
                await using var link = connection.CreateCommand();
                link.Transaction = transaction;
                link.CommandText = """
                    INSERT INTO RecipientRepository (RecipientId, RepositoryId, LastUsedUtc)
                    SELECT $recipient, Id, $used FROM Repository WHERE Id = $repository
                    ON CONFLICT (RecipientId, RepositoryId) DO UPDATE SET LastUsedUtc = excluded.LastUsedUtc;
                    """;
                link.Parameters.AddWithValue("$recipient", recipientId);
                link.Parameters.AddWithValue("$repository", repositoryId);
                link.Parameters.AddWithValue("$used", FormatDate(usedAtUtc));
                await link.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> ForgetRecipientAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Recipient WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    private static string? SerializeDraft(DigestDraft? draft) =>
        draft is null ? null : JsonSerializer.Serialize(draft, RiskJsonOptions);
}
