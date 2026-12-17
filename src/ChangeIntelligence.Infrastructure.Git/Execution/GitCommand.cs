using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Infrastructure.Git.Security;

namespace ChangeIntelligence.Infrastructure.Git.Execution;

/// <summary>
/// Liste blanche des commandes Git que l'agent a le droit d'exécuter.
/// Le constructeur est privé : aucune commande ne peut être construite à partir d'une entrée externe,
/// et aucune commande d'écriture (commit, checkout, reset, clean, push…) n'existe.
/// </summary>
public sealed class GitCommand
{
    public static readonly GitCommand Version = new("--version");

    /// <summary>
    /// HEAD, branche et statut en un seul appel : chaque lancement de processus coûte ~7 ms de CPU,
    /// une commande au lieu de quatre divise la charge d'un cycle par quatre.
    /// </summary>
    /// <remarks>
    /// <c>--ignore-submodules=dirty</c> : Git ne lance pas de « git status » dans chaque submodule, qui appliquerait
    /// la configuration (et les filtres) du submodule. Un submodule est lui-même sondé comme un dépôt à part entière ;
    /// le superprojet signale toujours un submodule dont le commit a changé.
    /// </remarks>
    public static readonly GitCommand Status = new("status", "--porcelain=v2", "--branch", "-z", "--untracked-files=normal", "--ignore-submodules=dirty");

    /// <summary>
    /// Configuration effective, avec la portée de chaque valeur (includes résolus par Git), sans rien exécuter :
    /// <see cref="RepositoryGuard.FindUnsafeSetting"/> y cherche les programmes déclarés par le dépôt.
    /// </summary>
    public static readonly GitCommand LocalConfig = new("config", "--list", "--show-scope", "-z");

    /// <summary>
    /// Options communes aux lectures de différences : jamais de programme de diff ni de conversion déclarés
    /// par le dépôt (diff.external, textconv), seulement les nombres de lignes calculés par Git.
    /// </summary>
    private static readonly string[] SafeNumstat = ["--numstat", "-z", "--no-color", "--no-ext-diff", "--no-textconv", "--find-renames"];

    /// <summary>Lignes ajoutées / supprimées par fichier, entre HEAD et l'arbre de travail (index compris).</summary>
    public static readonly GitCommand DiffWorkingTree = new(["diff", .. SafeNumstat, "HEAD", "--"]);

    // Après toutes les commandes fixes : les champs statiques s'initialisent dans l'ordre du fichier.
    public static IReadOnlyList<GitCommand> All { get; } = [Version, Status, LocalConfig, DiffWorkingTree];

    /// <summary>Séparateurs du format de <see cref="CommitLog"/> : unité (US) entre champs, enregistrement (RS) entre commits.</summary>
    public const char FieldSeparator = '\u001f';
    public const char RecordSeparator = '\u001e';

    /// <summary>
    /// Commits arrivés entre deux HEAD (<c>from..to</c>), ou les derniers commits de <paramref name="to"/>
    /// s'il n'y avait pas de HEAD avant. Lancé seulement quand HEAD change. Les identifiants viennent de Git
    /// lui-même mais sont tout de même validés : uniquement des SHA hexadécimaux, jamais une option.
    /// </summary>
    public static GitCommand CommitLog(string? from, string to, int max)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(max, 1);
        RequireSha(to, nameof(to));
        if (from is not null)
        {
            RequireSha(from, nameof(from));
        }

