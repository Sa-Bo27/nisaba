using System.Security.Cryptography;
using System.Text;

namespace ChangeIntelligence.Domain.Repositories;

/// <summary>État observé d'un dépôt à un instant donné.</summary>
public sealed record RepositorySnapshot
{
    private readonly IReadOnlyList<StatusEntry> _entries = [];

    public required string RepositoryPath { get; init; }

    public required DateTimeOffset CapturedAtUtc { get; init; }

    /// <summary>Branche courante ; null en detached HEAD.</summary>
    public string? Branch { get; init; }

    /// <summary>Commit pointé par HEAD ; null pour un dépôt sans commit initial.</summary>
    public string? HeadCommit { get; init; }

    /// <summary>Entrées du statut, triées par chemin pour un hash et une comparaison stables.</summary>
    public IReadOnlyList<StatusEntry> Entries
    {
        get => _entries;
        init => _entries = [.. value.OrderBy(e => e.Path, StringComparer.Ordinal)];
    }

    /// <summary>Risque des changements en cours (V0.4) ; null si non évalué. N'entre pas dans la comparaison.</summary>
    public Risk.RiskAssessment? Risk { get; init; }

    public bool IsDetached => Branch is null && HeadCommit is not null;

    public bool IsClean => _entries.Count == 0;

    /// <summary>
    /// Empreinte SHA-256 du statut Git : deux statuts identiques ont la même empreinte.
    /// Les <see cref="FileFingerprint"/> n'y entrent pas : elles décrivent les fichiers, pas le statut.
    /// </summary>
    public string StatusHash
    {
        get
        {
            var builder = new StringBuilder();
            foreach (var entry in _entries)
            {
                builder.Append(entry.Kind).Append('\t').Append(entry.Path).Append('\t').Append(entry.OriginalPath).Append('\n');
            }

            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
        }
    }
}
