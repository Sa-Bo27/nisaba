using ChangeIntelligence.Domain.Repositories;

namespace ChangeIntelligence.Domain.Changes;

/// <summary>Compare deux observations d'un dépôt et produit les événements de changement.</summary>
/// <remarks>
/// Logique pure : aucune dépendance à Git, au disque ou à l'horloge. Les événements sont horodatés
/// avec <see cref="RepositorySnapshot.CapturedAtUtc"/> du snapshot courant.
/// Un fichier déjà modifié puis modifié à nouveau garde le même statut Git : il est détecté grâce à
/// son <see cref="FileFingerprint"/> (date + taille). Un enregistrement sans changement réel
/// produit donc aussi un événement ; c'est un faux positif accepté (aucun contenu n'est lu).
/// </remarks>
public static class SnapshotComparer
{
    public static IReadOnlyList<ChangeEvent> Compare(RepositorySnapshot? previous, RepositorySnapshot current)
    {
        ArgumentNullException.ThrowIfNull(current);

        if (previous is null)
        {
            return [FirstObserved(current)];
        }

        if (previous.RepositoryPath != current.RepositoryPath)
        {
            throw new ArgumentException(
                $"Snapshots de dépôts différents : '{previous.RepositoryPath}' et '{current.RepositoryPath}'.",
                nameof(current));
        }

        var events = new List<ChangeEvent>();
        var headChanged = previous.HeadCommit != current.HeadCommit;

        if (previous.Branch != current.Branch)
        {
            events.Add(Event(current, EventType.BranchChanged,
                $"Branche : {DescribeRef(previous)} → {DescribeRef(current)}",
                previous.Branch, current.Branch));
        }
        else if (headChanged)
        {
            events.Add(Event(current, EventType.NewCommit,
                $"HEAD : {Short(previous.HeadCommit)} → {Short(current.HeadCommit)}",
                previous.HeadCommit, current.HeadCommit));
        }

        var previousByPath = previous.Entries.ToDictionary(e => e.Path, StringComparer.Ordinal);
        var currentPaths = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in current.Entries)
        {
            currentPaths.Add(entry.Path);
            previousByPath.TryGetValue(entry.Path, out var before);
            if (before is not null && SameStatus(before, entry))
            {
                if (WasRewritten(before, entry))
                {
                    events.Add(Event(current, EventType.FileModified, $"Modifié à nouveau : {entry.Path}",
                        before.Kind.ToString(), entry.Kind.ToString(), entry.Path));
                }

                continue;
            }

            events.Add(entry.Kind == FileChangeKind.Renamed
                ? Event(current, EventType.FileRenamed, $"Renommé : {entry.OriginalPath} → {entry.Path}",
                    entry.OriginalPath, entry.Path, entry.Path)
                : Event(current, ToEventType(entry.Kind), $"{Label(entry.Kind)} : {entry.Path}",
                    before?.Kind.ToString(), entry.Kind.ToString(), entry.Path));
        }

        // Une entrée qui disparaît avec un nouveau commit fait partie de ce commit ;
        // sans nouveau commit, la modification a été annulée. Exception : un dossier non suivi
        // (« dir/ ») remplacé par des entrées à l'intérieur (git add de son contenu) n'est pas annulé.
        if (!headChanged)
        {
            foreach (var entry in previous.Entries.Where(e => !currentPaths.Contains(e.Path) && !IsReplacedByContent(e, current)))
            {
                events.Add(Event(current, EventType.FileReverted, $"Modification annulée : {entry.Path}",
                    entry.Kind.ToString(), null, entry.Path));
            }
        }

        if (!previous.IsClean && current.IsClean)
        {
            events.Add(Event(current, EventType.BecameClean, "Arbre de travail propre"));
        }

        return events;
    }

    private static bool IsReplacedByContent(StatusEntry folder, RepositorySnapshot current) =>
        folder.Path.EndsWith('/') && current.Entries.Any(e => e.Path.StartsWith(folder.Path, StringComparison.Ordinal));

    private static bool SameStatus(StatusEntry before, StatusEntry after) =>
        before.Kind == after.Kind && before.OriginalPath == after.OriginalPath;

    // Une empreinte absente (fichier supprimé, dossier, snapshot ancien) ne permet pas de conclure.
    private static bool WasRewritten(StatusEntry before, StatusEntry after) =>
        before.Fingerprint is not null && after.Fingerprint is not null && before.Fingerprint != after.Fingerprint;

    private static ChangeEvent FirstObserved(RepositorySnapshot current) =>
        Event(current, EventType.FirstObserved,
            $"Première observation : {DescribeRef(current)} @ {Short(current.HeadCommit)}, {current.Entries.Count} fichier(s) modifié(s)",
            null, current.HeadCommit);

    private static ChangeEvent Event(
        RepositorySnapshot current,
        EventType type,
        string summary,
        string? before = null,
        string? after = null,
        string? filePath = null) =>
        new(current.RepositoryPath, current.CapturedAtUtc, type, summary, before, after, filePath);

    private static EventType ToEventType(FileChangeKind kind) => kind switch
    {
        FileChangeKind.Added => EventType.FileAdded,
        FileChangeKind.Modified => EventType.FileModified,
        FileChangeKind.Deleted => EventType.FileDeleted,
        FileChangeKind.Renamed => EventType.FileRenamed,
        FileChangeKind.Untracked => EventType.FileUntracked,
        FileChangeKind.Conflicted => EventType.FileConflicted,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    private static string Label(FileChangeKind kind) => kind switch
    {
        FileChangeKind.Added => "Ajouté",
        FileChangeKind.Modified => "Modifié",
        FileChangeKind.Deleted => "Supprimé",
        FileChangeKind.Renamed => "Renommé",
        FileChangeKind.Untracked => "Non suivi",
        FileChangeKind.Conflicted => "En conflit",
        _ => kind.ToString(),
    };

    private static string DescribeRef(RepositorySnapshot snapshot) =>
        snapshot.Branch ?? $"(detached @ {Short(snapshot.HeadCommit)})";

    private static string Short(string? commit) => commit switch
    {
        null => "(aucun commit)",
        { Length: > 7 } => commit[..7],
        _ => commit,
    };
}
