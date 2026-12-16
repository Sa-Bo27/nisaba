using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ChangeIntelligence.Infrastructure.Ai.Http;

namespace ChangeIntelligence.Agent.Configuration;

/// <summary>
/// Section « ai » de config.json (V0.5) : modèle local Ollama pour les rapports d'activité. Désactivée par défaut.
/// L'adresse doit être locale (aucune dérogation) : ni l'historique ni le code ne quittent le poste.
/// </summary>
public sealed partial record AiOptions
{
    public bool Enabled { get; init; }

    public string Endpoint { get; init; } = "http://127.0.0.1:11434";

    public string Model { get; init; } = "llama3.2:3b";

    /// <summary>Taille du contexte demandée à Ollama (num_ctx) : la valeur par défaut d'Ollama est trop petite pour un historique.</summary>
    public int ContextTokens { get; init; } = 8_192;

    /// <summary>Longueur maximale d'une réponse (num_predict).</summary>
    public int MaxOutputTokens { get; init; } = 1_024;

    /// <summary>Délai d'une réponse du modèle (un dépôt).</summary>
    public int StepTimeoutSeconds { get; init; } = 180;

    /// <summary>Délai d'un rapport complet.</summary>
    public int JobTimeoutSeconds { get; init; } = 900;

    /// <summary>Appels simultanés au modèle (Ollama les traite de toute façon un par un sur un poste ordinaire).</summary>
    public int MaxParallelRequests { get; init; } = 1;

    /// <summary>Code envoyé au total quand l'utilisateur coche « inclure le code » ; 0 = jamais de code.</summary>
    public int MaxCodeBytes { get; init; } = 32_768;

    public int MaxFileBytes { get; init; } = 8_192;

    public int MaxCommitsPerRepository { get; init; } = 200;

    public IEnumerable<string> Validate()
    {
        if (LoopbackHttpClient.Validate(Endpoint) is { } endpointError)
        {
            yield return $"ai.endpoint « {Endpoint} » refusé : {endpointError}.";
        }

        if (!ModelName().IsMatch(Model))
        {
            yield return $"ai.model « {Model} » invalide (ex. llama3.2:3b).";
        }

        foreach (var (name, value, min, max) in new[]
        {
            ("ai.contextTokens", ContextTokens, 2_048, 131_072),
            ("ai.maxOutputTokens", MaxOutputTokens, 128, 8_192),
            ("ai.stepTimeoutSeconds", StepTimeoutSeconds, 10, 1_800),
            ("ai.jobTimeoutSeconds", JobTimeoutSeconds, 30, 7_200),
            ("ai.maxParallelRequests", MaxParallelRequests, 1, 4),
            ("ai.maxCodeBytes", MaxCodeBytes, 0, 262_144),
            ("ai.maxFileBytes", MaxFileBytes, 256, 65_536),
            ("ai.maxCommitsPerRepository", MaxCommitsPerRepository, 10, 2_000),
        })
        {
            if (value < min || value > max)
            {
                yield return $"{name} = {value} : attendu entre {min} et {max}.";
            }
        }
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._:/-]{0,99}$")]
    private static partial Regex ModelName();
}

/// <summary>Section « digest » de config.json : conservation des rapports et préparation des emails.</summary>
public sealed record DigestOptions
{
    /// <summary>Ancienne clé, remplacée par <c>retention.digestDays</c> (acceptée tant que la nouvelle est absente).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? RetentionDays { get; init; }

    /// <summary>Mémorise localement les adresses utilisées pour les proposer la fois suivante.</summary>
    public bool RememberRecipients { get; init; } = true;

    /// <summary>Préfixe de l'objet de l'email (vide : aucun).</summary>
    public string SubjectPrefix { get; init; } = "[Nisaba]";

    public IEnumerable<string> Validate()
    {
        if (RetentionDays is { } days && days is < 1 or > 3_650)
        {
            yield return $"digest.retentionDays = {RetentionDays} : attendu entre 1 et 3650.";
        }

        if (SubjectPrefix.Length > 40 || SubjectPrefix.Any(char.IsControl))
        {
            yield return "digest.subjectPrefix : 40 caractères au plus, sans retour à la ligne.";
        }
    }
}
