namespace ChangeIntelligence.Agent.Platform;

/// <summary>
/// Démarrage automatique sous macOS (D34) : agent launchd de l'utilisateur, créé par <c>install.sh</c> dans
/// <c>~/Library/LaunchAgents</c>. Le nom et l'emplacement doivent rester ceux des scripts d'installation.
/// </summary>
public static class MacLaunchAgent
{
    public const string Label = "io.github.sa-bo27.nisaba";

    /// <summary>Dossier des agents launchd, remplaçable pour les tests comme dans les scripts.</summary>
    public const string DirectoryVariable = "NISABA_LAUNCH_AGENTS_DIR";

    public static string PlistPath()
    {
        var directory = Environment.GetEnvironmentVariable(DirectoryVariable);
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents");
        }

        return Path.Combine(directory, Label + ".plist");
    }
}
