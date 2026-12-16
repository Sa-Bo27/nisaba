using System.Text;
using System.Text.RegularExpressions;
using ChangeIntelligence.Infrastructure.Git.Execution;
using ChangeIntelligence.Infrastructure.Git.Readers;

namespace ChangeIntelligence.Infrastructure.Git.Security;

/// <param name="Problem">Raison du refus, ou null si Git peut être lancé sur le dépôt.</param>
/// <param name="ConfigFiles">Fichiers de configuration locaux examinés (empreinte du cache de <see cref="GitProbe"/>).</param>
public sealed record RepositoryInspection(string? Problem, IReadOnlyList<string> ConfigFiles);

/// <summary>Réglage de configuration locale refusé.</summary>
/// <param name="AllowedWhenTrusted">Vrai pour un filtre (accepté sur un dépôt de confiance), faux pour un chemin réseau.</param>
public sealed record UnsafeSetting(string Description, bool AllowedWhenTrusted);

/// <summary>
/// Défenses contre un dépôt piégé (archive décompressée, dossier copié). Git lance les programmes déclarés
/// dans la configuration du dépôt (filtres clean, smudge, process) et suit sans prévenir les chemins qu'elle
/// contient : sous Windows, un chemin réseau (\\serveur\partage) suffit à envoyer le hash NTLM de l'utilisateur
/// au serveur de l'attaquant. L'agent lançant Git sans action de l'utilisateur, il vérifie ces chemins lui-même,
/// avant Git, puis refuse les filtres à partir de la configuration lue par Git (<see cref="FindUnsafeSetting"/>).
/// </summary>
public static class RepositoryGuard
{
    /// <summary>Au-delà, un fichier de métadonnées est refusé : aucune configuration légitime n'atteint cette taille.</summary>
    private const int MaxMetadataBytes = 1024 * 1024;

    // Limites de Git lui-même.
    private const int MaxIncludeDepth = 10;
    private const int MaxAlternateDepth = 5;
    private const int MaxLinkHops = 8;

    /// <summary>Liens examinés par vérification : borne le coût d'une arborescence de liens imbriqués.</summary>
    private const int MaxLinkChecks = 512;

    // Inspect et FindNetworkPointer sont synchrones : un compteur par thread suffit.
    [ThreadStatic]
    private static int _linkChecks;

