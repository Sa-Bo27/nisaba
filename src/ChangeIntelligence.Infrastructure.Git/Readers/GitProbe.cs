using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Common;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Infrastructure.Git.Execution;
using ChangeIntelligence.Infrastructure.Git.Parsing;
using ChangeIntelligence.Infrastructure.Git.Security;

namespace ChangeIntelligence.Infrastructure.Git.Readers;

/// <summary>Collecte l'état d'un dépôt (branche, HEAD, statut) sans jamais le modifier.</summary>
/// <param name="trustedRepositories">
/// Dépôts (et dossiers parents) dont les filtres déclarés localement sont acceptés, ex. git-crypt ou
/// <c>git lfs install --local</c>. Les chemins réseau restent refusés partout.
/// </param>
public sealed class GitProbe(GitRunner runner, TimeProvider timeProvider, IEnumerable<string>? trustedRepositories = null) : IRepositoryProbe
{
    /// <summary>
    /// Durée de validité d'une vérification de configuration dont les fichiers n'ont pas changé :
    /// sans cela, chaque cycle coûterait deux commandes Git par dépôt au lieu d'une.
    /// </summary>
    private static readonly TimeSpan ConfigCheckLifetime = TimeSpan.FromMinutes(10);

    private readonly List<string> _trusted = [.. (trustedRepositories ?? []).Select(PathUtilities.Normalize)];
    private readonly ConcurrentDictionary<string, ConfigCheck> _configChecks = new(PathUtilities.Comparer);

    private sealed record ConfigCheck(string Fingerprint, DateTimeOffset CheckedAtUtc);

    public GitProbe(GitRunner runner) : this(runner, TimeProvider.System)
    {
    }

    /// <summary>
    /// <paramref name="repositoryPath"/> doit être la racine de l'arbre de travail (fournie par la découverte) :
    /// les chemins du statut porcelain sont relatifs à cette racine.
    /// Ne lève pas d'exception pour un échec Git : il est rapporté dans le <see cref="ProbeResult"/>.
    /// Seule l'annulation demandée par l'appelant est propagée.
    /// </summary>
    public async Task<ProbeResult> ProbeAsync(string repositoryPath, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            if (!Directory.Exists(repositoryPath))
            {
                return Fail("dossier introuvable ou inaccessible");
            }

            // Avant tout lancement de Git : le dépôt peut venir d'une archive piégée (cf. RepositoryGuard).
            var inspection = RepositoryGuard.Inspect(repositoryPath);
            if (inspection.Problem is { } problem)
            {
                return Fail($"dépôt refusé : {problem}");
            }

            if (await FindUnsafeSettingAsync(repositoryPath, inspection, cancellationToken).ConfigureAwait(false) is { } setting)
            {
                return Fail($"dépôt refusé : {setting}. S'il s'agit de votre propre dépôt, ajoutez son chemin à trustedRepositories dans config.json.");
            }

            var status = await runner.RunAsync(GitCommand.Status, repositoryPath, cancellationToken).ConfigureAwait(false);
            if (!status.Succeeded)
            {
                var message = FirstLine(status.StandardError);
                return Fail(message.Contains("not a git repository", StringComparison.OrdinalIgnoreCase)
                    ? $"pas un dépôt Git ({message})"
                    : $"lecture du statut impossible ({message})");
            }

            var parsed = PorcelainV2Parser.Parse(status.StandardOutput);
            var snapshot = new RepositorySnapshot
            {
                RepositoryPath = repositoryPath,
                CapturedAtUtc = timeProvider.GetUtcNow(),
                Branch = parsed.Branch,
                HeadCommit = parsed.HeadCommit,
                Entries = [.. parsed.Entries.Select(e => e with { Fingerprint = ReadFingerprint(repositoryPath, e) })],
            };

            return ProbeResult.Success(snapshot, stopwatch.Elapsed);
        }
        catch (GitExecutionException ex)
        {
            return ProbeResult.Failure(repositoryPath, ex.Message, stopwatch.Elapsed, ex.TimedOut);
        }
        catch (FormatException ex)
        {
            return Fail(ex.Message);
        }

        ProbeResult Fail(string error) => ProbeResult.Failure(repositoryPath, error, stopwatch.Elapsed);
    }

    /// <summary>
    /// Réglage local refusé (filtre, chemin réseau), d'après la configuration lue par Git. Le résultat favorable
    /// est gardé tant que les fichiers de configuration n'ont pas changé, au plus <see cref="ConfigCheckLifetime"/>.
    /// </summary>
    private async Task<string?> FindUnsafeSettingAsync(string repositoryPath, RepositoryInspection inspection, CancellationToken cancellationToken)
    {
        var fingerprint = Fingerprint(inspection.ConfigFiles);
        var now = timeProvider.GetUtcNow();
        if (_configChecks.TryGetValue(repositoryPath, out var last) && last.Fingerprint == fingerprint && now - last.CheckedAtUtc < ConfigCheckLifetime)
        {
            return null;
        }

        var result = await runner.RunAsync(GitCommand.LocalConfig, repositoryPath, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return $"configuration illisible ({FirstLine(result.StandardError)})";
        }

        if (RepositoryGuard.FindUnsafeSetting(result.StandardOutput) is { } setting
            && !(setting.AllowedWhenTrusted && _trusted.Any(path => PathUtilities.IsSameOrUnder(repositoryPath, path))))
        {
            _configChecks.TryRemove(repositoryPath, out _);
            return setting.Description;
        }

        _configChecks[repositoryPath] = new ConfigCheck(fingerprint, now);
        return null;
    }

    private static string Fingerprint(IEnumerable<string> files) => string.Join('|', files.Select(file =>
    {
        var info = new FileInfo(file);
        return info.Exists
            ? string.Create(CultureInfo.InvariantCulture, $"{file}:{info.Length}:{info.LastWriteTimeUtc.Ticks}")
            : file + ":-";
    }));

    /// <summary>Lit date et taille dans les métadonnées du fichier ; le contenu n'est jamais ouvert.</summary>
    private static FileFingerprint? ReadFingerprint(string root, StatusEntry entry)
    {
        if (entry.Kind == FileChangeKind.Deleted || entry.Path.EndsWith('/'))
        {
            return null;
        }

        try
        {
            var file = new FileInfo(Path.Combine(root, entry.Path));
            return file.Exists ? new FileFingerprint(file.Length, file.LastWriteTimeUtc) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string FirstLine(string text)
    {
        var line = text.Trim().Split('\n', 2)[0].Trim();
        return line.Length == 0 ? "aucun message" : line;
    }
}
