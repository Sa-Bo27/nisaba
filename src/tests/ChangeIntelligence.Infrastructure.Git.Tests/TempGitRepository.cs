using System.Diagnostics;

namespace ChangeIntelligence.Infrastructure.Git.Tests;

/// <summary>
/// Dépôt Git jetable créé dans le dossier temporaire. Contrairement à l'agent, ce helper
/// a le droit d'écrire (init, commit, checkout…) pour préparer les scénarios de test.
/// </summary>
public sealed class TempGitRepository : IDisposable
{
    private readonly string _emptyGlobalConfig;

    private TempGitRepository(string path)
    {
        Path = path;
        _emptyGlobalConfig = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ci-gitconfig-{Guid.NewGuid():N}");
        File.WriteAllText(_emptyGlobalConfig, string.Empty);
    }

    public string Path { get; }

    public static TempGitRepository Create(string? folderName = null) =>
        CreateAt(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ci-tests", folderName ?? Guid.NewGuid().ToString("N")));

    public static TempGitRepository CreateAt(string path)
    {
        Directory.CreateDirectory(path);
        var repo = new TempGitRepository(path);
        repo.Git("init", "-b", "main");
        return repo;
    }

    public string Write(string relativePath, string content)
    {
        var full = System.IO.Path.Combine(Path, relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    public void Commit(string message = "commit")
    {
        Git("add", "-A");
        Git("commit", "-m", message);
    }

    /// <summary>Commit daté (auteur et committer) : simule un historique plus ancien.</summary>
    public void CommitAt(DateTimeOffset when, string message)
    {
        var date = when.ToString("yyyy-MM-dd'T'HH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture);
        _environment = new Dictionary<string, string> { ["GIT_AUTHOR_DATE"] = date, ["GIT_COMMITTER_DATE"] = date };
        try
        {
            Commit(message);
        }
        finally
        {
            _environment = null;
        }
    }

    public string Head() => Git("rev-parse", "HEAD").Trim();

    public string Git(params string[] arguments) => GitAllowingFailure(arguments).ExitCode == 0
        ? _lastOutput
        : throw new InvalidOperationException($"git {string.Join(' ', arguments)} a échoué : {_lastError}");

    public (int ExitCode, string Output) GitAllowingFailure(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = Path,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in new[] { "-c", "user.name=Test", "-c", "user.email=test@example.com", "-c", "commit.gpgsign=false" }.Concat(arguments))
        {
            startInfo.ArgumentList.Add(argument);
        }

        // Isole les tests de la configuration Git de la machine.
        startInfo.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        startInfo.Environment["GIT_CONFIG_GLOBAL"] = _emptyGlobalConfig;
        foreach (var (name, value) in _environment ?? [])
        {
            startInfo.Environment[name] = value;
        }

        using var process = Process.Start(startInfo)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        _lastError = process.StandardError.ReadToEnd();
        process.WaitForExit();
        _lastOutput = stdout.Result;
        return (process.ExitCode, _lastOutput);
    }

    private Dictionary<string, string>? _environment;
    private string _lastOutput = string.Empty;
    private string _lastError = string.Empty;

    public void Dispose()
    {
        File.Delete(_emptyGlobalConfig);
        DeleteDirectory(Path);
    }

    /// <summary>
    /// Supprime un dossier pouvant contenir des dépôts Git. Sous Windows, Git crée les fichiers de
    /// .git/objects en lecture seule et Directory.Delete échoue sur eux : on retire l'attribut avant.
    /// Nettoyage best effort : un échec ne fait pas échouer le test (dossier temporaire).
    /// </summary>
    public static void DeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Le dossier temporaire sera purgé par le système.
        }
    }
}
