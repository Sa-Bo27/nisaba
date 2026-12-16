using System.Diagnostics;
using ChangeIntelligence.Domain.Common;
using ChangeIntelligence.Infrastructure.Git.Security;

namespace ChangeIntelligence.Infrastructure.Git.Tests;

/// <summary>
/// Dépôts piégés : chaque scénario désigne un serveur réseau fictif (evil.invalid, jamais résolu).
/// L'inspection ne doit jamais le contacter, seulement le repérer dans les métadonnées.
/// </summary>
public sealed class RepositoryGuardTests : IDisposable
{
    private readonly string _root = PathUtilities.Normalize(
        Path.Combine(Path.GetTempPath(), "ci-tests", "guard-" + Guid.NewGuid().ToString("N")));

    public RepositoryGuardTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TempGitRepository.DeleteDirectory(_root);

    /// <summary>Dossier qui imite un dépôt : un dossier .git avec sa configuration.</summary>
    private string FakeRepository(string config = "[core]\n\tbare = false\n")
    {
        var gitDirectory = Directory.CreateDirectory(Path.Combine(_root, "repo", ".git")).FullName;
        File.WriteAllText(Path.Combine(gitDirectory, "config"), config);
        return Path.GetDirectoryName(gitDirectory)!;
    }

    [Theory]
    [InlineData(@"\\evil.invalid\share", true)]
    [InlineData("//evil.invalid/share", true)]
    [InlineData(@"\/evil.invalid/share", true)]
    [InlineData(@"  \\?\UNC\evil.invalid\share", true)]
    [InlineData(@"C:\Users\me\repo", false)]
    [InlineData("/home/me/repo", false)]
    [InlineData("../repo/.git", false)]
    [InlineData("https://example.com/repo.git", false)]
    [InlineData("", false)]
    public void IsNetworkPath_RecognizesEveryUncSpelling(string path, bool expected) =>
        Assert.Equal(expected, RepositoryGuard.IsNetworkPath(path));

    [Fact]
    public void OrdinaryRepository_IsAccepted_AndItsConfigIsFingerprinted()
    {
        using var repo = TempGitRepository.Create();

        var inspection = RepositoryGuard.Inspect(repo.Path);

        Assert.Null(inspection.Problem);
        Assert.Contains(Path.Combine(repo.Path, ".git", "config"), inspection.ConfigFiles);
    }

    [Theory]
    [InlineData(@"gitdir: \\evil.invalid\share\repo")]
    [InlineData("gitdir: //evil.invalid/share/repo")]
    public void GitFilePointingToNetwork_IsRefused(string pointer)
    {
        var directory = Directory.CreateDirectory(Path.Combine(_root, "trap")).FullName;
        File.WriteAllText(Path.Combine(directory, ".git"), pointer + "\n");

        Assert.Contains("réseau", RepositoryGuard.Inspect(directory).Problem);
        Assert.Contains("réseau", RepositoryGuard.FindNetworkPointer(directory));
    }

    [Theory]
    [InlineData("[include]\n\tpath = //evil.invalid/share/config\n")]
    [InlineData("[includeIf \"gitdir:~/\"]\n\tpath = \\\\\\\\evil.invalid\\\\share\n")]
    [InlineData("[core] worktree = //evil.invalid/share\n")]
    [InlineData("[core]\n\texcludesFile = \"\\\\\\\\evil.invalid\\\\x\"\n")]
    [InlineData("[core]\n\tattributesFile = \"/\"\"/evil.invalid/x\"\n")]
    [InlineData("[core]\n\tworktree = /\\\n/evil.invalid/share\n")]
    [InlineData("[mailmap]\n\tfile = //evil.invalid/mailmap\n")]
    public void NetworkPathInConfig_IsRefused_WhateverTheSpelling(string config)
    {
        var repository = FakeRepository(config);

        Assert.Contains("réseau", RepositoryGuard.Inspect(repository).Problem);
    }

