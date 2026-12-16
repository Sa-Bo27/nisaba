using System.Runtime.InteropServices;

namespace ChangeIntelligence.Agent.Platform;

/// <summary>
/// Sous Windows, l'exécutable publié est une application sans console (WinExe) pour qu'aucune
/// fenêtre n'apparaisse à la connexion. Pour <c>--diagnostics</c> lancé depuis un terminal,
/// on se rattache à la console du terminal parent afin d'y écrire.
/// </summary>
public static partial class WindowsConsole
{
    private const int AttachParentProcess = -1;

    public static void AttachToParentConsole()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // Sortie redirigée (tube, fichier : scripts d'installation) : écrire là, en UTF-8 sans BOM, et surtout pas
        // dans la console du terminal, où le script ne pourrait pas la lire.
        if (Console.IsOutputRedirected)
        {
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false)) { AutoFlush = true });
            return;
        }

        if (!AttachConsole(AttachParentProcess))
        {
            return; // Lancé sans terminal (double-clic, démarrage à la connexion) : rien à afficher.
        }

        Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
        Console.SetError(new StreamWriter(Console.OpenStandardError()) { AutoFlush = true });
        Console.WriteLine();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(int processId);
}
