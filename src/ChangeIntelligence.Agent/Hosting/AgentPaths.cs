using ChangeIntelligence.Agent.Cli;
using ChangeIntelligence.Domain.Common;

namespace ChangeIntelligence.Agent.Hosting;

/// <summary>Emplacements des fichiers de l'agent, tous dans le profil utilisateur.</summary>
public sealed record AgentPaths(string Root)
{
    /// <summary>Permet de déplacer toutes les données (tests, développement).</summary>
    public const string HomeVariable = "NISABA_HOME";

    public string ConfigFile => Path.Combine(Root, "config.json");

    public string DataDirectory => Path.Combine(Root, "data");

    public string DatabaseFile => Path.Combine(DataDirectory, "changes.db");

    public string LogsDirectory => Path.Combine(Root, "logs");

    /// <summary>Verrou d'instance unique, présent tant que l'agent tourne.</summary>
    public string LockFile => Path.Combine(Root, "agent.lock");

    /// <summary>Copie du dernier rapport --diagnostics, lisible même sans terminal.</summary>
    public string DiagnosticsReport => Path.Combine(Root, "diagnostics.txt");

    /// <summary>Copie du dernier rapport --report.</summary>
    public string PilotReport => Path.Combine(Root, "report.txt");

    /// <summary>Jeton d'accès à l'interface locale ; protégé par les droits du profil utilisateur.</summary>
    public string UiTokenFile => Path.Combine(Root, "ui-token");

    /// <summary>Adresse réelle de l'interface, écrite par l'agent au démarrage (le port peut varier).</summary>
    public string UiEndpointFile => Path.Combine(Root, "ui.json");

    /// <summary>Brouillons d'email (.eml) ouverts dans le client mail ; supprimés après un jour.</summary>
    public string OutboxDirectory => Path.Combine(Root, "outbox");

    /// <summary>Modèle Serilog : un fichier par jour, ex. agent-20261022.log.</summary>
    public string LogFilePattern => Path.Combine(LogsDirectory, "agent-.log");

    public static AgentPaths FromEnvironment()
    {
        var home = Environment.GetEnvironmentVariable(HomeVariable);
        return new AgentPaths(PathUtilities.Normalize(
            string.IsNullOrWhiteSpace(home) ? @"%LOCALAPPDATA%\Nisaba" : home));
    }

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }
}