        return new GitCommand(
            "log",
            "--no-color",
            "--no-show-signature",
            "--no-decorate",
            // %an n'utilise pas le mailmap : inutile de lire .mailmap ou mailmap.file.
            "--no-mailmap",
            // %H sha, %an nom de l'auteur (pas l'e-mail), %aI date ISO 8601 stricte, %B message complet.
            $"--format=%H%x1f%an%x1f%aI%x1f%B%x1e",
            "-n",
            max.ToString(System.Globalization.CultureInfo.InvariantCulture),
            from is null ? to : $"{from}..{to}",
            "--");
    }

    /// <summary>
    /// Historique récent pour l'import (D35) : les commits des branches locales et de HEAD depuis
    /// <paramref name="sinceUtc"/>, du plus récent au plus ancien, avec leurs parents. Lancé une seule fois par dépôt.
    /// La date est produite par le code (format ISO 8601 fixe), jamais lue d'une entrée externe.
    /// </summary>
    public static GitCommand CommitHistory(DateTimeOffset sinceUtc, int max)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(max, 1);
        var since = sinceUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
        return new GitCommand(
            "log",
            "--no-color",
            "--no-show-signature",
            "--no-decorate",
            "--no-mailmap",
            // Comme CommitLog, plus %P : les parents (le premier sert à mesurer le commit).
            $"--format=%H%x1f%P%x1f%an%x1f%aI%x1f%B%x1e",
            $"--since={since}",
            "-n",
            max.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--branches",
            "HEAD",
            "--");
    }

    /// <summary>Lignes ajoutées / supprimées par fichier entre deux commits.</summary>
    public static GitCommand DiffRange(string from, string to)
    {
        RequireSha(from, nameof(from));
        RequireSha(to, nameof(to));
        return new GitCommand(["diff", .. SafeNumstat, from, to, "--"]);
    }

    /// <summary>Lignes du tout premier commit d'un dépôt (pas de commit précédent avec lequel comparer).</summary>
    public static GitCommand DiffRoot(string to)
    {
        RequireSha(to, nameof(to));
        return new GitCommand(["diff-tree", "--root", "-r", "--no-commit-id", .. SafeNumstat, to, "--"]);
    }

    /// <summary>
    /// Options du texte des diffs (option « inclure le code » des rapports) : jamais de programme de diff ni de
    /// conversion déclarés par le dépôt, pas de couleur, contexte réduit.
    /// </summary>
    private static readonly string[] SafePatch = ["--patch", "--no-color", "--no-ext-diff", "--no-textconv", "--find-renames", "--unified=3"];

    /// <summary>Nombre maximal de chemins par commande (longueur de ligne de commande sous Windows).</summary>
    public const int MaxPathsPerCommand = 100;

    /// <summary>Texte des diffs de quelques fichiers entre deux commits.</summary>
    public static GitCommand DiffContentRange(string from, string to, IReadOnlyList<string> paths)
    {
        RequireSha(from, nameof(from));
        RequireSha(to, nameof(to));
        return new GitCommand(["diff", .. SafePatch, from, to, "--", .. RequirePaths(paths)]);
    }

    /// <summary>Texte des diffs de quelques fichiers du tout premier commit d'un dépôt.</summary>
    public static GitCommand DiffContentRoot(string to, IReadOnlyList<string> paths)
    {
        RequireSha(to, nameof(to));
        return new GitCommand(["diff-tree", "--root", "-r", "--no-commit-id", .. SafePatch, to, "--", .. RequirePaths(paths)]);
    }

    /// <summary>
    /// Chemins relatifs venant de l'historique : jamais une option (placés après « -- »), jamais un pathspec
    /// « magique » (« :(top) », « :! »…) ni un chemin absolu ou remontant hors du dépôt. Git les lit en plus
    /// littéralement (GIT_LITERAL_PATHSPECS, cf. <see cref="GitRunner"/>) : « * » ou « ? » ne sont pas des jokers.
    /// </summary>
    private static string[] RequirePaths(IReadOnlyList<string> paths)
    {
        if (paths.Count is 0 or > MaxPathsPerCommand)
        {
            throw new ArgumentException($"Entre 1 et {MaxPathsPerCommand} chemins attendus.", nameof(paths));
        }

        foreach (var path in paths)
        {
            var segments = path.Split('/', '\\');
            if (string.IsNullOrWhiteSpace(path) || path.StartsWith('-') || path.StartsWith(':') || path.StartsWith('/') || path.StartsWith('\\')
                || Path.IsPathRooted(path) || path.Contains('\0') || path.Any(char.IsControl) || segments.Contains(".."))
            {
                throw new ArgumentException($"Chemin refusé : « {path} ».", nameof(paths));
            }
        }

        return [.. paths];
    }

    private static void RequireSha(string value, string name)
    {
        if (value.Length is < 4 or > 64 || !value.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException($"SHA invalide : « {value} ».", name);
        }
    }

    private GitCommand(params string[] arguments) => Arguments = arguments;

    public IReadOnlyList<string> Arguments { get; }

    public override string ToString() => "git " + string.Join(' ', Arguments);
}
