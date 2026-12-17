using ChangeIntelligence.Agent.Cli;
using ChangeIntelligence.Agent.Hosting;

namespace ChangeIntelligence.Agent.Tests;

public sealed class DiagnosticsTests : IDisposable
{
    private readonly AgentPaths _paths = new(Path.Combine(Path.GetTempPath(), "ci-tests", "diag-" + Guid.NewGuid().ToString("N")));

    public DiagnosticsTests() => _paths.EnsureDirectories();

    public void Dispose() => Directory.Delete(_paths.Root, recursive: true);

    private async Task<(int ExitCode, string Output)> Run()
    {
        using var output = new StringWriter();
        var exitCode = await Diagnostics.RunAsync(_paths, output);
        return (exitCode, output.ToString());
    }

    [Fact]
    public async Task HealthyInstallation_ReportsOk()
    {
        File.WriteAllText(_paths.ConfigFile, $$"""{ "roots": [{{System.Text.Json.JsonSerializer.Serialize(_paths.Root)}}] }""");

        var (exitCode, output) = await Run();

        Assert.Equal(0, exitCode);
        Assert.Contains("git version", output);
        Assert.Contains("Configuration : valide", output);
        Assert.Contains("Dépôts découverts : 0", output);
        Assert.Contains("État : OK", output);
    }

    [Fact]
    public async Task LaunchAgentLine_OnMacOSOnly_WithoutAffectingHealth()
    {
        File.WriteAllText(_paths.ConfigFile, $$"""{ "roots": [{{System.Text.Json.JsonSerializer.Serialize(_paths.Root)}}] }""");
        var launchAgents = Path.Combine(_paths.Root, "LaunchAgents");
        Directory.CreateDirectory(launchAgents);
        Environment.SetEnvironmentVariable(Platform.MacLaunchAgent.DirectoryVariable, launchAgents);
        try
        {
            var (exitCode, output) = await Run();
            Assert.Equal(0, exitCode);
            if (!OperatingSystem.IsMacOS())
            {
                Assert.DoesNotContain("Démarrage    :", output);
                return;
            }

            Assert.Contains("pas de démarrage automatique", output);
            File.WriteAllText(Platform.MacLaunchAgent.PlistPath(), "<plist/>");
            (exitCode, output) = await Run();
            Assert.Equal(0, exitCode);
            Assert.Contains($"{Platform.MacLaunchAgent.Label}.plist (présent)", output);
        }
        finally
        {
            Environment.SetEnvironmentVariable(Platform.MacLaunchAgent.DirectoryVariable, null);
        }
    }

    [Fact]
    public async Task MissingGit_ReportsProblem()
    {
        File.WriteAllText(_paths.ConfigFile, """{ "gitExecutable": "git-introuvable-xyz" }""");

        var (exitCode, output) = await Run();

        Assert.Equal(1, exitCode);
        Assert.Contains("INTROUVABLE", output);
    }

    [Fact]
    public async Task InvalidConfiguration_ReportsProblem()
    {
        File.WriteAllText(_paths.ConfigFile, """{ "scanIntervalSeconds": -1 }""");

        var (exitCode, output) = await Run();

        Assert.Equal(1, exitCode);
        Assert.Contains("INVALIDE", output);
        Assert.Contains("scanIntervalSeconds", output);
    }
}
