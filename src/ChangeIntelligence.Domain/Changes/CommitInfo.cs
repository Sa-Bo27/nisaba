namespace ChangeIntelligence.Domain.Changes;

/// <summary>Un commit tel que l'affiche l'interface : identifiant, auteur (nom seul, sans e-mail), date et message complet.</summary>
public sealed record CommitInfo(string Sha, string Author, DateTimeOffset AuthoredAtUtc, string Message)
{
    /// <summary>Première ligne du message.</summary>
    public string Subject => Message.Split('\n', 2)[0].TrimEnd('\r');
}

/// <summary>Commits arrivés avec un nouveau HEAD, du plus récent au plus ancien.</summary>
/// <param name="Truncated">Vrai s'il y en avait plus que la limite (ex. un pull de 50 commits).</param>
public sealed record CommitLog(IReadOnlyList<CommitInfo> Commits, bool Truncated)
{
    /// <summary>Nombre maximal de commits conservés par événement.</summary>
    public const int MaxCommits = 20;

    /// <summary>Au-delà, le message est tronqué (un message de commit n'est pas un document).</summary>
    public const int MaxMessageLength = 20_000;
}
