using ChangeIntelligence.Domain.Repositories;

namespace ChangeIntelligence.Infrastructure.Git.Parsing;

/// <summary>Résultat de <c>git status --porcelain=v2 --branch -z</c>.</summary>
/// <param name="HeadCommit">null pour un dépôt sans commit (« (initial) »).</param>
/// <param name="Branch">null en detached HEAD (« (detached) »).</param>
internal sealed record PorcelainStatus(string? HeadCommit, string? Branch, IReadOnlyList<StatusEntry> Entries);

/// <summary>Analyse le format porcelain v2 (stable entre versions de Git).</summary>
/// <remarks>
/// Enregistrements séparés par NUL :
/// <c># branch.oid &lt;sha&gt;|(initial)</c>, <c># branch.head &lt;nom&gt;|(detached)</c>,
/// <c>1 XY sub mH mI mW hH hI chemin</c> (modifié), <c>2 XY … Xscore chemin</c> suivi de l'ancien chemin (renommage/copie),
/// <c>u XY …</c> (conflit), <c>? chemin</c> (non suivi), <c>! chemin</c> (ignoré).
/// Avec -z, les chemins ne sont jamais entre guillemets et peuvent contenir des espaces.
/// </remarks>
internal static class PorcelainV2Parser
{
    public static PorcelainStatus Parse(string output)
    {
        string? head = null;
        string? branch = null;
        var entries = new List<StatusEntry>();
        var records = output.Split('\0');

        for (var i = 0; i < records.Length; i++)
        {
            var record = records[i];
            if (record.Length == 0)
            {
                continue;
            }

            switch (record[0])
            {
                case '#':
                    if (record.StartsWith("# branch.oid ", StringComparison.Ordinal))
                    {
                        var oid = record["# branch.oid ".Length..];
                        head = oid == "(initial)" ? null : oid;
                    }
                    else if (record.StartsWith("# branch.head ", StringComparison.Ordinal))
                    {
                        var name = record["# branch.head ".Length..];
                        branch = name == "(detached)" ? null : name;
                    }

                    break;

                case '1':
                {
                    var fields = Fields(record, 9);
                    entries.Add(new StatusEntry(fields[8], Classify(fields[1])));
                    break;
                }

                case '2':
                {
                    var fields = Fields(record, 10);
                    if (i + 1 >= records.Length || records[i + 1].Length == 0)
                    {
                        throw new FormatException($"Chemin d'origine manquant pour « {record} ».");
                    }

                    var originalPath = records[++i];
                    // Copie (score « C ») : présentée comme un ajout, l'original existe toujours.
                    entries.Add(fields[8][0] == 'R'
                        ? new StatusEntry(fields[9], FileChangeKind.Renamed, originalPath)
                        : new StatusEntry(fields[9], FileChangeKind.Added));
                    break;
                }

                case 'u':
                    entries.Add(new StatusEntry(Fields(record, 11)[10], FileChangeKind.Conflicted));
                    break;

                case '?':
                    entries.Add(new StatusEntry(Path(record), FileChangeKind.Untracked));
                    break;

                case '!':
                    break;

                default:
                    throw new FormatException($"Entrée de statut Git inconnue : « {record} ».");
            }
        }

        return new PorcelainStatus(head, branch, entries);
    }

    /// <summary>Découpe en <paramref name="count"/> champs ; le dernier (le chemin) garde ses espaces.</summary>
    private static string[] Fields(string record, int count)
    {
        var fields = record.Split(' ', count);
        if (fields.Length != count || fields[^1].Length == 0 || fields[1].Length != 2)
        {
            throw new FormatException($"Entrée de statut Git invalide : « {record} ».");
        }

        return fields;
    }

    private static string Path(string record) =>
        record.Length > 2 && record[1] == ' ' ? record[2..] : throw new FormatException($"Entrée de statut Git invalide : « {record} ».");

    /// <summary>XY : état dans l'index puis dans l'arbre de travail, « . » = inchangé.</summary>
    private static FileChangeKind Classify(string xy) =>
        xy.Contains('D') ? FileChangeKind.Deleted
        : xy[0] == 'A' ? FileChangeKind.Added
        : FileChangeKind.Modified;
}