    /// <summary>
    /// Clés dont la valeur est un chemin lu par Git pendant status ou log (include.path, includeIf.*.path,
    /// core.worktree, core.excludesFile, core.attributesFile, mailmap.file). Cherchées n'importe où dans la ligne :
    /// « [core] worktree = … » est valide sur une seule ligne. Un faux positif ne fait que refuser le dépôt.
    /// </summary>
    private static readonly Regex PathSetting = new(
        @"\b(path|worktree|excludesfile|attributesfile|file)\s*=(.*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>Clés (en minuscules, telles que listées par Git) dont la valeur est un chemin.</summary>
    private static readonly string[] PathKeySuffixes = [".path", "core.worktree", "core.excludesfile", "core.attributesfile", "mailmap.file"];

    /// <summary>
    /// Chemin UNC ou de périphérique : deux séparateurs en tête, quel que soit leur sens
    /// (Windows accepte \\serveur, //serveur et \/serveur).
    /// </summary>
    public static bool IsNetworkPath(string? path)
    {
        var trimmed = path?.Trim();
        return trimmed is { Length: >= 2 } && IsSeparator(trimmed[0]) && IsSeparator(trimmed[1]);

        static bool IsSeparator(char c) => c is '/' or '\\';
    }

    /// <summary>
    /// Vérifie le marqueur <c>.git</c> d'un dossier sans jamais suivre un chemin réseau.
    /// Utilisé par la découverte, qui voit aussi les marqueurs imbriqués que Git suivrait.
    /// </summary>
    /// <returns>La raison du refus, ou null.</returns>
    public static string? FindNetworkPointer(string directory)
    {
        _linkChecks = 0;
        try
        {
            ResolveGitDirectory(directory);
            return null;
        }
        catch (Refusal refusal)
        {
            return refusal.Message;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // Marqueur illisible : Git ne le suivra pas non plus.
        }
    }

    /// <summary>
    /// Examine les métadonnées d'un dépôt avant tout lancement de Git : fichier <c>.git</c>, <c>commondir</c>,
    /// <c>objects/info/alternates</c>, liens symboliques, chemins de la configuration et des fichiers inclus.
    /// Ne lit que de petits fichiers ; n'exécute rien.
    /// </summary>
    public static RepositoryInspection Inspect(string workTree)
    {
        var configFiles = new List<string>();
        _linkChecks = 0;
        try
        {
            var gitDirectory = ResolveGitDirectory(workTree);
            if (gitDirectory is null || !Directory.Exists(gitDirectory))
            {
                return new RepositoryInspection(null, configFiles); // Pas un dépôt : Git le dira.
            }

            CheckEntries(gitDirectory);
            var commonDirectory = gitDirectory;
            if (ReadMetadata(Path.Combine(gitDirectory, "commondir")) is { } common)
            {
                var value = FirstLine(common);
                if (IsNetworkPath(value))
                {
                    throw new Refusal($"commondir pointe vers un chemin réseau ({value})");
                }

                commonDirectory = Path.GetFullPath(value, gitDirectory);
                RefuseNetworkLink(commonDirectory);
                CheckEntries(commonDirectory);
            }

            CheckAlternates(Path.Combine(commonDirectory, "objects"), 0);

            var visited = new HashSet<string>(StringComparer.Ordinal);
            CheckConfig(Path.Combine(commonDirectory, "config"), configFiles, visited, 0);
            CheckConfig(Path.Combine(gitDirectory, "config.worktree"), configFiles, visited, 0);
            return new RepositoryInspection(null, configFiles);
        }
        catch (Refusal refusal)
        {
            return new RepositoryInspection(refusal.Message, configFiles);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sans pouvoir tout vérifier, Git n'est pas lancé.
            return new RepositoryInspection($"métadonnées illisibles ({ex.Message})", configFiles);
        }
    }

    /// <summary>
    /// Analyse la sortie de <see cref="GitCommand.LocalConfig"/>, interprétée par Git lui-même (includes compris) :
    /// aucun écart possible entre ce que l'agent vérifie et ce que Git appliquera.
    /// </summary>
    /// <returns>Le réglage refusé, ou null.</returns>
    public static UnsafeSetting? FindUnsafeSetting(string configList)
    {
        // Format -z --show-scope : « portée \0 clé \n valeur \0 » (sans \n ni valeur pour un booléen implicite).
        var fields = configList.Split('\0');
        for (var i = 0; i + 1 < fields.Length; i += 2)
        {
            if (fields[i] is not ("local" or "worktree"))
            {
                continue; // Configuration système, globale (celle de l'utilisateur) ou passée par l'agent.
            }

            var setting = fields[i + 1].Split('\n', 2);
            var key = setting[0].ToLowerInvariant();
            var value = setting.Length > 1 ? setting[1] : string.Empty;

            // Filtre de contenu : programme lancé par git status sur chaque fichier modifié.
            if (key.StartsWith("filter.", StringComparison.Ordinal)
                && (key.EndsWith(".clean", StringComparison.Ordinal) || key.EndsWith(".smudge", StringComparison.Ordinal) || key.EndsWith(".process", StringComparison.Ordinal)))
            {
                return new UnsafeSetting($"{setting[0]} déclare un programme que Git lancerait", AllowedWhenTrusted: true);
            }

            if (PathKeySuffixes.Any(suffix => key.EndsWith(suffix, StringComparison.Ordinal)) && IsNetworkPath(value))
            {
                return new UnsafeSetting($"{setting[0]} pointe vers un chemin réseau ({value})", AllowedWhenTrusted: false);
            }
        }

        return null;
    }

    /// <summary>Dossier Git désigné par le marqueur <c>.git</c> (dossier, ou fichier « gitdir: »), sans l'ouvrir.</summary>
    private static string? ResolveGitDirectory(string workTree)
    {
        var marker = Path.Combine(workTree, ".git");
        RefuseNetworkLink(marker);
        if (!File.Exists(marker))
        {
            return marker;
        }

        if (ReadMetadata(marker) is not { } content)
        {
            return null;
        }

        var line = FirstLine(content);
        if (!line.StartsWith("gitdir:", StringComparison.Ordinal))
        {
            return null;
        }

        var pointer = line["gitdir:".Length..].Trim();
        if (IsNetworkPath(pointer))
        {
            throw new Refusal($"le fichier .git pointe vers un chemin réseau ({pointer})");
        }

        var gitDirectory = Path.GetFullPath(pointer, workTree);
        RefuseNetworkLink(gitDirectory);
        return gitDirectory;
    }

    /// <summary>Entrées de premier niveau du dossier Git (config, objects, refs…) : aucune ne doit être un lien vers le réseau.</summary>
    private static void CheckEntries(string gitDirectory)
    {
        foreach (var entry in new DirectoryInfo(gitDirectory).EnumerateFileSystemInfos())
        {
            if (LinkChainToNetwork(entry.FullName, 0) is { } target)
            {
                throw new Refusal($"{entry.FullName} est un lien vers un chemin réseau ({target})");
            }
        }
    }

    /// <summary>Dépôts d'objets alternatifs, que Git consulte pour lire un objet absent (récursif, comme Git).</summary>
    private static void CheckAlternates(string objectsDirectory, int depth)
    {
        if (depth > MaxAlternateDepth || ReadMetadata(Path.Combine(objectsDirectory, "info", "alternates")) is not { } content)
        {
            return;
        }

        foreach (var raw in content.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            // Une ligne entre guillemets utilise les échappements C ; sinon elle est prise telle quelle.
            var path = line.StartsWith('"') ? UnescapeValue(line) : line;
            if (IsNetworkPath(line) || IsNetworkPath(path))
            {
                throw new Refusal($"objects/info/alternates pointe vers un chemin réseau ({path})");
            }

            var alternate = Path.GetFullPath(path, objectsDirectory);
            RefuseNetworkLink(alternate);
            CheckAlternates(alternate, depth + 1);
        }
    }

    /// <summary>Chemins d'un fichier de configuration, en suivant ses includes (conditionnels ou non, tous examinés).</summary>
    private static void CheckConfig(string file, List<string> configFiles, HashSet<string> visited, int depth)
    {
        if (depth > MaxIncludeDepth || !visited.Add(file))
        {
            return;
        }

        configFiles.Add(file);
        if (ReadMetadata(file) is not { } content)
        {
            return;
        }

        foreach (var line in LogicalLines(content))
        {
            var match = PathSetting.Match(line);
            if (!match.Success)
            {
                continue;
            }

            var raw = match.Groups[2].Value.Trim();
            var value = UnescapeValue(raw);
            if (IsNetworkPath(raw) || IsNetworkPath(value))
            {
                throw new Refusal($"{file} : chemin réseau dans la configuration ({match.Groups[1].Value} = {value})");
            }

            if (match.Groups[1].Value.Equals("path", StringComparison.OrdinalIgnoreCase) && ResolveInclude(value, file) is { } included)
            {
                CheckConfig(included, configFiles, visited, depth + 1);
            }
        }
    }

    /// <summary>Chemin d'include résolu comme Git : <c>~/</c> pour le profil, relatif au fichier qui l'inclut.</summary>
    private static string? ResolveInclude(string value, string includingFile)
    {
        if (value.Length == 0 || value.StartsWith("%(", StringComparison.Ordinal))
        {
            return null; // %(prefix)/ : dossier d'installation de Git, hors du dépôt.
        }

        if (value == "~" || value.StartsWith("~/", StringComparison.Ordinal))
        {
            value = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + value[1..];
        }

        return Path.GetFullPath(value, Path.GetDirectoryName(includingFile)!);
    }

    /// <summary>Lignes logiques : une ligne terminée par un nombre impair de « \ » continue sur la suivante.</summary>
    private static IEnumerable<string> LogicalLines(string content)
    {
        var current = new StringBuilder();
        foreach (var raw in content.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var trailing = raw.Length - raw.TrimEnd('\\').Length;
            if (trailing % 2 == 1)
            {
                current.Append(raw, 0, raw.Length - 1);
                continue;
            }

            current.Append(raw);
            yield return current.ToString();
            current.Clear();
        }

        if (current.Length > 0)
        {
            yield return current.ToString();
        }
    }

    /// <summary>
    /// Valeur telle que Git la lit : guillemets retirés, échappements \\ \" \n \t \b interprétés,
    /// commentaire (# ou ; hors guillemets) ignoré, espaces de début et de fin retirés.
    /// </summary>
    private static string UnescapeValue(string raw)
    {
        var value = new StringBuilder(raw.Length);
        var quoted = false;
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (c == '"')
            {
                quoted = !quoted;
            }
            else if (c == '\\' && i + 1 < raw.Length)
            {
                i++;
                value.Append(raw[i] switch { 'n' => '\n', 't' => '\t', 'b' => '\b', var other => other });
            }
            else if (!quoted && c is '#' or ';')
            {
                break;
            }
            else
            {
                value.Append(c);
            }
        }

        return value.ToString().Trim();
    }

