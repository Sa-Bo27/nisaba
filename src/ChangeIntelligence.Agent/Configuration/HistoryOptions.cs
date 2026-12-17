using ChangeIntelligence.Application.Monitoring;

namespace ChangeIntelligence.Agent.Configuration;

/// <summary>Section « history » de config.json : import de l'historique Git au premier passage (D35).</summary>
public sealed record HistoryOptions
{
    /// <summary>Profondeur de l'import, en jours (90 : la plus longue période d'un rapport). 0 le désactive.</summary>
    public int ImportDays { get; init; } = HistoryImportSettings.Default.Days;

    /// <summary>Nombre maximal de commits importés par dépôt, les plus récents.</summary>
    public int MaxCommits { get; init; } = HistoryImportSettings.Default.MaxCommits;

    public HistoryImportSettings ToSettings() => new(ImportDays, MaxCommits);

    /// <param name="eventDays">Conservation effective des événements : un commit importé plus ancien serait aussitôt purgé.</param>
    public IReadOnlyList<string> Validate(int eventDays)
    {
        var errors = new List<string>();
        if (ImportDays < 0 || ImportDays > 365)
        {
            errors.Add($"history.importDays = {ImportDays} : attendu entre 0 (désactivé) et 365.");
        }
        else if (ImportDays > eventDays)
        {
            errors.Add($"history.importDays ({ImportDays}) dépasse retention.eventDays ({eventDays}) : les commits importés seraient aussitôt purgés.");
        }

        if (MaxCommits < 1 || MaxCommits > 5000)
        {
            errors.Add($"history.maxCommits = {MaxCommits} : attendu entre 1 et 5000.");
        }

        return errors;
    }
}
