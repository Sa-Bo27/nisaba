using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Digests;
using MimeKit;

namespace ChangeIntelligence.Infrastructure.Mail;

/// <summary>
/// Écrit un brouillon d'email (.eml) marqué « non envoyé » (<c>X-Unsent: 1</c>) avec MimeKit : Outlook l'ouvre en
/// fenêtre de rédaction, l'utilisateur vérifie puis clique Envoyer. L'agent ne contacte aucun serveur de messagerie
/// et ne connaît aucun identifiant ; l'expéditeur est le compte par défaut du client (pas d'en-tête From).
/// </summary>
/// <remarks>
/// Les valeurs reçues sont déjà validées par le domaine (adresses seules, objet sans retour à la ligne) et sont
/// revérifiées ici avant d'atteindre un en-tête. MimeKit se charge de l'encodage (objet RFC 2047, corps en 7 bits).
/// </remarks>
public sealed class EmlDraftWriter(string outboxDirectory, TimeProvider timeProvider) : IMailDraftExporter
{
    private static readonly FormatOptions EmlFormat = CreateFormat();

    public string OutboxDirectory { get; } = outboxDirectory;

    public async Task<string> ExportAsync(EmailContent content, EmailRecipients recipients, string fileStem, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(OutboxDirectory);
        var path = Path.Combine(OutboxDirectory, SafeFileName(fileStem) + ".eml");
        var message = Build(content, recipients, timeProvider.GetUtcNow());

        await using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        await message.WriteToAsync(EmlFormat, stream, cancellationToken).ConfigureAwait(false);
        return path;
    }

    /// <summary>Supprime les brouillons plus anciens que <paramref name="maxAge"/> : le client mail en a gardé sa copie.</summary>
    public int Purge(TimeSpan maxAge)
    {
        if (!Directory.Exists(OutboxDirectory))
        {
            return 0;
        }

        var limit = timeProvider.GetUtcNow().UtcDateTime - maxAge;
        var deleted = 0;
        foreach (var file in Directory.EnumerateFiles(OutboxDirectory, "*.eml"))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < limit)
                {
                    File.Delete(file);
                    deleted++;
                }
            }
            catch (IOException)
            {
                // Ouvert par le client mail : supprimé au prochain passage.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return deleted;
    }

    public static MimeMessage Build(EmailContent content, EmailRecipients recipients, DateTimeOffset date)
    {
        var message = new MimeMessage();
        // Pas d'identifiant de message (il contiendrait le nom du poste) : le client mail en crée un à l'envoi.
        message.Headers.Remove(HeaderId.MessageId);
        message.Headers.Add("X-Unsent", "1");
        message.To.AddRange(recipients.To.Select(Mailbox));
        message.Cc.AddRange(recipients.Cc.Select(Mailbox));
        message.Subject = RequireHeaderText(content.Subject);
        message.Date = date;
        message.Body = new BodyBuilder { TextBody = Crlf(content.PlainText), HtmlBody = content.Html }.ToMessageBody();
        // Encodage de transfert sûr pour tout client (base64 / quoted-printable), quel que soit le texte.
        message.Prepare(EncodingConstraint.SevenBit);
        // MimeKit écrit un « From: » vide par défaut : sans en-tête, le client mail prend le compte par défaut.
        message.Headers.Remove(HeaderId.From);
        return message;
    }

    /// <summary>Texte du brouillon, tel qu'écrit dans le fichier (tests, diagnostic).</summary>
    public static string ToText(MimeMessage message)
    {
        using var stream = new MemoryStream();
        message.WriteTo(EmlFormat, stream);
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    private static MailboxAddress Mailbox(string address) =>
        EmailRecipients.IsValidAddress(address)
            ? new MailboxAddress(string.Empty, address)
            : throw new ArgumentException("Adresse refusée dans un en-tête.", nameof(address));

    private static string RequireHeaderText(string value) =>
        value.Any(char.IsControl) ? throw new ArgumentException("Caractère de contrôle refusé dans un en-tête.", nameof(value)) : value;

    private static string Crlf(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);

    private static FormatOptions CreateFormat()
    {
        var options = FormatOptions.Default.Clone();
        // Fins de ligne CRLF, celles qu'attend Outlook pour un .eml.
        options.NewLineFormat = NewLineFormat.Dos;
        return options;
    }

    private static string SafeFileName(string stem)
    {
        var cleaned = new string([.. stem.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-')]);
        return cleaned.Length is 0 or > 100 ? "digest" : cleaned;
    }
}
