namespace ChangeIntelligence.Application.Ports;

/// <summary>Collecte l'état courant d'un dépôt (branche, HEAD, fichiers modifiés), sans le modifier.</summary>
public interface IRepositoryProbe
{
    Task<ProbeResult> ProbeAsync(string repositoryPath, CancellationToken cancellationToken);
}
