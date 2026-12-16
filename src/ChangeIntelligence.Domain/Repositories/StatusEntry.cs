namespace ChangeIntelligence.Domain.Repositories;

/// <summary>Nature d'un changement de fichier tel que rapporté par <c>git status</c>.</summary>
public enum FileChangeKind
{
    Modified,
    Added,
    Deleted,
    Renamed,
    Untracked,
    Conflicted,
}

/// <summary>
/// Empreinte légère d'un fichier, lue dans ses métadonnées (jamais dans son contenu).
/// Elle change à chaque enregistrement et permet de détecter une nouvelle modification
/// d'un fichier dont le statut Git est inchangé.
/// </summary>
public sealed record FileFingerprint(long Size, DateTimeOffset LastWriteUtc);

/// <summary>Une ligne du statut Git. Aucun contenu de fichier n'est conservé.</summary>
/// <param name="Path">Chemin relatif à la racine du dépôt, séparateur '/'.</param>
/// <param name="Kind">Nature du changement.</param>
/// <param name="OriginalPath">Ancien chemin pour un renommage, sinon null.</param>
/// <param name="Fingerprint">Empreinte du fichier ; null s'il n'existe plus, est un dossier ou n'a pas été lu.</param>
public sealed record StatusEntry(
    string Path,
    FileChangeKind Kind,
    string? OriginalPath = null,
    FileFingerprint? Fingerprint = null);
