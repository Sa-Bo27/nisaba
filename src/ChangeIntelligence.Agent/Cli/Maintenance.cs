using ChangeIntelligence.Agent.Hosting;
using ChangeIntelligence.Agent.Platform;
using ChangeIntelligence.Agent.Web;
using ChangeIntelligence.Infrastructure.Persistence;

namespace ChangeIntelligence.Agent.Cli;

/// <summary>
/// Commandes de mise à jour et de retour arrière (D31) : <c>--version</c>, <c>--list-backups</c>,
/// <c>--backup &lt;fichier&gt;</c>, <c>--restore-backup &lt;fichier|latest&gt;</c>. Utilisées par les scripts d'installation et à la main.
/// </summary>
public static class Maintenance
{
    /// <summary>Code de sortie : sauvegarde absente, invalide, ou sauvegarde / restauration impossible.</summary>
    public const int RestoreFailed = 6;

    /// <summary>
    /// Première ligne stable, lue par les scripts : « Nisaba X.Y.Z ». Puis le build complet et
    /// la version de schéma de base que cet agent crée (le retour arrière en dépend).
    /// </summary>
    public static int WriteVersion(TextWriter output)
    {
        output.WriteLine($"Nisaba {AgentWorker.SessionVersion(LocalWebApi.Version)}");
        output.WriteLine($"Build : {LocalWebApi.Version}");
        output.WriteLine($"Schéma de base : v{SqliteChangeStore.LatestSchemaVersion}");
        return 0;
    }

    public static int ListBackups(AgentPaths paths, TextWriter output)
    {
        var directory = DatabaseBackups.DirectoryFor(paths.DatabaseFile);
        var backups = DatabaseBackups.List(directory);
        if (backups.Count == 0)
        {
            output.WriteLine($"Aucune sauvegarde dans {directory}.");
            output.WriteLine("Une sauvegarde est créée automatiquement avant chaque mise à niveau du schéma de la base.");
            return 0;
        }

        output.WriteLine($"Sauvegardes ({directory}), de la plus récente à la plus ancienne :");
        foreach (var backup in backups)
        {
            output.WriteLine($"  {Path.GetFileName(backup.Path)}  schéma v{backup.SchemaVersion}, {backup.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}, " +
                $"{new FileInfo(backup.Path).Length / 1024.0 / 1024.0:0.0} Mo");
        }

        return 0;
    }

    /// <summary>Sauvegarde manuelle de la base vers un fichier choisi ; possible pendant que l'agent tourne.</summary>
    public static async Task<int> BackupAsync(AgentPaths paths, string destination, TextWriter output, CancellationToken cancellationToken = default)
    {
        var target = Path.GetFullPath(destination);
        try
        {
            await DatabaseBackups.CopyAsync(paths.DatabaseFile, target, cancellationToken).ConfigureAwait(false);
            output.WriteLine($"Base sauvegardée dans {target} ({new FileInfo(target).Length / 1024.0 / 1024.0:0.0} Mo).");
            return 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            output.WriteLine($"Sauvegarde impossible : {ex.Message}");
            return RestoreFailed;
        }
    }

    /// <param name="source">Chemin d'une sauvegarde, ou « latest » pour la plus récente.</param>
    public static async Task<int> RestoreAsync(AgentPaths paths, string source, TextWriter output, CancellationToken cancellationToken = default)
    {
        // L'agent ne doit pas tourner : il écrirait dans la base pendant qu'on la remplace.
        using var instanceLock = SingleInstanceLock.TryAcquire(paths.LockFile);
        if (instanceLock is null)
        {
            output.WriteLine("L'agent est en cours d'exécution : l'arrêter avant de restaurer une sauvegarde.");
            return 4;
        }

        string backupPath;
        if (string.Equals(source, "latest", StringComparison.OrdinalIgnoreCase))
        {
            var latest = DatabaseBackups.List(DatabaseBackups.DirectoryFor(paths.DatabaseFile)).FirstOrDefault();
            if (latest is null)
            {
                output.WriteLine("Aucune sauvegarde à restaurer.");
                return RestoreFailed;
            }

            backupPath = latest.Path;
        }
        else
        {
            backupPath = Path.GetFullPath(source);
        }

        try
        {
            var replaced = await DatabaseBackups.RestoreAsync(paths.DatabaseFile, backupPath, DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
            output.WriteLine($"Base restaurée depuis {backupPath}.");
            if (replaced is not null)
            {
                output.WriteLine($"Base remplacée conservée : {replaced} (à supprimer une fois la restauration vérifiée).");
            }

            return 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            output.WriteLine(ex.Message);
            return RestoreFailed;
        }
    }
}
