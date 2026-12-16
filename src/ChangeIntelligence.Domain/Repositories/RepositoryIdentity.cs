namespace ChangeIntelligence.Domain.Repositories;

/// <summary>Identifie un dépôt par son chemin normalisé (racine de l'arbre de travail).</summary>
public sealed record RepositoryIdentity(string Path, string DisplayName);
