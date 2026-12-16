using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Common;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Infrastructure.Git.Readers;
using ChangeIntelligence.Infrastructure.Git.Security;

namespace ChangeIntelligence.Infrastructure.Git.Discovery;

/// <summary>Trouve les dépôts Git sous les racines configurées, sans jamais scanner tout le disque.</summary>
/// <remarks>
/// Un dossier est un dépôt s'il contient <c>.git</c> : dossier (dépôt classique) ou fichier
/// « gitdir: … » (worktree, submodule). L'exploration continue dans un dépôt pour trouver les
/// dépôts imbriqués. Les liens symboliques et jonctions ne sont pas suivis (sauf une racine elle-même).
/// Un marqueur .git qui mène à un chemin réseau est refusé, ainsi que tout dépôt qui le contient :
/// Git suit les marqueurs imbriqués (submodules, dépôts non suivis) pendant « git status ».
/// </remarks>
public sealed class RepositoryDiscovery(DiscoveryOptions options) : IRepositoryDiscovery
{
    private static readonly EnumerationOptions ChildDirectories = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = false,
        AttributesToSkip = FileAttributes.ReparsePoint,
        ReturnSpecialDirectories = false,
    };

    private readonly HashSet<string> _excludedNames = new(options.ExcludedDirectoryNames.Append(".git"), StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _excludedPaths = [.. options.ExcludedPaths.Select(PathUtilities.Normalize)];

    public DiscoveryResult Discover(CancellationToken cancellationToken = default)
    {
        var found = new SortedDictionary<string, RepositoryIdentity>(PathUtilities.Comparer);
        var visited = new HashSet<string>(PathUtilities.Comparer);
        var issues = new List<DiscoveryIssue>();
        var unsafeMarkers = new List<(string Path, string Problem)>();

        foreach (var root in options.Roots.Select(PathUtilities.Normalize).Distinct(PathUtilities.Comparer))
        {
            if (!Directory.Exists(root))
            {
                issues.Add(new DiscoveryIssue(DiscoveryIssueKind.RootNotFound, root, "Racine absente, ignorée."));
                continue;
            }

            var pending = new Stack<(string Path, int Depth)>();
            pending.Push((root, 0));

            while (pending.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (directory, depth) = pending.Pop();

                // Racines imbriquées (ex. Projects et Projects/client) : chaque dossier n'est vu qu'une fois.
                if (!visited.Add(directory) || IsExcludedPath(directory))
                {
                    continue;
                }

                try
                {
                    if (FindUnsafeMarker(directory) is { } problem)
                    {
                        unsafeMarkers.Add((directory, problem));
                    }
                    else if (IsRepository(directory))
                    {
                        found.TryAdd(directory, new RepositoryIdentity(directory, Path.GetFileName(directory)));
                    }

                    if (depth >= options.MaxDepth)
                    {
                        continue;
                    }

                    foreach (var child in Directory.EnumerateDirectories(directory, "*", ChildDirectories))
                    {
                        if (!_excludedNames.Contains(Path.GetFileName(child)))
                        {
                            pending.Push((child, depth + 1));
                        }
                    }
                }
                catch (UnauthorizedAccessException ex)
                {
                    issues.Add(new DiscoveryIssue(DiscoveryIssueKind.AccessDenied, directory, ex.Message));
                }
                catch (IOException ex)
                {
                    issues.Add(new DiscoveryIssue(DiscoveryIssueKind.IoError, directory, ex.Message));
                }
            }
        }

        foreach (var (path, problem) in unsafeMarkers)
        {
            issues.Add(new DiscoveryIssue(DiscoveryIssueKind.UnsafeRepository, path, $"Dépôt refusé : {problem}."));
            foreach (var parent in found.Keys.Where(repository => PathUtilities.IsSameOrUnder(path, repository)).ToList())
            {
                found.Remove(parent);
                issues.Add(new DiscoveryIssue(DiscoveryIssueKind.UnsafeRepository, parent, $"Dépôt refusé : il contient un marqueur .git piégé ({path})."));
            }
        }

        return new DiscoveryResult([.. found.Values], issues);
    }

    /// <summary>
    /// Lien ou fichier .git à vérifier avant de s'y fier. Un dossier .git ordinaire n'est pas un lien :
    /// le tester ne suit aucun chemin (son contenu est vérifié par <see cref="GitProbe"/>).
    /// </summary>
    private static string? FindUnsafeMarker(string directory)
    {
        var marker = new FileInfo(Path.Combine(directory, ".git"));
        return marker.LinkTarget is not null || marker.Exists ? RepositoryGuard.FindNetworkPointer(directory) : null;
    }

    private bool IsExcludedPath(string directory) =>
        _excludedPaths.Any(excluded => PathUtilities.IsSameOrUnder(directory, excluded));

    private static bool IsRepository(string directory)
    {
        var marker = Path.Combine(directory, ".git");
        if (Directory.Exists(marker))
        {
            return true;
        }

        if (!File.Exists(marker))
        {
            return false;
        }

        // Fichier .git d'un worktree ou d'un submodule : une seule ligne « gitdir: <chemin> ».
        using var reader = new StreamReader(marker);
        var firstLine = reader.ReadLine();
        return firstLine is not null && firstLine.StartsWith("gitdir:", StringComparison.Ordinal);
    }
}
