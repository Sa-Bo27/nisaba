using System.Text.Json;
using ChangeIntelligence.Application.Digests;
using ChangeIntelligence.Application.Ports;

namespace ChangeIntelligence.Infrastructure.Persistence;

/// <summary>Jobs de génération des rapports, pour les reprendre après un redémarrage de l'agent.</summary>
public sealed partial class SqliteChangeStore : IDigestJobStore
{
    public async Task SaveJobAsync(DigestJobRecord job, CancellationToken cancellationToken)
    {
        var active = job.State is DigestJobState.Queued or DigestJobState.Running;
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO DigestJob (Id, CreatedAtUtc, State, RepositoryIdsJson, PreviewJson, StepsJson, StartedAtUtc, FinishedAtUtc, DigestId, Error)
            VALUES ($id, $created, $state, $repositories, $preview, $steps, $started, $finished, $digest, $error)
            ON CONFLICT (Id) DO UPDATE SET
                State = excluded.State,
                PreviewJson = excluded.PreviewJson,
                StepsJson = excluded.StepsJson,
                StartedAtUtc = excluded.StartedAtUtc,
                FinishedAtUtc = excluded.FinishedAtUtc,
                DigestId = excluded.DigestId,
                Error = excluded.Error;
            """;
        command.Parameters.AddWithValue("$id", job.Id);
        command.Parameters.AddWithValue("$created", FormatDate(job.CreatedAtUtc));
        command.Parameters.AddWithValue("$state", job.State.ToString());
        command.Parameters.AddWithValue("$repositories", JsonSerializer.Serialize(job.RepositoryIds));
        // Les textes envoyés au modèle ne restent sur disque que le temps du job.
        command.Parameters.AddWithValue("$preview", active && job.Preview is not null ? JsonSerializer.Serialize(job.Preview, RiskJsonOptions) : DBNull.Value);
        command.Parameters.AddWithValue("$steps", JsonSerializer.Serialize(job.Steps, RiskJsonOptions));
        command.Parameters.AddWithValue("$started", job.StartedAtUtc is { } started ? FormatDate(started) : DBNull.Value);
        command.Parameters.AddWithValue("$finished", job.FinishedAtUtc is { } finished ? FormatDate(finished) : DBNull.Value);
        command.Parameters.AddWithValue("$digest", (object?)job.DigestId ?? DBNull.Value);
        command.Parameters.AddWithValue("$error", (object?)job.Error ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DigestJobRecord>> LoadJobsAsync(DateTimeOffset finishedSinceUtc, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, CreatedAtUtc, State, RepositoryIdsJson, PreviewJson, StepsJson, StartedAtUtc, FinishedAtUtc, DigestId, Error
            FROM DigestJob
            WHERE FinishedAtUtc IS NULL OR FinishedAtUtc >= $since
            ORDER BY CreatedAtUtc;
            """;
        command.Parameters.AddWithValue("$since", FormatDate(finishedSinceUtc));

        var jobs = new List<DigestJobRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            DigestPreview? preview = null;
            if (!reader.IsDBNull(4))
            {
                try
                {
                    preview = JsonSerializer.Deserialize<DigestPreview>(reader.GetString(4), RiskJsonOptions);
                }
                catch (JsonException)
                {
                    // Aperçu illisible (version précédente) : le job ne peut pas être repris.
                }
            }

            jobs.Add(new DigestJobRecord(
                reader.GetString(0),
                ParseDate(reader.GetString(1)),
                Enum.Parse<DigestJobState>(reader.GetString(2)),
                JsonSerializer.Deserialize<List<long>>(reader.GetString(3)) ?? [],
                preview,
                JsonSerializer.Deserialize<List<DigestJobStep>>(reader.GetString(5), RiskJsonOptions) ?? [],
                reader.IsDBNull(6) ? null : ParseDate(reader.GetString(6)),
                reader.IsDBNull(7) ? null : ParseDate(reader.GetString(7)),
                reader.IsDBNull(8) ? null : reader.GetInt64(8),
                reader.IsDBNull(9) ? null : reader.GetString(9)));
        }

        return jobs;
    }

    public async Task<int> PruneJobsAsync(DateTimeOffset finishedBeforeUtc, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM DigestJob WHERE FinishedAtUtc IS NOT NULL AND FinishedAtUtc < $limit;";
        command.Parameters.AddWithValue("$limit", FormatDate(finishedBeforeUtc));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
