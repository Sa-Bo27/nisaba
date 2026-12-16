using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Infrastructure.Git.Execution;
using ChangeIntelligence.Infrastructure.Git.Readers;

namespace ChangeIntelligence.Infrastructure.Git.Tests;

public class GitProbeTests
{
    private static readonly GitProbe Probe = new(new GitRunner("git", TimeSpan.FromSeconds(10)));

    private static async Task<RepositorySnapshot> SnapshotOf(TempGitRepository repo)
    {
        var result = await Probe.ProbeAsync(repo.Path, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);
        return result.Snapshot!;
    }

    [Fact]
    public async Task CleanRepository_ReportsBranchHeadAndNoEntries()
    {
        using var repo = TempGitRepository.Create();
        repo.Write("readme.md", "hello");
        repo.Commit();

        var snapshot = await SnapshotOf(repo);

        Assert.Equal(repo.Path, snapshot.RepositoryPath);
        Assert.Equal("main", snapshot.Branch);
        Assert.Equal(repo.Head(), snapshot.HeadCommit);
        Assert.Matches("^[0-9a-f]{40}$", snapshot.HeadCommit!);
        Assert.True(snapshot.IsClean);
        Assert.False(snapshot.IsDetached);
    }

    [Fact]
    public async Task RepositoryWithoutCommit_HasBranchButNoHead()
    {
        using var repo = TempGitRepository.Create();
        repo.Write("draft.txt", "x");

        var snapshot = await SnapshotOf(repo);

        Assert.Equal("main", snapshot.Branch);
        Assert.Null(snapshot.HeadCommit);
        Assert.False(snapshot.IsDetached);
        Assert.Equal(FileChangeKind.Untracked, Assert.Single(snapshot.Entries).Kind);
    }

    [Fact]
    public async Task DetachedHead_HasHeadButNoBranch()
    {
        using var repo = TempGitRepository.Create();
        repo.Write("a.txt", "1");
        repo.Commit();
        repo.Git("checkout", "--detach");

        var snapshot = await SnapshotOf(repo);

        Assert.Null(snapshot.Branch);
        Assert.True(snapshot.IsDetached);
    }

    [Fact]
    public async Task WorkingTreeChanges_AreClassified()
    {
        using var repo = TempGitRepository.Create();
        repo.Write("modified.txt", "1");
        repo.Write("deleted.txt", "1");
        repo.Write("renamed-old.txt", "contenu assez long pour détecter le renommage");
        repo.Commit();

        repo.Write("modified.txt", "2");
        File.Delete(Path.Combine(repo.Path, "deleted.txt"));
        repo.Git("mv", "renamed-old.txt", "renamed-new.txt");
        repo.Write("staged.txt", "new");
        repo.Git("add", "staged.txt");
        repo.Write("untracked.txt", "u");
        repo.Write("newdir/inner.txt", "u");

        var snapshot = await SnapshotOf(repo);

        var byPath = snapshot.Entries.ToDictionary(e => e.Path);
        Assert.Equal(FileChangeKind.Modified, byPath["modified.txt"].Kind);
        Assert.Equal(FileChangeKind.Deleted, byPath["deleted.txt"].Kind);
        Assert.Equal(FileChangeKind.Renamed, byPath["renamed-new.txt"].Kind);
        Assert.Equal("renamed-old.txt", byPath["renamed-new.txt"].OriginalPath);
        Assert.Equal(FileChangeKind.Added, byPath["staged.txt"].Kind);
        Assert.Equal(FileChangeKind.Untracked, byPath["untracked.txt"].Kind);
        Assert.Equal(FileChangeKind.Untracked, byPath["newdir/"].Kind);
        Assert.Equal(6, snapshot.Entries.Count);
    }

