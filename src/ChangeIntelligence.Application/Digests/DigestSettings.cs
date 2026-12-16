using ChangeIntelligence.Domain.Digests;

namespace ChangeIntelligence.Application.Digests;

/// <summary>Paramètres des rapports d'activité, tirés des sections « ai » et « digest » de la configuration.</summary>
public sealed record DigestSettings
{
    public string Model { get; init; } = "llama3.2:3b";

    /// <summary>Code (diffs) envoyé au modèle au total, réparti entre les dépôts du rapport.</summary>
    public int MaxCodeBytes { get; init; } = 32_768;

    public int MaxFileBytes { get; init; } = 8_192;

    public DigestPromptLimits PromptLimits { get; init; } = DigestPromptLimits.Default;

    public int MaxRepositories { get; init; } = 20;

    public TimeSpan PreviewLifetime { get; init; } = TimeSpan.FromMinutes(10);

    public TimeSpan JobTimeout { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>Jobs terminés gardés en mémoire pour l'affichage de la progression.</summary>
    public TimeSpan FinishedJobLifetime { get; init; } = TimeSpan.FromMinutes(30);

    public string? SubjectPrefix { get; init; } = "[Nisaba]";

    public bool RememberRecipients { get; init; } = true;

    /// <summary>Motifs des fichiers dont le code n'est jamais envoyé (ceux de la règle « fichier sensible »).</summary>
    public IReadOnlyList<string> SensitivePatterns { get; init; } = Domain.Rules.RuleSet.DefaultSensitivePatterns;
}
