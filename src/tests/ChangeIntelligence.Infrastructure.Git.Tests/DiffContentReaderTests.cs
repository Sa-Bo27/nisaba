using ChangeIntelligence.Application.Ports;
using ChangeIntelligence.Infrastructure.Git.Execution;
using ChangeIntelligence.Infrastructure.Git.Parsing;
using ChangeIntelligence.Infrastructure.Git.Readers;

namespace ChangeIntelligence.Infrastructure.Git.Tests;

public sealed class DiffContentReaderTests : IDisposable
{
    private readonly TempGitRepository _repo = TempGitRepository.Create();
    private readonly GitRunner _runner = new("git", TimeSpan.FromSeconds(30));
    private readonly DiffContentReader _reader;

    public DiffContentReaderTests() => _reader = new DiffContentReader(_runner, new GitProbe(_runner));

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task ReadsOnlyTheRequestedFiles_BetweenTwoCommits()
    {
        _repo.Write("src/app.cs", "class A {}\n");
        _repo.Write(".env", "SECRET=1\n");
        _repo.Commit("Base");
        var from = _repo.Head();
        _repo.Write("src/app.cs", "class A { int x; }\n");
        _repo.Write(".env", "SECRET=2\n");
        _repo.Commit("Change");

        var diffs = await _reader.ReadCommitRangeAsync(_repo.Path, from, _repo.Head(), ["src/app.cs"], CancellationToken.None);

        var diff = Assert.Single(diffs!);
        Assert.Equal("src/app.cs", diff.Path);
        Assert.Contains("+class A { int x; }", diff.Patch);
        Assert.DoesNotContain("SECRET", diff.Patch);
    }

    [Fact]
    public async Task ReadsTheFirstCommit_WithoutAPreviousHead()
    {
        _repo.Write("README.md", "Bonjour\n");
        _repo.Commit("Initial");

        var diffs = await _reader.ReadCommitRangeAsync(_repo.Path, null, _repo.Head(), ["README.md"], CancellationToken.None);

        Assert.Contains("+Bonjour", Assert.Single(diffs!).Patch);
    }

    [Fact]
    public async Task PathsAreLiteral_NotGlobs_AndKeepTheirAccents()
    {
        _repo.Write("dossier é/fichier [1].txt", "a\n");
        _repo.Write("dossier é/fichier 1.txt", "a\n");
        _repo.Commit("Base");
        var from = _repo.Head();
        _repo.Write("dossier é/fichier [1].txt", "b\n");
        _repo.Write("dossier é/fichier 1.txt", "b\n");
        _repo.Commit("Change");

        var diffs = await _reader.ReadCommitRangeAsync(_repo.Path, from, _repo.Head(), ["dossier é/fichier [1].txt"], CancellationToken.None);

        Assert.Equal(["dossier é/fichier [1].txt"], diffs!.Select(d => d.Path));
    }

    [Fact]
    public async Task HostileDiffDrivers_AreNeverRun()
    {
        _repo.Write("a.txt", "1\n");
        _repo.Commit("Base");
        var from = _repo.Head();
        _repo.Write("a.txt", "2\n");
        _repo.Commit("Change");
        var marker = Path.Combine(_repo.Path, "..", "diff-content-driver-ran-" + Guid.NewGuid().ToString("N"));
        _repo.Git("config", "diff.external", $"touch {marker}");
        _repo.Write(".gitattributes", "*.txt diff=evil\n");
        _repo.Git("config", "diff.evil.textconv", $"touch {marker}");

        var diffs = await _reader.ReadCommitRangeAsync(_repo.Path, from, _repo.Head(), ["a.txt"], CancellationToken.None);

        Assert.False(File.Exists(marker));
        if (diffs is not null)
        {
            Assert.Contains("+2", Assert.Single(diffs).Patch);
        }
    }

    [Fact]
    public async Task RefusedRepository_IsNeverRead()
    {
        var reader = new DiffContentReader(_runner, new RefusingProbe());

        Assert.Null(await reader.ReadCommitRangeAsync(_repo.Path, null, "abcdef1", ["a.txt"], CancellationToken.None));
    }

    [Theory]
    [InlineData("--output=/tmp/x")]
    [InlineData(":(top)secret")]
    [InlineData("../outside.txt")]
    [InlineData("/etc/passwd")]
    [InlineData("a\nb")]
    [InlineData("")]
    public void DiffContentCommands_RejectUnsafePaths(string path)
    {
        Assert.Throws<ArgumentException>(() => GitCommand.DiffContentRange("abcdef1", "abcdef2", [path]));
        Assert.Throws<ArgumentException>(() => GitCommand.DiffContentRoot("abcdef2", [path]));
    }

    [Fact]
    public void DiffContentCommands_PlacePathsAfterTheSeparator_WithSafeOptions()
    {
        var command = GitCommand.DiffContentRange("abcdef1", "abcdef2", ["src/a.cs"]);

        Assert.Equal(["--", "src/a.cs"], command.Arguments.TakeLast(2));
        Assert.Contains("--no-ext-diff", command.Arguments);
        Assert.Contains("--no-textconv", command.Arguments);
        Assert.Throws<ArgumentException>(() => GitCommand.DiffContentRange("HEAD", "abcdef2", ["a"]));
        Assert.Throws<ArgumentException>(() => GitCommand.DiffContentRange("abcdef1", "abcdef2", Enumerable.Range(0, GitCommand.MaxPathsPerCommand + 1).Select(i => $"f{i}").ToList()));
    }

    [Fact]
    public void PatchParser_SplitsFiles_AndUnquotesPaths()
    {
        var output = """
            diff --git "a/caf\303\251.txt" "b/caf\303\251.txt"
            index 1..2 100644
            --- "a/caf\303\251.txt"
            +++ "b/caf\303\251.txt"
            @@ -1 +1 @@
            -a
            +b
            diff --git a/old.txt b/old.txt
            deleted file mode 100644
            --- a/old.txt
            +++ /dev/null
            @@ -1 +0,0 @@
            -x
            diff --git a/img.png b/img.png
            Binary files a/img.png and b/img.png differ
            """;

        var diffs = PatchParser.Parse(output);

        Assert.Equal(["café.txt", "old.txt", "img.png"], diffs.Select(d => d.Path));
        Assert.Contains("+b", diffs[0].Patch);
        Assert.StartsWith("diff --git a/old.txt", diffs[1].Patch);
    }

    private sealed class RefusingProbe : IRepositoryProbe
    {
        public Task<ProbeResult> ProbeAsync(string repositoryPath, CancellationToken cancellationToken) =>
            Task.FromResult(ProbeResult.Failure(repositoryPath, "dépôt refusé", TimeSpan.Zero));
    }
}
