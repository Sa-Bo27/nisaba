using ChangeIntelligence.Application.Digests;
using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.AI;
using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Digests;
using ChangeIntelligence.Domain.Risk;
using Microsoft.Data.Sqlite;

namespace ChangeIntelligence.Infrastructure.Persistence.Tests;

public sealed class DigestStorageTests : IAsyncLifetime
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly string Repo = Path.Combine(Path.GetTempPath(), "repos", "digest-alpha");

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ci-tests", "digest-" + Guid.NewGuid().ToString("N"));
    private SqliteChangeStore _store = null!;

    private string DatabasePath => Path.Combine(_directory, "changes.db");

    public async Task InitializeAsync() => _store = await SqliteChangeStore.OpenAsync(DatabasePath);

    public Task DisposeAsync()
    {
        SqliteChangeStore.ReleaseAllConnections();
        Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }

    private async Task<long> RepositoryIdAsync() => (await _store.GetRepositoriesAsync(CancellationToken.None)).Single().Id;

    private static DigestDraft Draft(long repositoryId) => new(
        "Activité de la semaine",
        "Synthèse « accentuée ».",
        [new DigestSection(repositoryId, "digest-alpha", "Résumé", ["Point fort"], ["À vérifier"], new DigestStatistics(2, ["Alice"], 3, 10, 4, RiskLevel.Medium, false))]);

    private static DigestRecord Record(long repositoryId, DateTimeOffset createdAt) => new(
        0, createdAt, new DigestPeriod(T0.AddDays(-7), T0), [repositoryId], DigestLanguage.Fr, "llama3.2:3b", false, "abc123", 1200,
        DigestStatus.Draft, Draft(repositoryId), null, 4200,
        Steps: [new DigestStepRecord(repositoryId, "RepoSummarizer", DigestStepState.Succeeded, 4000, null)]);

    [Fact]
    public async Task Activity_ReturnsCommitAndBranchEvents_OfThePeriodOnly()
    {
        var log = new CommitLog([new CommitInfo("b2b2b2b2", "Alice", T0, "Ajoute la page")], false);
        var risk = new RiskAssessment(ChangeSetKind.Commit, 10, RiskLevel.Low, 1, 5, 1, [], [], [new ImpactedFile("src/a.cs", 5, 1, [])]);
        await _store.SaveObservationAsync(Repo, null,
        [
            new ChangeEvent(Repo, T0.AddDays(-10), EventType.NewCommit, "ancien", "a1a1a1a1", "a2a2a2a2"),
            new ChangeEvent(Repo, T0.AddDays(-1), EventType.NewCommit, "HEAD", "a2a2a2a2", "b2b2b2b2", Commits: log, Risk: risk),
            new ChangeEvent(Repo, T0.AddDays(-1), EventType.BranchChanged, "branche", "main", "feature/x"),
            new ChangeEvent(Repo, T0.AddDays(-1), EventType.FileModified, "fichier", FilePath: "src/a.cs"),
        ], CancellationToken.None);
        var id = await RepositoryIdAsync();

        var activity = Assert.Single(await _store.GetActivityAsync([id, 999], new DigestPeriod(T0.AddDays(-7), T0), CancellationToken.None));

        Assert.Equal(Repo, activity.RepositoryPath);
        Assert.Equal([EventType.NewCommit, EventType.BranchChanged], activity.Events.Select(e => e.Type));
        Assert.Equal("Ajoute la page", activity.Events[0].Commits!.Commits[0].Message);
        Assert.Equal(5, activity.Events[0].Risk!.Added);
    }

    [Fact]
    public async Task Digest_RoundTrips_WithItsDraftAndSteps()
    {
        await _store.SaveObservationAsync(Repo, null, [new ChangeEvent(Repo, T0, EventType.FirstObserved, "x")], CancellationToken.None);
        var repositoryId = await RepositoryIdAsync();

        var id = await _store.SaveDigestAsync(Record(repositoryId, T0), CancellationToken.None);
        var digest = await _store.GetDigestAsync(id, CancellationToken.None);

        Assert.NotNull(digest);
        Assert.Equal(DigestStatus.Draft, digest.Status);
        Assert.Equal("Synthèse « accentuée ».", digest.Draft!.Overview);
        Assert.Equal(RiskLevel.Medium, digest.Draft.Sections[0].Statistics.MaxRisk);
        Assert.Equal(["Alice"], digest.Draft.Sections[0].Statistics.Authors);
        Assert.Equal("RepoSummarizer", Assert.Single(digest.Steps!).Role);
        var item = Assert.Single(await _store.GetDigestsAsync(10, CancellationToken.None));
        Assert.Equal(["digest-alpha"], item.RepositoryNames);
        Assert.Equal("Activité de la semaine", item.Subject);
    }

    [Fact]
    public async Task Draft_CanBeEdited_ThenMarkedExported_ThenDeleted()
    {
        await _store.SaveObservationAsync(Repo, null, [new ChangeEvent(Repo, T0, EventType.FirstObserved, "x")], CancellationToken.None);
        var repositoryId = await RepositoryIdAsync();
        var id = await _store.SaveDigestAsync(Record(repositoryId, T0), CancellationToken.None);

        Assert.True(await _store.UpdateDraftAsync(id, Draft(repositoryId) with { Subject = "Corrigé" }, T0.AddMinutes(5), CancellationToken.None));
        Assert.True(await _store.MarkExportedAsync(id, T0.AddMinutes(6), 3, CancellationToken.None));
        var digest = (await _store.GetDigestAsync(id, CancellationToken.None))!;

        Assert.Equal("Corrigé", digest.Draft!.Subject);
        Assert.Equal(DigestStatus.Exported, digest.Status);
        Assert.Equal(3, digest.RecipientCount);
        Assert.True(await _store.DeleteDigestAsync(id, CancellationToken.None));
        Assert.Null(await _store.GetDigestAsync(id, CancellationToken.None));
    }

    [Fact]
    public async Task Prune_RemovesOnlyOldDigests()
    {
        await _store.SaveObservationAsync(Repo, null, [new ChangeEvent(Repo, T0, EventType.FirstObserved, "x")], CancellationToken.None);
        var repositoryId = await RepositoryIdAsync();
        await _store.SaveDigestAsync(Record(repositoryId, T0.AddDays(-100)), CancellationToken.None);
        var recent = await _store.SaveDigestAsync(Record(repositoryId, T0), CancellationToken.None);

        Assert.Equal(1, await _store.PruneDigestsAsync(T0.AddDays(-90), CancellationToken.None));
        Assert.Equal([recent], (await _store.GetDigestsAsync(10, CancellationToken.None)).Select(d => d.Id));
    }

    [Fact]
    public async Task Recipients_AreSuggestedForTheirRepositoriesFirst_AndCanBeForgotten()
    {
        var other = Path.Combine(Path.GetTempPath(), "repos", "digest-beta");
        await _store.SaveObservationAsync(Repo, null, [new ChangeEvent(Repo, T0, EventType.FirstObserved, "x")], CancellationToken.None);
        await _store.SaveObservationAsync(other, null, [new ChangeEvent(other, T0, EventType.FirstObserved, "x")], CancellationToken.None);
        var ids = (await _store.GetRepositoriesAsync(CancellationToken.None)).ToDictionary(r => r.Path, r => r.Id);

        await _store.RememberRecipientsAsync(["equipe@exemple.fr"], [ids[Repo]], T0, CancellationToken.None);
        await _store.RememberRecipientsAsync(["autre@exemple.fr"], [ids[other]], T0.AddHours(1), CancellationToken.None);
        // Même adresse, casse différente : une seule entrée, date mise à jour.
        await _store.RememberRecipientsAsync(["Equipe@Exemple.fr"], [ids[Repo]], T0.AddMinutes(30), CancellationToken.None);

        var suggestions = await _store.GetRecipientSuggestionsAsync([ids[Repo]], 10, CancellationToken.None);

        Assert.Equal(["equipe@exemple.fr", "autre@exemple.fr"], suggestions.Select(s => s.Address));
        Assert.True(await _store.ForgetRecipientAsync(suggestions[0].Id, CancellationToken.None));
        Assert.Equal(["autre@exemple.fr"], (await _store.GetRecipientSuggestionsAsync([ids[Repo]], 10, CancellationToken.None)).Select(s => s.Address));
    }

    [Fact]
    public async Task Job_KeepsItsPreviewOnlyWhileActive_AndFinishedJobsArePruned()
    {
        var preview = new DigestPreview("p1", T0, T0.AddMinutes(10),
            new DigestRequest(new DigestPeriod(T0.AddDays(-7), T0), [1], false, DigestLanguage.Fr), "llama3.2:3b",
            [new PreviewRepository(1, "alpha", "<<<DATA\ntexte\nDATA>>>", DigestStatistics.Empty, [new AiExclusion(".env", AiExclusionReason.Sensitive)], 0, false)],
            [], 20, "hash", new DigestRetryTarget(7, 1));
        var steps = new[] { new DigestJobStep(1, "alpha", DigestStepState.Pending, null, 0) };
        var queued = new DigestJobRecord("job-1", T0, DigestJobState.Queued, [1], preview, steps, null, null, null, null);

        await _store.SaveJobAsync(queued, CancellationToken.None);
        var loaded = Assert.Single(await _store.LoadJobsAsync(T0, CancellationToken.None));
        Assert.Equal("<<<DATA\ntexte\nDATA>>>", loaded.Preview!.Repositories[0].Text);
        Assert.Equal(AiExclusionReason.Sensitive, loaded.Preview.Repositories[0].Excluded[0].Reason);
        Assert.Equal(7, loaded.Preview.Retry!.DigestId);

        // Terminé : enregistré sans l'aperçu, même si on le lui passe encore.
        await _store.SaveJobAsync(queued with { State = DigestJobState.Succeeded, FinishedAtUtc = T0.AddMinutes(1), DigestId = 7 }, CancellationToken.None);
        var finished = Assert.Single(await _store.LoadJobsAsync(T0, CancellationToken.None));
        Assert.Null(finished.Preview);
        Assert.Equal(7, finished.DigestId);
        Assert.Empty(await _store.LoadJobsAsync(T0.AddMinutes(2), CancellationToken.None));
        Assert.Equal(1, await _store.PruneJobsAsync(T0.AddMinutes(2), CancellationToken.None));
    }

    [Fact]
    public async Task Schema_StoresNoPromptNorDiffColumn()
    {
        await using var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info('Digest') UNION ALL SELECT name FROM pragma_table_info('DigestStep');";
        var columns = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            columns.Add(reader.GetString(0));
        }

        Assert.Contains("PromptHash", columns);
        Assert.DoesNotContain(columns, c => c is "Prompt" or "PromptText" or "Diff" or "Patch" or "Code");
    }
}
