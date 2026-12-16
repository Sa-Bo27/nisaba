using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Domain.Common;
using ChangeIntelligence.Infrastructure.Git.Discovery;

namespace ChangeIntelligence.Infrastructure.Git.Tests;

public sealed class RepositoryDiscoveryTests : IDisposable
{
    private readonly string _root = PathUtilities.Normalize(
        Path.Combine(Path.GetTempPath(), "ci-tests", "discovery-" + Guid.NewGuid().ToString("N")));

    private readonly List<TempGitRepository> _repos = [];

    public RepositoryDiscoveryTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        foreach (var repo in _repos)
        {
            repo.Dispose();
        }

        TempGitRepository.DeleteDirectory(_root);
    }

    private string Repo(string relativePath)
    {
        var repo = TempGitRepository.CreateAt(Path.Combine(_root, relativePath));
        _repos.Add(repo);
        return repo.Path;
    }

    private string Dir(string relativePath) => Directory.CreateDirectory(Path.Combine(_root, relativePath)).FullName;

    private DiscoveryResult Discover(Func<DiscoveryOptions, DiscoveryOptions>? configure = null)
    {
        var options = new DiscoveryOptions { Roots = [_root] };
        return new RepositoryDiscovery(configure?.Invoke(options) ?? options).Discover();
    }

    private IEnumerable<string> RelativePaths(DiscoveryResult result) =>
        result.Repositories.Select(r => Path.GetRelativePath(_root, r.Path).Replace('\\', '/'));

    [Fact]
    public void FindsRepositoriesAtVariousDepths_SortedAndOnce()
    {
        Repo("alpha");
        Repo("org/beta");
        Dir("not-a-repo/sub");

        var result = Discover();

        Assert.Equal(["alpha", "org/beta"], RelativePaths(result));
        Assert.Empty(result.Issues);
        Assert.Equal("beta", result.Repositories[1].DisplayName);
    }

    [Fact]
    public void RootThatIsItselfARepository_IsFound()
    {
        Repo(".");

        Assert.Equal(["."], RelativePaths(Discover()));
    }

    [Fact]
    public void ExcludedDirectoryNames_AreNotExplored_CaseInsensitive()
    {
        Repo("app");
        Repo("app/node_modules/dep");
        Repo("Bin/tool");
        Repo("custom-skip/repo");

        var result = Discover(o => o with { ExcludedDirectoryNames = [.. DiscoveryOptions.DefaultExcludedDirectoryNames, "custom-skip"] });

        Assert.Equal(["app"], RelativePaths(result));
    }

    [Fact]
    public void ExcludedPaths_SkipTheFolderAndItsChildren_ButNotSiblingsWithSamePrefix()
    {
        Repo("work/secret/repo");
        Repo("work/secret-not/repo");

        var result = Discover(o => o with { ExcludedPaths = [Path.Combine(_root, "work", "secret")] });

        Assert.Equal(["work/secret-not/repo"], RelativePaths(result));
    }

    [Fact]
    public void NestedRepositories_AreFound_ButGitFolderIsNotExplored()
    {
        Repo("outer");
        Repo("outer/libs/inner");

        Assert.Equal(["outer", "outer/libs/inner"], RelativePaths(Discover()));
    }

    [Fact]
    public void MaxDepth_LimitsExploration()
    {
        Repo("1/2/shallow");
        Repo("1/2/3/4/deep");

        Assert.Equal(["1/2/shallow"], RelativePaths(Discover(o => o with { MaxDepth = 3 })));
    }

    [Fact]
    public void GitFileWithGitdir_IsRecognized_AsWorktree()
    {
        var main = TempGitRepository.CreateAt(Path.Combine(_root, "main"));
        _repos.Add(main);
        main.Write("a.txt", "1");
        main.Commit();
        main.Git("worktree", "add", Path.Combine(_root, "wt"), "-b", "wt-branch");

        Assert.True(File.Exists(Path.Combine(_root, "wt", ".git")));
        Assert.Equal(["main", "wt"], RelativePaths(Discover()));
    }

    [Fact]
    public void GitFilePointingToNetwork_IsRefused_AndSoIsEveryRepositoryContainingIt()
    {
        Repo("parent");
        Repo("other");
        // Git suit ce marqueur pendant le status du dépôt parent (dépôt imbriqué non suivi).
        File.WriteAllText(Path.Combine(Dir("parent/vendor/trap"), ".git"), @"gitdir: \\evil.invalid\share\repo");

        var result = Discover();

        Assert.Equal(["other"], RelativePaths(result));
        Assert.Equal(2, result.Issues.Count(i => i.Kind == DiscoveryIssueKind.UnsafeRepository));
        Assert.Contains(result.Issues, i => i.Path == Path.Combine(_root, "parent") && i.Message.Contains("piégé"));
    }

    [Fact]
    public void GitFileWithoutGitdir_IsIgnored()
    {
        File.WriteAllText(Path.Combine(Dir("fake"), ".git"), "not a pointer");

        Assert.Empty(Discover().Repositories);
    }

    [Fact]
    public void OverlappingAndDuplicateRoots_ReportEachRepositoryOnce()
    {
        Repo("client/app");

        var result = Discover(o => o with { Roots = [_root, _root + Path.DirectorySeparatorChar, Path.Combine(_root, "client")] });

        Assert.Equal(["client/app"], RelativePaths(result));
    }

    [Fact]
    public void MissingRoot_IsReportedAsIssue_AndOtherRootsStillScanned()
    {
        Repo("ok");
        var missing = Path.Combine(_root, "does-not-exist");

        var result = Discover(o => o with { Roots = [missing, _root] });

        Assert.Equal(["ok"], RelativePaths(result));
        var issue = Assert.Single(result.Issues);
        Assert.Equal(DiscoveryIssueKind.RootNotFound, issue.Kind);
    }

    [Fact]
    public void SymbolicLinks_AreNotFollowed()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // Créer un lien symbolique exige un privilège sous Windows ; couvert à l'étape 7.
        }

        Repo("real/repo");
        Directory.CreateSymbolicLink(Path.Combine(_root, "link-to-real"), Path.Combine(_root, "real"));
        Directory.CreateSymbolicLink(Path.Combine(_root, "real", "loop"), _root);

        Assert.Equal(["real/repo"], RelativePaths(Discover()));
    }

    [Fact]
    public void AccessDenied_IsReportedAsIssue_AndScanContinues()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
        {
            return; // chmod n'a pas d'effet sous Windows ni pour root.
        }

        Repo("visible");
        var locked = Dir("locked");
        Repo("locked/hidden");
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            var result = Discover();

            Assert.Equal(["visible"], RelativePaths(result));
            var issue = Assert.Single(result.Issues);
            Assert.Equal(DiscoveryIssueKind.AccessDenied, issue.Kind);
            Assert.Equal(locked, issue.Path);
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void Cancellation_StopsDiscovery()
    {
        Repo("a");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(
            () => new RepositoryDiscovery(new DiscoveryOptions { Roots = [_root] }).Discover(cts.Token));
    }
}
