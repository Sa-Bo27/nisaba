using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Digests;

namespace ChangeIntelligence.Application.Digests;

/// <summary>Résultat d'un export vers le client mail.</summary>
/// <param name="Opened">false si le fichier a été créé mais qu'aucune application n'a pu l'ouvrir.</param>
public sealed record DigestExportResult(bool Found, IReadOnlyList<string> Errors, string? FileName = null, bool Opened = false);

/// <summary>Modification d'un brouillon par l'utilisateur, puis export en brouillon d'email (.eml) ouvert dans le client mail.</summary>
public sealed class DigestService(
    IDigestStore store,
    IMailDraftExporter exporter,
    IFileLauncher launcher,
    DigestPreviewService previews,
    DigestSettings settings,
    TimeProvider timeProvider)
{
    /// <summary>
    /// Aperçu du réessai d'un dépôt : mêmes paramètres que le rapport d'origine (période, langue, code inclus ou non),
    /// pour ce seul dépôt. Comme pour un nouveau rapport, l'utilisateur voit le texte exact avant de lancer.
    /// </summary>
    /// <returns>null si le rapport ou le dépôt est introuvable.</returns>
    public async Task<DigestPreview?> PrepareRetryAsync(long id, long repositoryId, CancellationToken cancellationToken)
    {
        var digest = await store.GetDigestAsync(id, cancellationToken).ConfigureAwait(false);
        if (digest?.Draft is null || digest.Draft.Sections.All(s => s.RepositoryId != repositoryId))
        {
            return null;
        }

        var request = new DigestRequest(digest.Period, [repositoryId], digest.IncludedCode, digest.Language);
        return await previews.PrepareAsync(request, cancellationToken, new DigestRetryTarget(id, repositoryId)).ConfigureAwait(false);
    }

    /// <returns>Le rapport mis à jour, ou null s'il est introuvable ; erreurs de validation sinon.</returns>
    public async Task<(DigestRecord? Digest, IReadOnlyList<string> Errors)> SaveEditsAsync(
        long id, string subject, string overview, IReadOnlyList<SectionEdit> edits, CancellationToken cancellationToken)
    {
        var digest = await store.GetDigestAsync(id, cancellationToken).ConfigureAwait(false);
        if (digest?.Draft is null)
        {
            return (null, []);
        }

        var updated = digest.Draft.WithEdits(subject, overview, edits);
        var errors = updated.Validate();
        if (errors.Count > 0)
        {
            return (digest, errors);
        }

        var now = timeProvider.GetUtcNow();
        await store.UpdateDraftAsync(id, updated, now, cancellationToken).ConfigureAwait(false);
        return (digest with { Draft = updated, EditedAtUtc = now }, []);
    }

    /// <summary>
    /// Crée le brouillon d'email à partir du texte enregistré (validé par l'utilisateur) et l'ouvre dans le client mail.
    /// L'envoi reste une action de l'utilisateur dans son client : l'agent ne contacte aucun serveur.
    /// </summary>
    public async Task<DigestExportResult> ExportAsync(long id, IEnumerable<string>? to, IEnumerable<string>? cc, CancellationToken cancellationToken)
    {
        var digest = await store.GetDigestAsync(id, cancellationToken).ConfigureAwait(false);
        if (digest?.Draft is null)
        {
            return new DigestExportResult(false, []);
        }

        var recipients = EmailRecipients.Parse(to, cc, out var recipientErrors);
        var errors = recipientErrors.Concat(digest.Draft.Validate()).ToList();
        if (recipients is null || errors.Count > 0)
        {
            return new DigestExportResult(true, errors);
        }

        var content = DigestEmailComposer.Compose(digest.Draft, digest.Period, digest.Language, settings.SubjectPrefix);
        var now = timeProvider.GetUtcNow();
        var path = await exporter.ExportAsync(content, recipients, $"digest-{id}-{now.UtcDateTime:yyyyMMdd-HHmmss}", cancellationToken).ConfigureAwait(false);
        var opened = launcher.Open(path);

        await store.MarkExportedAsync(id, now, recipients.To.Count + recipients.Cc.Count, cancellationToken).ConfigureAwait(false);
        if (settings.RememberRecipients)
        {
            await store.RememberRecipientsAsync(recipients.All, digest.RepositoryIds, now, cancellationToken).ConfigureAwait(false);
        }

        return new DigestExportResult(true, [], Path.GetFileName(path), opened);
    }
}
