namespace ChangeIntelligence.Infrastructure.Git.Tests;

/// <summary>
/// Faux exécutable Git pour simuler une commande lente, sous Windows (.cmd) comme ailleurs (.sh).
/// Il dort quand le dossier courant contient <c>slowWhenPathContains</c>, sinon il délègue au vrai git.
/// </summary>
public sealed class FakeGit : IDisposable
{
    private FakeGit(string path) => Path = path;

    public string Path { get; }

    /// <summary>Toujours lent : n'appelle jamais le vrai git.</summary>
    public static FakeGit AlwaysSlow(int seconds = 30) => Create(null, seconds);

    /// <summary>Lent uniquement pour les dépôts dont le chemin contient le marqueur.</summary>
    public static FakeGit SlowFor(string marker, int seconds = 30) => Create(marker, seconds);

    private static FakeGit Create(string? marker, int seconds)
    {
        var basePath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"fake-git-{Guid.NewGuid():N}");

        if (OperatingSystem.IsWindows())
        {
            // ping sert de « sleep » : timeout.exe échoue quand l'entrée standard est redirigée.
            var sleep = $"ping -n {seconds + 1} 127.0.0.1 >nul";
            var body = marker is null
                ? $"{sleep}\r\nexit /b 1\r\n"
                : $"echo \"%CD%\" | findstr /i /c:\"{marker}\" >nul && ({sleep} & exit /b 1)\r\ngit %*\r\n";
            File.WriteAllText(basePath + ".cmd", "@echo off\r\n" + body);
            return new FakeGit(basePath + ".cmd");
        }

        var script = marker is null
            ? $"#!/bin/sh\nsleep {seconds}\nexit 1\n"
            : $"#!/bin/sh\ncase \"$PWD\" in *{marker}*) sleep {seconds}; exit 1;; esac\nexec git \"$@\"\n";
        File.WriteAllText(basePath + ".sh", script);
        File.SetUnixFileMode(basePath + ".sh", UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new FakeGit(basePath + ".sh");
    }

    public void Dispose()
    {
        try
        {
            File.Delete(Path);
        }
        catch (IOException)
        {
            // Encore utilisé par un processus en cours d'arrêt : nettoyé par le système.
        }
    }
}
