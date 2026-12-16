using System.Text.Json.Serialization;
using ChangeIntelligence.Application.Maintenance;

namespace ChangeIntelligence.Agent.Configuration;

/// <summary>
/// Section « retention » de config.json (D30) : combien de jours chaque donnée est conservée.
/// Une clé absente prend la valeur par défaut. Les anciennes clés <c>logRetentionDays</c> et
/// <c>digest.retentionDays</c> restent acceptées (avec un avertissement) quand la nouvelle est absente.
/// </summary>
public sealed record RetentionOptions
{
    public const int DefaultLogDays = 14;

    /// <summary>Valeurs écrites dans un config.json neuf : toutes les durées sont visibles et modifiables.</summary>
    public static RetentionOptions Defaults { get; } = new()
    {
        EventDays = RetentionPolicy.Default.EventDays,
        SnapshotDays = RetentionPolicy.Default.SnapshotDays,
        RunDays = RetentionPolicy.Default.RunDays,
        AcknowledgedAlertDays = RetentionPolicy.Default.AcknowledgedAlertDays,
        DigestDays = RetentionPolicy.Default.DigestDays,
        LogDays = DefaultLogDays,
        ReliabilityDays = RetentionPolicy.Default.ReliabilityDays,
    };

    /// <summary>Événements (commits, branches, fichiers). Au moins 90 jours : la période maximale d'un rapport.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EventDays { get; init; }

    /// <summary>États successifs des dépôts. Le dernier de chaque dépôt est toujours gardé.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? SnapshotDays { get; init; }

    /// <summary>Bilans de cycle (environ 4 300 par jour). Au moins 30 jours : la période maximale de la vue Santé.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? RunDays { get; init; }

    /// <summary>Alertes acquittées. Une alerte ouverte n'est jamais supprimée.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? AcknowledgedAlertDays { get; init; }

    /// <summary>Rapports d'activité (texte des résumés).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? DigestDays { get; init; }

    /// <summary>Fichiers de log.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LogDays { get; init; }

    /// <summary>Métriques de fiabilité (sessions, santé des dépôts, relevés de volume).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ReliabilityDays { get; init; }

    /// <summary>Bornes de chaque durée : (clé, valeur, minimum, maximum).</summary>
    internal IEnumerable<(string Name, int? Value, int Min, int Max)> Bounds() =>
    [
        ("retention.eventDays", EventDays, 90, 3_650),
        ("retention.snapshotDays", SnapshotDays, 7, 3_650),
        ("retention.runDays", RunDays, 30, 365),
        ("retention.acknowledgedAlertDays", AcknowledgedAlertDays, 7, 3_650),
        ("retention.digestDays", DigestDays, 1, 3_650),
        ("retention.logDays", LogDays, 1, 365),
        ("retention.reliabilityDays", ReliabilityDays, 30, 365),
    ];
}
