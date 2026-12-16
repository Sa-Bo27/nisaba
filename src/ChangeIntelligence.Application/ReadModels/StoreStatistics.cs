namespace ChangeIntelligence.Application.ReadModels;

/// <summary>Volumes de l'historique local (diagnostics, état de l'agent).</summary>
public sealed record StoreStatistics(int SchemaVersion, long Repositories, long Snapshots, long Events, long Runs);