    [Fact]
    public void NetworkPathInIncludedFile_IsFound_ByFollowingIncludes()
    {
        var repository = FakeRepository("[include]\n\tpath = ../extra/one.cfg\n");
        var extra = Directory.CreateDirectory(Path.Combine(repository, "extra")).FullName;
        File.WriteAllText(Path.Combine(extra, "one.cfg"), "[include]\n\tpath = two.cfg ; commentaire\n");
        File.WriteAllText(Path.Combine(extra, "two.cfg"), "[core]\n\tworktree = //evil.invalid/share\n");

        var inspection = RepositoryGuard.Inspect(repository);

        Assert.Contains("réseau", inspection.Problem);
        Assert.Contains(Path.Combine(extra, "two.cfg"), inspection.Problem);
    }

    [Fact]
    public void NetworkAlternates_AreRefused()
    {
        var repository = FakeRepository();
        var info = Directory.CreateDirectory(Path.Combine(repository, ".git", "objects", "info")).FullName;
        File.WriteAllText(Path.Combine(info, "alternates"), "# commentaire\n//evil.invalid/share/objects\n");

        Assert.Contains("alternates", RepositoryGuard.Inspect(repository).Problem);
    }

    [Fact]
    public void NetworkCommonDir_IsRefused()
    {
        var repository = FakeRepository();
        File.WriteAllText(Path.Combine(repository, ".git", "commondir"), @"\\evil.invalid\share" + "\n");

        Assert.Contains("commondir", RepositoryGuard.Inspect(repository).Problem);
    }

    [Fact]
    public void SymbolicLinkToNetwork_IsRefused_EvenThroughALocalLink()
    {
        var repository = FakeRepository();
        var objects = Path.Combine(repository, ".git", "objects");
        var hop = Path.Combine(_root, "hop");
        try
        {
            File.CreateSymbolicLink(hop, "//evil.invalid/share/objects");
            Directory.CreateSymbolicLink(objects, hop);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return; // Windows sans droit de créer des liens : scénario impossible à préparer.
        }

        Assert.Contains("lien", RepositoryGuard.Inspect(repository).Problem);
    }

    [Fact]
    public void OversizedConfig_IsRefused()
    {
        var repository = FakeRepository("[core]\n" + new string('#', 2 * 1024 * 1024));

        Assert.Contains("volumineux", RepositoryGuard.Inspect(repository).Problem);
    }

    [Fact]
    public async Task NamedPipeAsConfig_IsNeverOpened()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // Pas de tube nommé dans le système de fichiers.
        }

        var repository = FakeRepository();
        var config = Path.Combine(repository, ".git", "config");
        File.Delete(config);
        using (var mkfifo = Process.Start("mkfifo", config))
        {
            mkfifo.WaitForExit();
        }

        // Ouvrir le tube bloquerait jusqu'à ce qu'un écrivain se présente.
        var inspection = await Task.Run(() => RepositoryGuard.Inspect(repository)).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Null(inspection.Problem);
    }

    [Fact]
    public void FindUnsafeSetting_RefusesFiltersDeclaredByTheRepository()
    {
        var setting = RepositoryGuard.FindUnsafeSetting(
            "global\0filter.lfs.clean\ngit-lfs clean -- %f\0local\0core.bare\nfalse\0local\0filter.pwn.clean\ncalc.exe\0");

        Assert.NotNull(setting);
        Assert.Contains("filter.pwn.clean", setting.Description);
        Assert.True(setting.AllowedWhenTrusted);
    }

    [Theory]
    [InlineData("local\0filter.x.smudge\nevil\0")]
    [InlineData("worktree\0filter.x.process\nevil\0")]
    [InlineData("local\0Filter.X.Clean\nevil\0")]
    public void FindUnsafeSetting_CoversEveryFilterProgram(string list) =>
        Assert.NotNull(RepositoryGuard.FindUnsafeSetting(list));

    [Fact]
    public void FindUnsafeSetting_RefusesNetworkPaths_EvenForTrustedRepositories()
    {
        var setting = RepositoryGuard.FindUnsafeSetting("local\0core.worktree\n//evil.invalid/share\0");

        Assert.NotNull(setting);
        Assert.False(setting.AllowedWhenTrusted);
    }

    [Fact]
    public void FindUnsafeSetting_IgnoresUserConfigAndHarmlessLocalValues()
    {
        Assert.Null(RepositoryGuard.FindUnsafeSetting(
            "system\0filter.lfs.process\ngit-lfs filter-process\0" +
            "local\0core.bare\0" +
            "local\0remote.origin.url\n//fileserver/git/repo.git\0" +
            "local\0filter.lfs.required\ntrue\0"));
    }
}
