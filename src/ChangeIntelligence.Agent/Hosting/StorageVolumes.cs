using ChangeIntelligence.Application.Reporting;

namespace ChangeIntelligence.Agent.Hosting;

/// <summary>Taille de la base et des logs de l'agent, pour le rapport d'historique.</summary>
public static class StorageVolumes
{
    public static VolumeInfo Measure(AgentPaths paths)
    {
        var logs = Directory.Exists(paths.LogsDirectory) ? new DirectoryInfo(paths.LogsDirectory).GetFiles("*.log") : [];
        return new VolumeInfo(
            SizeOf(paths.DatabaseFile) + SizeOf(paths.DatabaseFile + "-wal"),
            logs.Sum(f => f.Length),
            logs.Length,
            LastResourceLine(logs));
    }

    /// <summary>Dernière ligne « Ressources » écrite par l'agent (mémoire, CPU, durée de cycle).</summary>
    private static string? LastResourceLine(FileInfo[] logs)
    {
        foreach (var log in logs.OrderByDescending(f => f.Name, StringComparer.Ordinal))
        {
            try
            {
                // L'agent peut être en train d'écrire dans ce fichier.
                using var stream = new FileStream(log.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                string? last = null;
                while (reader.ReadLine() is { } line)
                {
                    var index = line.IndexOf("Ressources :", StringComparison.Ordinal);
                    if (index >= 0)
                    {
                        last = line[..Math.Min(19, line.Length)] + "  " + line[(index + "Ressources : ".Length)..];
                    }
                }

                if (last is not null)
                {
                    return last;
                }
            }
            catch (IOException)
            {
                // Fichier en cours de rotation : on passe au précédent.
            }
        }

        return null;
    }

    private static long SizeOf(string path) => File.Exists(path) ? new FileInfo(path).Length : 0;
}
