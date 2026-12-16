using System.Diagnostics;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Common;

namespace ChangeIntelligence.Agent.Platform;

/// <summary>
/// Ouvre un brouillon d'email avec l'application associée aux fichiers .eml (Outlook sous Windows).
/// N'ouvre que des fichiers .eml du dossier outbox de l'agent, jamais un chemin venant d'une requête.
/// </summary>
public sealed class FileLauncher(string outboxDirectory) : IFileLauncher
{
    public bool Open(string path)
    {
        var full = Path.GetFullPath(path);
        if (!PathUtilities.IsSameOrUnder(full, Path.GetFullPath(outboxDirectory))
            || !full.EndsWith(".eml", StringComparison.OrdinalIgnoreCase)
            || !File.Exists(full))
        {
            return false;
        }

        try
        {
            var startInfo = OperatingSystem.IsWindows()
                ? new ProcessStartInfo(full) { UseShellExecute = true }
                : new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { ArgumentList = { full }, UseShellExecute = false };
            using var process = Process.Start(startInfo);
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}
