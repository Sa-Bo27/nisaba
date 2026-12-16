using System.Net.Mail;

namespace ChangeIntelligence.Domain.Digests;

/// <summary>Destinataires validés d'un email (adresses seules, sans nom affiché, dédoublonnées).</summary>
public sealed record EmailRecipients(IReadOnlyList<string> To, IReadOnlyList<string> Cc)
{
    public const int MaxRecipients = 50;

    public IEnumerable<string> All => To.Concat(Cc);

    /// <summary>Valide les adresses saisies ; renvoie null et les erreurs si l'une est refusée.</summary>
    public static EmailRecipients? Parse(IEnumerable<string>? to, IEnumerable<string>? cc, out IReadOnlyList<string> errors)
    {
        var problems = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var toList = Collect(to, seen, problems);
        var ccList = Collect(cc, seen, problems);

        if (toList.Count == 0)
        {
            problems.Add("au moins un destinataire est requis dans « À »");
        }

        if (toList.Count + ccList.Count > MaxRecipients)
        {
            problems.Add($"au plus {MaxRecipients} destinataires");
        }

        errors = problems;
        return problems.Count == 0 ? new EmailRecipients(toList, ccList) : null;
    }

    /// <summary>Adresse simple « nom@domaine.ext » : pas de nom affiché, d'espace, de guillemet ni de caractère de contrôle.</summary>
    public static bool IsValidAddress(string address)
    {
        if (address.Length is 0 or > 254 || address.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '"' or '<' or '>' or ',' or ';' or '(' or ')' or '[' or ']' or '\\'))
        {
            return false;
        }

        var at = address.LastIndexOf('@');
        if (at <= 0 || at != address.IndexOf('@') || at == address.Length - 1)
        {
            return false;
        }

        var domain = address[(at + 1)..];
        if (!domain.Contains('.') || domain.StartsWith('.') || domain.EndsWith('.') || domain.Contains(".."))
        {
            return false;
        }

        return MailAddress.TryCreate(address, out var parsed) && parsed.Address == address && parsed.DisplayName.Length == 0;
    }

    private static List<string> Collect(IEnumerable<string>? values, HashSet<string> seen, List<string> problems)
    {
        var result = new List<string>();
        foreach (var raw in values ?? [])
        {
            var address = raw?.Trim() ?? string.Empty;
            if (address.Length == 0)
            {
                continue;
            }

            if (!IsValidAddress(address))
            {
                problems.Add($"adresse invalide : « {Printable(address)} »");
            }
            else if (seen.Add(address))
            {
                result.Add(address);
            }
        }

        return result;
    }

    private static string Printable(string value)
    {
        var cleaned = new string([.. value.Select(c => char.IsControl(c) ? '?' : c)]);
        return cleaned.Length > 80 ? cleaned[..80] + "…" : cleaned;
    }
}
