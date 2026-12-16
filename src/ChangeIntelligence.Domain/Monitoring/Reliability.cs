namespace ChangeIntelligence.Domain.Monitoring;

/// <summary>
/// Fin d'une session de l'agent. Une session sans fin enregistrée est découverte au démarrage suivant :
/// plantage, arrêt forcé (gestionnaire des tâches) ou poste éteint sans fermeture de session. Ces cas ne
/// se distinguent pas, d'où « arrêt non propre » plutôt que « plantage ».
/// </summary>
public enum SessionEnd
{
    Clean,
    Unclean,
}

/// <summary>Une exécution de l'agent, du lancement à l'arrêt. Le dernier battement borne la fin d'un arrêt non propre.</summary>
public sealed record AgentSession(
    long Id,
    string Version,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset LastHeartbeatUtc,
    DateTimeOffset? EndedAtUtc,
    SessionEnd? End)
{
    public bool IsRunning => End is null;

    /// <summary>Durée connue : jusqu'à l'arrêt, ou jusqu'au dernier battement.</summary>
    public TimeSpan Duration => (EndedAtUtc ?? LastHeartbeatUtc) - StartedAtUtc;
}

public enum ProbeOutcome
{
    Succeeded,
    Failed,
    /// <summary>Git n'a pas répondu dans le délai (commandTimeoutSeconds) : disque lent, antivirus, dépôt énorme.</summary>
    TimedOut,
}

/// <summary>Résultat d'une collecte, avant agrégation par heure.</summary>
public sealed record ProbeSample(string RepositoryPath, DateTimeOffset AtUtc, ProbeOutcome Outcome, TimeSpan Duration);

/// <summary>
/// Collectes d'un dépôt agrégées sur une heure : une ligne par heure et par dépôt, au lieu d'une par cycle
/// (20 s × dépôts × 90 jours serait trop volumineux).
/// </summary>
public sealed record RepositoryHealthHour(
    long RepositoryId,
    string RepositoryName,
    DateTimeOffset HourUtc,
    int Probes,
    int Failures,
    int TimedOut,
    double TotalMs,
    double MaxMs);

/// <summary>Relevé quotidien du volume de l'historique, pour suivre sa croissance.</summary>
public sealed record StorageSample(DateOnly Date, long DatabaseBytes, long Snapshots, long Events, long Runs);