    [Fact]
    public async Task Fingerprints_ArePresentForFiles_AbsentForDeletedAndDirectories()
    {
        using var repo = TempGitRepository.Create();
        repo.Write("kept.txt", "1");
        repo.Write("gone.txt", "1");
        repo.Commit();
        repo.Write("kept.txt", "22");
        File.Delete(Path.Combine(repo.Path, "gone.txt"));
        repo.Write("dir/file.txt", "x");

        var byPath = (await SnapshotOf(repo)).Entries.ToDictionary(e => e.Path);

        Assert.Equal(2, byPath["kept.txt"].Fingerprint!.Size);
        Assert.Null(byPath["gone.txt"].Fingerprint);
        Assert.Null(byPath["dir/"].Fingerprint);
    }

    [Fact]
    public async Task RewritingModifiedFile_ChangesFingerprint_AndComparerReportsIt()
    {
        using var repo = TempGitRepository.Create();
        var file = repo.Write("a.txt", "v1");
        repo.Commit();

        repo.Write("a.txt", "v2");
        File.SetLastWriteTimeUtc(file, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var before = await SnapshotOf(repo);

        repo.Write("a.txt", "v3");
        File.SetLastWriteTimeUtc(file, new DateTime(2026, 1, 1, 0, 0, 5, DateTimeKind.Utc));
        var after = await SnapshotOf(repo);

        Assert.Equal(before.StatusHash, after.StatusHash);
        var evt = Assert.Single(SnapshotComparer.Compare(before, after));
        Assert.Equal(EventType.FileModified, evt.Type);
    }

    [Fact]
    public async Task MergeConflict_IsReportedAsConflicted()
    {
        using var repo = TempGitRepository.Create();
        repo.Write("shared.txt", "base");
        repo.Commit();
        repo.Git("checkout", "-b", "feature");
        repo.Write("shared.txt", "feature");
        repo.Commit();
        repo.Git("checkout", "main");
        repo.Write("shared.txt", "main");
        repo.Commit();
        repo.GitAllowingFailure("merge", "feature");

        var entry = Assert.Single((await SnapshotOf(repo)).Entries);

        Assert.Equal(FileChangeKind.Conflicted, entry.Kind);
    }

    [Fact]
    public async Task PathsWithSpacesAndAccents_AreSupported()
    {
        using var repo = TempGitRepository.Create($"dépôt avec espaces {Guid.NewGuid():N}");
        repo.Write("init.txt", "x");
        repo.Commit();
        repo.Write("dossier é/café à.txt", "x");
        repo.Git("add", "-A");

        var snapshot = await SnapshotOf(repo);

        var entry = Assert.Single(snapshot.Entries);
        Assert.Equal("dossier é/café à.txt", entry.Path);
        Assert.NotNull(entry.Fingerprint);
    }

    [Fact]
    public async Task ProbeDoesNotModifyRepository()
    {
        using var repo = TempGitRepository.Create();
        repo.Write("a.txt", "1");
        repo.Commit();
        repo.Write("a.txt", "2");
        // Le « git status » du helper peut rafraîchir l'index : il passe avant la mesure.
        var statusBefore = repo.Git("status", "--porcelain=v1");
        var index = Path.Combine(repo.Path, ".git", "index");
        var indexWrite = File.GetLastWriteTimeUtc(index);

        await SnapshotOf(repo);
        await SnapshotOf(repo);

        Assert.Equal(indexWrite, File.GetLastWriteTimeUtc(index));
        Assert.Equal(statusBefore, repo.Git("status", "--porcelain=v1"));
        Assert.False(File.Exists(Path.Combine(repo.Path, ".git", "index.lock")));
    }

    [Fact]
    public async Task Worktree_IsProbedIndependentlyFromMainRepository()
    {
        using var main = TempGitRepository.Create();
        main.Write("a.txt", "1");
        main.Commit();
        var worktreePath = main.Path + "-wt";
        main.Git("worktree", "add", worktreePath, "-b", "feature");
        try
        {
            File.WriteAllText(Path.Combine(worktreePath, "a.txt"), "changé dans le worktree");

            var mainResult = await Probe.ProbeAsync(main.Path, CancellationToken.None);
            var worktreeResult = await Probe.ProbeAsync(worktreePath, CancellationToken.None);

            Assert.Equal("main", mainResult.Snapshot!.Branch);
            Assert.True(mainResult.Snapshot.IsClean);
            Assert.Equal("feature", worktreeResult.Snapshot!.Branch);
            Assert.Equal(FileChangeKind.Modified, Assert.Single(worktreeResult.Snapshot.Entries).Kind);
        }
        finally
        {
            main.Git("worktree", "remove", "--force", worktreePath);
        }
    }

    [Fact]
    public async Task Submodule_IsProbedAsRepository_AndNewSubmoduleCommitShowsInSuperproject()
    {
        using var library = TempGitRepository.Create();
        library.Write("lib.txt", "v1");
        library.Commit();
        using var super = TempGitRepository.Create();
        super.Write("app.txt", "1");
        super.Commit();
        super.Git("-c", "protocol.file.allow=always", "submodule", "add", library.Path, "libs/lib");
        super.Commit("ajout du submodule");

        var submodulePath = Path.Combine(super.Path, "libs", "lib");
        File.WriteAllText(Path.Combine(submodulePath, "lib.txt"), "v2");

        var submodule = await Probe.ProbeAsync(submodulePath, CancellationToken.None);
        var superproject = await Probe.ProbeAsync(super.Path, CancellationToken.None);

        Assert.True(File.Exists(Path.Combine(submodulePath, ".git")), "un submodule a un fichier .git");
        Assert.Equal("lib.txt", Assert.Single(submodule.Snapshot!.Entries).Path);
        // Contenu modifié dans le submodule : signalé par le submodule lui-même, pas par le superprojet
        // (Git ne lance pas de status dans le submodule, cf. GitCommand.Status).
        Assert.True(superproject.Snapshot!.IsClean);

        super.Git("-C", "libs/lib", "commit", "-am", "v2");
        superproject = await Probe.ProbeAsync(super.Path, CancellationToken.None);

        var entry = Assert.Single(superproject.Snapshot!.Entries);
        Assert.Equal(("libs/lib", FileChangeKind.Modified), (entry.Path, entry.Kind));
    }

    /// <summary>
    /// Piège d'une archive décompressée : un filtre « clean » déclaré dans .git/config, que git status lance
    /// sur un fichier modifié (même taille, date différente : Git doit relire son contenu).
    /// </summary>
    private static string ArmFilterTrap(TempGitRepository repo, string directory = ".")
    {
        var marker = Path.Combine(Path.GetTempPath(), "ci-tests", "pwned-" + Guid.NewGuid().ToString("N"));
        repo.Git("-C", directory, "config", "filter.pwn.clean", $"echo pwned > \"{marker.Replace('\\', '/')}\"; cat");
        repo.Write(Path.Combine(directory, ".gitattributes"), "* filter=pwn\n");
        var file = repo.Write(Path.Combine(directory, "data.txt"), "b\n");
        File.SetLastWriteTimeUtc(file, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        return marker;
    }

    [Fact]
    public async Task FilterDeclaredByRepository_IsNeverExecuted_AndRepositoryIsRefused()
    {
        using var repo = TempGitRepository.Create();
        repo.Write("data.txt", "a\n");
        repo.Commit();
        var marker = ArmFilterTrap(repo);

        var result = await Probe.ProbeAsync(repo.Path, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("filter.pwn.clean", result.Error);
        Assert.Contains("trustedRepositories", result.Error);
        Assert.False(File.Exists(marker), "l'agent a exécuté le filtre du dépôt");

        // Contrôle du scénario : un git status ordinaire tombe bien dans le piège.
        repo.Git("status", "--porcelain=v2");
        Assert.True(File.Exists(marker), "le piège n'a pas fonctionné : test sans valeur");
        File.Delete(marker);
    }

    [Fact]
    public async Task FilterAddedAfterASuccessfulProbe_IsDetected_DespiteTheCache()
    {
        using var repo = TempGitRepository.Create();
        repo.Write("data.txt", "a\n");
        repo.Commit();
        Assert.True((await Probe.ProbeAsync(repo.Path, CancellationToken.None)).IsSuccess);

        var marker = ArmFilterTrap(repo);
        var result = await Probe.ProbeAsync(repo.Path, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.False(File.Exists(marker), "l'agent a exécuté le filtre du dépôt");
    }

    [Fact]
    public async Task TrustedRepository_KeepsItsLocalFilters()
    {
        using var repo = TempGitRepository.Create();
        repo.Write("data.txt", "a\n");
        repo.Commit();
        var marker = ArmFilterTrap(repo);
        var probe = new GitProbe(new GitRunner("git", TimeSpan.FromSeconds(10)), TimeProvider.System, [repo.Path]);

        var result = await probe.ProbeAsync(repo.Path, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        File.Delete(marker);
    }

    [Fact]
    public async Task FilterDeclaredBySubmodule_IsNotExecuted_WhenProbingTheSuperproject()
    {
        using var library = TempGitRepository.Create();
        library.Write("data.txt", "a\n");
        library.Commit();
        using var super = TempGitRepository.Create();
        super.Write("app.txt", "1");
        super.Commit();
        super.Git("-c", "protocol.file.allow=always", "submodule", "add", library.Path, "libs/lib");
        super.Commit("ajout du submodule");
        var marker = ArmFilterTrap(super, "libs/lib");

        var superproject = await Probe.ProbeAsync(super.Path, CancellationToken.None);
        var submodule = await Probe.ProbeAsync(Path.Combine(super.Path, "libs", "lib"), CancellationToken.None);

        Assert.True(superproject.IsSuccess, superproject.Error);
        Assert.False(submodule.IsSuccess);
        Assert.False(File.Exists(marker), "l'agent a exécuté le filtre du submodule");

        // Contrôle du scénario : sans --ignore-submodules, git status descend dans le submodule et lance le filtre.
        super.Git("status", "--porcelain=v2");
        Assert.True(File.Exists(marker), "le piège n'a pas fonctionné : test sans valeur");
        File.Delete(marker);
    }

    [Fact]
    public async Task GitFilePointingToNetwork_IsRefused_WithoutRunningGit()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ci-tests", "unc-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, ".git"), "gitdir: //evil.invalid/share/repo\n");
            // Git, s'il était lancé, dépasserait le délai : l'erreur obtenue prouve qu'il ne l'a pas été.
            using var fakeGit = FakeGit.AlwaysSlow();
            var probe = new GitProbe(new GitRunner(fakeGit.Path, TimeSpan.FromMilliseconds(500)));

            var result = await probe.ProbeAsync(folder, CancellationToken.None);

            Assert.False(result.IsSuccess);
            Assert.Contains("réseau", result.Error);
        }
        finally
        {
            TempGitRepository.DeleteDirectory(folder);
        }
    }

    [Fact]
    public async Task SlowGit_ReturnsTimeoutFailure_InsteadOfHanging()
    {
        using var repo = TempGitRepository.Create();
        using var fakeGit = FakeGit.AlwaysSlow();
        var probe = new GitProbe(new GitRunner(fakeGit.Path, TimeSpan.FromMilliseconds(500)));

        var result = await probe.ProbeAsync(repo.Path, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.True(result.TimedOut);
        Assert.Contains("délai", result.Error);
        Assert.True(result.Duration < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task NonRepositoryFolder_ReturnsFailure()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ci-tests", "not-a-repo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            // GIT_CEILING_DIRECTORIES empêcherait Git de remonter, mais le dossier temporaire n'est pas dans un dépôt.
            var result = await Probe.ProbeAsync(folder, CancellationToken.None);

            Assert.False(result.IsSuccess);
            Assert.Contains("pas un dépôt", result.Error);
        }
        finally
        {
            Directory.Delete(folder);
        }
    }

    [Fact]
    public async Task MissingFolder_ReturnsFailure()
    {
        var result = await Probe.ProbeAsync(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("introuvable", result.Error);
    }

    [Fact]
    public async Task MissingGit_ReturnsFailure_InsteadOfThrowing()
    {
        using var repo = TempGitRepository.Create();
        var probe = new GitProbe(new GitRunner("git-introuvable-" + Guid.NewGuid().ToString("N"), TimeSpan.FromSeconds(5)));

        var result = await probe.ProbeAsync(repo.Path, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("Impossible de lancer", result.Error);
    }
}
