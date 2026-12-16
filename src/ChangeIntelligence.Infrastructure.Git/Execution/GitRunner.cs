using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace ChangeIntelligence.Infrastructure.Git.Execution;

/// <summary>Exécute une <see cref="GitCommand"/> de la liste blanche, avec timeout et annulation.</summary>
public sealed class GitRunner(string gitExecutable, TimeSpan timeout)
{
    // Options globales placées avant chaque commande :
    // --no-optional-locks évite que « git status » réécrive l'index (verrou index.lock) ;
    // core.fsmonitor=false empêche le lancement d'un démon de surveillance (programme que le dépôt pourrait choisir) ;
    // protocol.allow=never interdit toute connexion à un serveur, y compris le téléchargement à la demande d'un
    // objet manquant (clone partiel), qui lancerait core.sshCommand.
    private static readonly string[] GlobalArguments = ["--no-optional-locks", "-c", "core.fsmonitor=false", "-c", "protocol.allow=never"];

    public string GitExecutable { get; } = gitExecutable;

    public TimeSpan Timeout { get; } = timeout;

    /// <exception cref="GitExecutionException">Git introuvable ou timeout dépassé.</exception>
    /// <exception cref="OperationCanceledException">Annulation demandée par l'appelant.</exception>
    public async Task<GitCommandResult> RunAsync(GitCommand command, string? workingDirectory, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(GitExecutable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        if (workingDirectory is not null)
        {
            startInfo.WorkingDirectory = workingDirectory;
        }

        foreach (var argument in GlobalArguments.Concat(command.Arguments))
        {
            startInfo.ArgumentList.Add(argument);
        }

        // Jamais d'invite interactive (identifiants, éditeur, pager).
        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
        startInfo.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        startInfo.Environment["GIT_PAGER"] = "cat";
        // Même protection que protocol.allow=never, pour les versions récentes de Git qui la connaissent.
        startInfo.Environment["GIT_NO_LAZY_FETCH"] = "1";
        // Chemins passés après « -- » lus tels quels : ni jokers ni pathspecs magiques.
        startInfo.Environment["GIT_LITERAL_PATHSPECS"] = "1";
        // Messages en anglais quelle que soit la langue du poste : ils restent reconnaissables.
        startInfo.Environment["LC_ALL"] = "C";
        startInfo.Environment["LANGUAGE"] = "C";

        using var process = new Process { StartInfo = startInfo };
        var stopwatch = Stopwatch.StartNew();

        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            throw new GitExecutionException($"Impossible de lancer « {GitExecutable} » : {ex.Message}", ex);
        }

        process.StandardInput.Close();

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(Timeout);

        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(timeoutSource.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeoutSource.Token);
            await process.WaitForExitAsync(timeoutSource.Token).ConfigureAwait(false);

            return new GitCommandResult(process.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false), stopwatch.Elapsed);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            cancellationToken.ThrowIfCancellationRequested();
            throw new GitExecutionException($"{command} : délai de {Timeout.TotalSeconds:0.#} s dépassé.", timedOut: true);
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Le processus s'est terminé entre-temps.
        }
    }
}
