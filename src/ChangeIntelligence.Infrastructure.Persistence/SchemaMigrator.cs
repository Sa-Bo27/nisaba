using System.Reflection;
using Microsoft.Data.Sqlite;

namespace ChangeIntelligence.Infrastructure.Persistence;

/// <summary>
/// Migrations versionnées par <c>PRAGMA user_version</c> : chaque script embarqué
/// <c>NNN_nom.sql</c> est appliqué une seule fois, dans sa propre transaction.
/// </summary>
internal static class SchemaMigrator
{
    private static readonly IReadOnlyList<(int Version, string Name)> Migrations = Discover();

    public static int LatestVersion => Migrations.Count == 0 ? 0 : Migrations[^1].Version;

    /// <param name="backupDirectory">
    /// Dossier des sauvegardes : une base existante est copiée avant d'être mise à niveau (D31) ;
    /// si la copie échoue, aucune migration n'est appliquée. null : pas de sauvegarde.
    /// </param>
    /// <returns>Chemin de la sauvegarde créée, ou null si aucune migration n'était nécessaire.</returns>
    public static async Task<string?> MigrateAsync(SqliteConnection connection, string? backupDirectory, CancellationToken cancellationToken)
    {
        var current = await GetVersionAsync(connection, cancellationToken).ConfigureAwait(false);
        if (current > LatestVersion)
        {
            throw new InvalidOperationException(
                $"La base est en version {current}, plus récente que cet agent (version {LatestVersion}) : elle a été mise à niveau par " +
                "une version plus récente de Nisaba. Réinstaller cette version, ou restaurer une sauvegarde de " +
                $"{DatabaseBackups.DirectoryFor(connection.DataSource)} avec --restore-backup (voir le guide, « Retour arrière »).");
        }

        string? backup = null;
        if (current > 0 && current < LatestVersion && backupDirectory is not null)
        {
            try
            {
                backup = await DatabaseBackups.CreateAsync(connection, backupDirectory, current, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException(
                    $"Sauvegarde de la base avant mise à niveau impossible ({ex.Message}). La base n'a pas été modifiée : " +
                    "libérer de la place sur le disque, puis relancer l'agent.", ex);
            }
        }

        foreach (var (version, name) in Migrations.Where(m => m.Version > current))
        {
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            await using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = ReadScript(name) + $"\nPRAGMA user_version = {version};";
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return backup;
    }

    public static async Task<int> GetVersionAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    private static List<(int Version, string Name)> Discover()
    {
        const string prefix = "Migrations.";
        var migrations = typeof(SchemaMigrator).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.Ordinal))
            .Select(n => (Version: int.Parse(n.AsSpan(prefix.Length, 3), provider: null), Name: n))
            .OrderBy(m => m.Version)
            .ToList();

        for (var i = 0; i < migrations.Count; i++)
        {
            if (migrations[i].Version != i + 1)
            {
                throw new InvalidOperationException($"Migrations non contiguës : {migrations[i].Name} devrait être la version {i + 1}.");
            }
        }

        return migrations;
    }

    private static string ReadScript(string resourceName)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Migration introuvable : {resourceName}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
