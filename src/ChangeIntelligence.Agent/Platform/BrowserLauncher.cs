using System.Diagnostics;

namespace ChangeIntelligence.Agent.Platform;

/// <summary>Ouvre l'interface dans le navigateur par défaut ou dans un navigateur choisi.</summary>
public static class BrowserLauncher
{
    private sealed record Browser(string Windows, string MacApplication, string Linux);

    private static readonly Dictionary<string, Browser> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        // Windows : nom résolu par le registre « App Paths », comme « Exécuter… ».
        ["chrome"] = new("chrome", "Google Chrome", "google-chrome"),
        ["edge"] = new("msedge", "Microsoft Edge", "microsoft-edge"),
        ["firefox"] = new("firefox", "Firefox", "firefox"),
    };

    public static IEnumerable<string> Names => ["default", .. Browsers.Keys];

    public static bool IsKnown(string? name) =>
        string.IsNullOrEmpty(name) || name.Equals("default", StringComparison.OrdinalIgnoreCase) || Browsers.ContainsKey(name);

    /// <summary>Ouvre <paramref name="url"/> ; si le navigateur demandé est introuvable, repli sur le navigateur par défaut.</summary>
    /// <returns>false si le repli a été nécessaire.</returns>
    public static bool Open(string url, string? browser)
    {
        if (string.IsNullOrEmpty(browser) || !Browsers.TryGetValue(browser, out var target))
        {
            OpenDefault(url);
            return true;
        }

        try
        {
            var startInfo = OperatingSystem.IsWindows()
                ? new ProcessStartInfo(target.Windows) { UseShellExecute = true }
                : OperatingSystem.IsMacOS()
                    ? new ProcessStartInfo("open") { ArgumentList = { "-a", target.MacApplication } }
                    : new ProcessStartInfo(target.Linux);
            startInfo.ArgumentList.Add(url);

            using var process = Process.Start(startInfo);
            // « open -a » rend la main tout de suite ; un code non nul signifie application introuvable.
            if (OperatingSystem.IsMacOS() && process is not null && process.WaitForExit(5000) && process.ExitCode != 0)
            {
                OpenDefault(url);
                return false;
            }

            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            OpenDefault(url);
            return false;
        }
    }

    private static void OpenDefault(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
}
