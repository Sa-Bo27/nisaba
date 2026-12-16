namespace ChangeIntelligence.Application.Maintenance;

/// <summary>
/// Durées de conservation de l'historique (D30), en jours. Règles qui ne perdent rien d'utile :
/// le dernier snapshot de chaque dépôt (base de comparaison du scan suivant), les alertes non acquittées et
/// les événements qu'elles citent ne sont jamais supprimés, quelle que soit leur ancienneté.
/// </summary>
public sealed record RetentionPolicy(
    int EventDays,
    int SnapshotDays,
    int RunDays,
    int AcknowledgedAlertDays,
    int DigestDays,
    int ReliabilityDays)
{
    public static RetentionPolicy Default { get; } = new(365, 30, 30, 180, 90, 90);
}