    /// <summary>
    /// Petit fichier de métadonnées, ou null s'il est absent ou vide. Un fichier de longueur nulle n'est jamais
    /// ouvert : c'est aussi le cas d'un tube nommé ou d'un périphérique, dont la lecture bloquerait l'agent.
    /// </summary>
    private static string? ReadMetadata(string path)
    {
        RefuseNetworkLink(path);
        var info = new FileInfo(path);
        if (info.LinkTarget is not null)
        {
            // Chaîne de liens déjà vérifiée : la cible finale est locale.
            info = info.ResolveLinkTarget(returnFinalTarget: true) as FileInfo ?? info;
        }

        if (!info.Exists || info.Length == 0)
        {
            return null;
        }

        if (info.Length > MaxMetadataBytes)
        {
            throw new Refusal($"{path} : {info.Length} octets, trop volumineux pour un fichier de métadonnées Git");
        }

        return File.ReadAllText(info.FullName);
    }

    private static void RefuseNetworkLink(string path)
    {
        if (NetworkLink(path, 0) is { } target)
        {
            throw new Refusal($"{path} passe par un lien vers un chemin réseau ({target})");
        }
    }

    /// <summary>Cible réseau d'un lien symbolique placé sur le chemin ou sur l'un de ses dossiers parents.</summary>
    private static string? NetworkLink(string path, int hops)
    {
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            if (LinkChainToNetwork(current, hops) is { } target)
            {
                return target;
            }
        }

        return null;
    }

    /// <summary>
    /// Suit une chaîne de liens maillon par maillon, sans laisser le système la résoudre :
    /// résoudre un maillon réseau suffirait à contacter le serveur.
    /// </summary>
    private static string? LinkChainToNetwork(string path, int hops)
    {
        if (++_linkChecks > MaxLinkChecks)
        {
            throw new Refusal("trop de liens symboliques à vérifier");
        }

        var target = new FileInfo(path).LinkTarget;
        if (target is null)
        {
            return null;
        }

        if (IsNetworkPath(target))
        {
            return target;
        }

        return hops < MaxLinkHops ? NetworkLink(Path.GetFullPath(target, Path.GetDirectoryName(path) ?? path), hops + 1) : null;
    }

    private static string FirstLine(string content) => content.Split('\n', 2)[0].Trim();

    private sealed class Refusal(string message) : Exception(message);
}
