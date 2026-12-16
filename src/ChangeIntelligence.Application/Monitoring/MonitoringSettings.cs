using ChangeIntelligence.Domain.Risk;
using ChangeIntelligence.Domain.Rules;

namespace ChangeIntelligence.Application.Monitoring;

/// <summary>Paramètres de la surveillance, tirés de la configuration de l'agent.</summary>
/// <param name="Risk">Profil de l'analyse de risque ; null quand elle est désactivée.</param>
public sealed record MonitoringSettings(
    TimeSpan ScanInterval,
    TimeSpan CommandTimeout,
    int MaxConcurrentRepositories,
    RuleSet Rules,
    RiskProfile? Risk);
