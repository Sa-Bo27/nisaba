using ChangeIntelligence.Agent.Cli;
using ChangeIntelligence.Agent.Hosting;
using ChangeIntelligence.Agent.Platform;
using ChangeIntelligence.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace ChangeIntelligence.Agent.Tests;

public sealed class MaintenanceTests : IDisposable
{
    private readonly AgentPaths _paths = new(Path.Combine(Path.GetTempPath(), "ci-tests", "maintenance-" + Guid.NewGuid().ToString("N")));

    public MaintenanceTests() => _paths.EnsureDirectories();

    public void Dispose()
    {
        SqliteChangeStore.ReleaseAllConnections();
        Directory.Delete(_paths.Root, recursive: true);
    }

    private async Task<string> UpgradeFromV7Async()
    {
        await SqliteChangeStore.OpenAsync(_paths.DatabaseFile);
        SqliteChangeStore.ReleaseAllConnections();
        await using (var connection = new SqliteConnection($"Data Source={_paths.DatabaseFile};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE Repository DROP COLUMN HistoryImportedAtUtc; DROP INDEX IX_Alert_Event; PRAGMA user_version = 7;";
            await command.ExecuteNonQueryAsync();
        }

        var store = await SqliteChangeStore.OpenAsync(_paths.DatabaseFile);
        SqliteChangeStore.ReleaseAllConnections();
        return store.LastBackup!;
    }

    [Fact]
    public void Version_FirstLineIsStable_ForTheScripts()
    {
        var output = new StringWriter();

        Assert.Equal(0, Maintenance.WriteVersion(output));

        var lines = output.ToString().Split(Environment.NewLine);
        Assert.Matches(@"^Nisaba \d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$", lines[0]);
        Assert.Contains($"v{SqliteChangeStore.LatestSchemaVersion}", lines[2]);
    }

    [Fact]
    public async Task ListThenRestoreLatest_PutsThePreviousSchemaBack()
    {
        var backup = await UpgradeFromV7Async();
        var list = new StringWriter();
        Maintenance.ListBackups(_paths, list);
        Assert.Contains(Path.GetFileName(backup), list.ToString());

        var output = new StringWriter();
        Assert.Equal(0, await Maintenance.RestoreAsync(_paths, "latest", output));

        Assert.Contains("Base restaurée", output.ToString());
        Assert.Equal(7, (await DatabaseBackups.CheckAsync(_paths.DatabaseFile)).SchemaVersion);
    }

    [Fact]
    public async Task Restore_IsRefused_WhileTheAgentRuns()
    {
        var backup = await UpgradeFromV7Async();
        using var running = SingleInstanceLock.TryAcquire(_paths.LockFile);

        var output = new StringWriter();
        Assert.Equal(4, await Maintenance.RestoreAsync(_paths, backup, output));
        Assert.Contains("en cours d'exécution", output.ToString());
        Assert.Equal(SqliteChangeStore.LatestSchemaVersion, (await DatabaseBackups.CheckAsync(_paths.DatabaseFile)).SchemaVersion);
    }

    [Fact]
    public async Task Backup_ThenRestoreThatFile_WorksWhileTheStoreIsOpen()
    {
        await SqliteChangeStore.OpenAsync(_paths.DatabaseFile);
        var file = Path.Combine(_paths.Root, "sauvegarde.db");

        var output = new StringWriter();
        Assert.Equal(0, await Maintenance.BackupAsync(_paths, file, output));
        Assert.Contains("Base sauvegardée", output.ToString());
        Assert.Equal(Maintenance.RestoreFailed, await Maintenance.BackupAsync(_paths, file, output));

        SqliteChangeStore.ReleaseAllConnections();
        Assert.Equal(0, await Maintenance.RestoreAsync(_paths, file, output));
    }

    [Fact]
    public async Task Restore_WithoutBackup_Fails()
    {
        var output = new StringWriter();

        Assert.Equal(Maintenance.RestoreFailed, await Maintenance.RestoreAsync(_paths, "latest", output));
        Assert.Equal(Maintenance.RestoreFailed, await Maintenance.RestoreAsync(_paths, Path.Combine(_paths.Root, "absent.db"), output));
    }
}
