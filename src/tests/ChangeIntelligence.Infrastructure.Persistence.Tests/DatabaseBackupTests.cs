using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Repositories;
using Microsoft.Data.Sqlite;

namespace ChangeIntelligence.Infrastructure.Persistence.Tests;

public sealed class DatabaseBackupTests : IDisposable
{
    private static readonly string Repo = Path.Combine(Path.GetTempPath(), "repos", "backup-alpha");

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ci-tests", "backup-" + Guid.NewGuid().ToString("N"));

    private string DatabasePath => Path.Combine(_directory, "changes.db");

    private string BackupDirectory => DatabaseBackups.DirectoryFor(DatabasePath);

    public void Dispose()
    {
        SqliteChangeStore.ReleaseAllConnections();
        Directory.Delete(_directory, recursive: true);
    }

    private static async Task ExecuteAsync(string path, string sql)
    {
        await using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Base à jour avec un événement, puis ramenée au schéma v7 (comme après une version 1.0.0 sans la migration 8).</summary>
    private async Task CreateV7DatabaseAsync()
    {
        var store = await SqliteChangeStore.OpenAsync(DatabasePath);
        await store.SaveRepositoriesAsync([new RepositoryIdentity(Repo, "backup-alpha")], DateTimeOffset.UtcNow, CancellationToken.None);
        await store.SaveObservationAsync(Repo, null,
            [new ChangeEvent(Repo, DateTimeOffset.UtcNow, EventType.FileModified, "Modifié", null, "Modified", "a.txt")], CancellationToken.None);
        SqliteChangeStore.ReleaseAllConnections();
        await ExecuteAsync(DatabasePath, "ALTER TABLE Repository DROP COLUMN HistoryImportedAtUtc; DROP INDEX IX_Alert_Event; PRAGMA user_version = 7;");
    }

    [Fact]
    public async Task NewDatabase_IsCreatedWithoutBackup()
    {
        var store = await SqliteChangeStore.OpenAsync(DatabasePath);

        Assert.Null(store.LastBackup);
        Assert.Empty(DatabaseBackups.List(BackupDirectory));
    }

    [Fact]
    public async Task Upgrade_BacksUpThePreviousSchema_Once()
    {
        await CreateV7DatabaseAsync();

        var upgraded = await SqliteChangeStore.OpenAsync(DatabasePath);
        var again = await SqliteChangeStore.OpenAsync(DatabasePath);

        var backup = Assert.Single(DatabaseBackups.List(BackupDirectory));
        Assert.Equal(upgraded.LastBackup, backup.Path);
        Assert.Null(again.LastBackup);
        Assert.Equal(7, backup.SchemaVersion);
        Assert.Equal(new BackupCheck(true, 7, null), await DatabaseBackups.CheckAsync(backup.Path));
    }

    [Fact]
    public async Task OnlyTheThreeLatestBackups_AreKept()
    {
        for (var i = 0; i < 5; i++)
        {
            SqliteChangeStore.ReleaseAllConnections();
            if (File.Exists(DatabasePath))
            {
                await ExecuteAsync(DatabasePath, "ALTER TABLE Repository DROP COLUMN HistoryImportedAtUtc; DROP INDEX IX_Alert_Event; PRAGMA user_version = 7;");
            }
            else
            {
                await CreateV7DatabaseAsync();
            }

            await SqliteChangeStore.OpenAsync(DatabasePath);
        }

        Assert.Equal(DatabaseBackups.Kept, DatabaseBackups.List(BackupDirectory).Count);
    }

    [Fact]
    public async Task FailedBackup_LeavesTheDatabaseUntouched()
    {
        await CreateV7DatabaseAsync();
        // Un fichier à la place du dossier des sauvegardes : la copie est impossible.
        File.WriteAllText(BackupDirectory, "occupé");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => SqliteChangeStore.OpenAsync(DatabasePath));

        Assert.Contains("n'a pas été modifiée", ex.Message);
        SqliteChangeStore.ReleaseAllConnections();
        await using var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        Assert.Equal(7L, await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Restore_PutsTheBackupBack_AndKeepsTheReplacedDatabase()
    {
        await CreateV7DatabaseAsync();
        var store = await SqliteChangeStore.OpenAsync(DatabasePath);
        await store.SaveObservationAsync(Repo, null,
            [new ChangeEvent(Repo, DateTimeOffset.UtcNow, EventType.FileModified, "Après la mise à jour", null, "Modified", "b.txt")], CancellationToken.None);

        var replaced = await DatabaseBackups.RestoreAsync(DatabasePath, store.LastBackup!, DateTimeOffset.UtcNow);

        Assert.True(File.Exists(replaced));
        Assert.Equal(new BackupCheck(true, 7, null), await DatabaseBackups.CheckAsync(DatabasePath));
        var reopened = await SqliteChangeStore.OpenAsync(DatabasePath);
        Assert.Single(await reopened.GetEventsAsync(DateTimeOffset.MinValue, 10, CancellationToken.None));
    }

    [Fact]
    public async Task Restore_RefusesInvalidFiles_WithoutTouchingTheDatabase()
    {
        var store = await SqliteChangeStore.OpenAsync(DatabasePath);
        SqliteChangeStore.ReleaseAllConnections(); // journal WAL reporté dans le fichier
        var original = File.ReadAllBytes(DatabasePath);

        var garbage = Path.Combine(_directory, "garbage.db");
        File.WriteAllText(garbage, "pas une base");
        var foreign = Path.Combine(_directory, "foreign.db");
        await ExecuteAsync(foreign, "CREATE TABLE Other (Id INTEGER); PRAGMA user_version = 3;");
        var newer = Path.Combine(_directory, "newer.db");
        File.Copy(DatabasePath, newer);
        await ExecuteAsync(newer, $"PRAGMA user_version = {SqliteChangeStore.LatestSchemaVersion + 1};");

        foreach (var (path, problem) in new[] { (garbage, "illisible"), (foreign, "pas une base"), (newer, "plus récent"), (Path.Combine(_directory, "absent.db"), "introuvable") })
        {
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseBackups.RestoreAsync(DatabasePath, path, DateTimeOffset.UtcNow));
            Assert.Contains(problem, ex.Message);
        }

        Assert.Equal(original, File.ReadAllBytes(DatabasePath));
        Assert.Null(store.LastBackup);
    }

    [Fact]
    public async Task ManualCopy_IncludesWritesStillInTheJournal_AndNeverOverwrites()
    {
        // Base ouverte (agent en marche) : les dernières écritures sont encore dans le journal WAL.
        var store = await SqliteChangeStore.OpenAsync(DatabasePath);
        await store.SaveObservationAsync(Repo, null,
            [new ChangeEvent(Repo, DateTimeOffset.UtcNow, EventType.FileModified, "Modifié", null, "Modified", "a.txt")], CancellationToken.None);
        var copy = Path.Combine(_directory, "copies", "manuelle.db");

        await DatabaseBackups.CopyAsync(DatabasePath, copy);

        Assert.Equal(new BackupCheck(true, SqliteChangeStore.LatestSchemaVersion, null), await DatabaseBackups.CheckAsync(copy));
        await using (var connection = new SqliteConnection($"Data Source={copy};Mode=ReadOnly;Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM ChangeEvent;";
            Assert.Equal(1L, await command.ExecuteScalarAsync());
        }

        var again = await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseBackups.CopyAsync(DatabasePath, copy));
        Assert.Contains("existe déjà", again.Message);
        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseBackups.CopyAsync(Path.Combine(_directory, "absente.db"), copy + "2"));
        Assert.Contains("Aucune base", missing.Message);
    }

    [Fact]
    public async Task NewerDatabase_ExplainsHowToGoBack()
    {
        await SqliteChangeStore.OpenAsync(DatabasePath);
        SqliteChangeStore.ReleaseAllConnections();
        await ExecuteAsync(DatabasePath, $"PRAGMA user_version = {SqliteChangeStore.LatestSchemaVersion + 1};");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => SqliteChangeStore.OpenAsync(DatabasePath));

        Assert.Contains("--restore-backup", ex.Message);
    }
}
