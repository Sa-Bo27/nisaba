using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace ChangeIntelligence.Infrastructure.Persistence;

/// <summary>Une sauvegarde de la base : schéma qu'elle contient et date de création (UTC, tirée du nom).</summary>
public sealed record DatabaseBackup(string Path, int SchemaVersion, DateTimeOffset CreatedAtUtc);

/// <summary>Résultat de la vérification d'une sauvegarde avant restauration.</summary>
public sealed record BackupCheck(bool IsValid, int SchemaVersion, string? Problem);

/// <summary>
/// Sauvegardes de la base avant migration (D31). Avant de monter le schéma, la base est copiée avec
/// <c>VACUUM INTO</c> (copie cohérente, compacte, sans arrêter les lecteurs) dans <c>data/backups</c>.
/// C'est ce qui permet le retour à la version précédente de l'agent, qui refuse une base plus récente que lui.
/// </summary>
public static partial class DatabaseBackups
{
    /// <summary>Sauvegardes gardées : les plus récentes. Une par mise à jour qui change le schéma.</summary>
    public const int Kept = 3;

    private const string TimestampFormat = "yyyyMMdd'T'HHmmss'Z'";

    public static string DirectoryFor(string databasePath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(databasePath))!, "backups");

    /// <summary>Copie la base ouverte sur <paramref name="connection"/> ; renvoie le chemin de la sauvegarde.</summary>
    internal static async Task<string> CreateAsync(
        SqliteConnection connection, string directory, int schemaVersion, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, FileName(schemaVersion, nowUtc));
        for (var i = 1; File.Exists(path); i++)
        {
            // Deux migrations dans la même seconde (tests) : nom suivant, jamais d'écrasement.
            path = Path.Combine(directory, FileName(schemaVersion, nowUtc.AddSeconds(i)));
        }

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "VACUUM INTO $path;";
            command.Parameters.AddWithValue("$path", path);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        Prune(directory);
        return path;
    }

    /// <summary>
    /// Copie cohérente de la base vers <paramref name="destination"/> (commande <c>--backup</c>), possible pendant que
    /// l'agent tourne : <c>VACUUM INTO</c> lit la base dans une transaction, journal WAL compris. Une simple copie du
    /// fichier, elle, manquerait les écritures encore dans le journal.
    /// </summary>
    /// <exception cref="InvalidOperationException">Pas de base, destination existante ou copie invalide.</exception>
    public static async Task CopyAsync(string databasePath, string destination, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(databasePath))
        {
            throw new InvalidOperationException($"Aucune base à sauvegarder ({databasePath}) : l'agent n'a pas encore tourné.");
        }

        if (File.Exists(destination))
        {
            throw new InvalidOperationException($"{destination} existe déjà : choisir un autre nom (rien n'est écrasé).");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
        var connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString();
        try
        {
            await using var connection = new SqliteConnection(connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "VACUUM INTO $path;";
            command.Parameters.AddWithValue("$path", destination);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            throw new InvalidOperationException($"copie de la base impossible ({ex.Message})", ex);
        }

        var check = await CheckAsync(destination, cancellationToken).ConfigureAwait(false);
        if (!check.IsValid)
        {
            File.Delete(destination);
            throw new InvalidOperationException($"Copie invalide ({check.Problem}) : supprimée.");
        }
    }

    /// <summary>Sauvegardes présentes, de la plus récente à la plus ancienne. Un fichier au nom inattendu est ignoré.</summary>
    public static IReadOnlyList<DatabaseBackup> List(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        var backups = new List<DatabaseBackup>();
        foreach (var file in Directory.EnumerateFiles(directory, "changes-v*.db"))
        {
            var match = BackupName().Match(Path.GetFileName(file));
            if (match.Success && DateTimeOffset.TryParseExact(
                match.Groups["at"].Value, TimestampFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at))
            {
                backups.Add(new DatabaseBackup(file, int.Parse(match.Groups["version"].Value, CultureInfo.InvariantCulture), at));
            }
        }

        return [.. backups.OrderByDescending(b => b.CreatedAtUtc)];
    }

    /// <summary>Vérifie qu'un fichier est une base Nisaba intacte, d'un schéma que cet agent sait lire.</summary>
    public static async Task<BackupCheck> CheckAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path))
        {
            return new BackupCheck(false, 0, "fichier introuvable");
        }

        try
        {
            var connectionString = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
            await using var connection = new SqliteConnection(connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();

            command.CommandText = "PRAGMA integrity_check;";
            var integrity = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            if (!string.Equals(integrity, "ok", StringComparison.Ordinal))
            {
                return new BackupCheck(false, 0, $"base endommagée ({integrity})");
            }

            command.CommandText = "PRAGMA user_version;";
            var version = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('Repository', 'ChangeEvent', 'AgentRun');";
            var tables = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);

            if (version < 1 || tables != 3)
            {
                return new BackupCheck(false, version, "pas une base Nisaba");
            }

            return version > SchemaMigrator.LatestVersion
                ? new BackupCheck(false, version, $"schéma v{version}, plus récent que cet agent (v{SchemaMigrator.LatestVersion})")
                : new BackupCheck(true, version, null);
        }
        catch (SqliteException ex)
        {
            return new BackupCheck(false, 0, $"illisible ({ex.Message})");
        }
    }

    /// <summary>
    /// Remplace la base par une sauvegarde vérifiée. L'agent doit être arrêté (verrou d'instance tenu par l'appelant).
    /// La base remplacée n'est pas supprimée : elle est renommée <c>changes-replaced-…</c>, avec son journal WAL.
    /// </summary>
    /// <returns>Chemin de la base mise de côté, ou null s'il n'y en avait pas.</returns>
    /// <exception cref="InvalidOperationException">Sauvegarde invalide : rien n'est modifié.</exception>
    public static async Task<string?> RestoreAsync(string databasePath, string backupPath, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        var check = await CheckAsync(backupPath, cancellationToken).ConfigureAwait(false);
        if (!check.IsValid)
        {
            throw new InvalidOperationException($"Sauvegarde refusée : {check.Problem}. La base actuelle n'a pas été modifiée.");
        }

        SqliteConnection.ClearAllPools();
        string? replaced = null;
        if (File.Exists(databasePath))
        {
            replaced = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(databasePath))!, $"changes-replaced-{nowUtc.UtcDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture)}.db");
            File.Move(databasePath, replaced);
            foreach (var suffix in new[] { "-wal", "-shm" })
            {
                if (File.Exists(databasePath + suffix))
                {
                    File.Move(databasePath + suffix, replaced + suffix);
                }
            }
        }

        File.Copy(backupPath, databasePath);
        return replaced;
    }

    private static void Prune(string directory)
    {
        foreach (var old in List(directory).Skip(Kept))
        {
            try
            {
                File.Delete(old.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Fichier ouvert par un autre programme (antivirus, copie) : supprimé à la prochaine migration.
            }
        }
    }

    private static string FileName(int schemaVersion, DateTimeOffset at) =>
        $"changes-v{schemaVersion}-{at.UtcDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture)}.db";

    [GeneratedRegex(@"^changes-v(?<version>\d{1,4})-(?<at>\d{8}T\d{6}Z)\.db$")]
    private static partial Regex BackupName();
}
