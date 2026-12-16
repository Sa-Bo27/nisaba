using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Domain.Risk;
using ChangeIntelligence.Infrastructure.Git.Execution;
using ChangeIntelligence.Infrastructure.Git.Parsing;
using ChangeIntelligence.Infrastructure.Git.Readers;

namespace ChangeIntelligence.Infrastructure.Git.Tests;

public sealed class ChangeSetReaderTests : IDisposable
{
    private readonly TempGitRepository _repo = TempGitRepository.Create();
    private readonly ChangeSetReader _reader = new(new GitRunner("git", TimeSpan.FromSeconds(10)));
    private readonly GitProbe _probe = new(new GitRunner("git", TimeSpan.FromSeconds(10)));

    public void Dispose() => _repo.Dispose();

    private static string Lines(int count) => string.Concat(Enumerable.Range(0, count).Select(i => $"ligne {i}\n"));

    private async Task<RepositorySnapshot> Snapshot()
    {
        var result = await _probe.ProbeAsync(_repo.Path, CancellationToken.None);
        Assert.True(result.IsSuccess, result.Error);
        return result.Snapshot!;
    }

    [Fact]
    public void Parser_ReadsFilesRenamesAndBinaries()
    {
        var deltas = NumstatParser.Parse("3\t1\tsrc/app.cs\0-\t-\tlogo.png\0" + "0\t0\t\0old name.cs\0new name.cs\0");

        Assert.Equal(
            [new FileDelta("src/app.cs", 3, 1), new FileDelta("logo.png", null, null), new FileDelta("new name.cs", 0, 0, "old name.cs")],
            deltas);
        Assert.True(deltas[1].IsBinary);
    }

    [Theory]
    [InlineData("3\t1\0")]
    [InlineData("x\t1\tfile\0")]
    [InlineData("1\t1\t\0only-old\0")]
    public void Parser_RejectsMalformedOutput(string output)
    {
        Assert.Throws<FormatException>(() => NumstatParser.Parse(output));
    }

    [Fact]
    public async Task WorkingTree_CountsStagedUnstagedAndUntracked()
    {
        _repo.Write("a.txt", Lines(10));
        _repo.Write("b.txt", Lines(5));
        _repo.Commit("Base");

        _repo.Write("a.txt", Lines(10) + Lines(3));
        _repo.Write("b.txt", Lines(2));
        _repo.Git("add", "b.txt");
        _repo.Write("nouveau.cs", Lines(40));

        var deltas = await _reader.ReadWorkingTreeAsync(await Snapshot(), CancellationToken.None);

        Assert.NotNull(deltas);
        var byPath = deltas.ToDictionary(d => d.Path);
        Assert.Equal((3, 0), (byPath["a.txt"].Added, byPath["a.txt"].Deleted));
        Assert.Equal(3, byPath["b.txt"].Deleted);
        Assert.True(byPath["nouveau.cs"].IsUntracked);
        Assert.False(byPath["nouveau.cs"].IsBinary);
    }

    [Fact]
    public async Task CleanWorkingTree_HasNoChanges()
    {
        _repo.Write("a.txt", "x");
        _repo.Commit("Base");

        Assert.Empty((await _reader.ReadWorkingTreeAsync(await Snapshot(), CancellationToken.None))!);
    }

    [Fact]
    public async Task CommitRange_SumsAllArrivedCommits_WithRenames()
    {
        _repo.Write("ancien.cs", Lines(20));
        _repo.Commit("Base");
        var before = _repo.Head();

        _repo.Git("mv", "ancien.cs", "nouveau.cs");
        _repo.Commit("Renomme");
        _repo.Write(".github/workflows/ci.yml", Lines(12));
        _repo.Commit("Ajoute la CI");

        var deltas = await _reader.ReadCommitsAsync(_repo.Path, before, _repo.Head(), CancellationToken.None);

        Assert.NotNull(deltas);
        Assert.Contains(new FileDelta("nouveau.cs", 0, 0, "ancien.cs"), deltas);
        Assert.Contains(new FileDelta(".github/workflows/ci.yml", 12, 0), deltas);
    }

    [Fact]
    public async Task FirstCommit_IsReadWithoutPreviousHead()
    {
        _repo.Write("README.md", Lines(7));
        _repo.Commit("Initial");

        var deltas = await _reader.ReadCommitsAsync(_repo.Path, null, _repo.Head(), CancellationToken.None);

        Assert.Equal([new FileDelta("README.md", 7, 0)], deltas);
    }

    [Fact]
    public async Task RepositoryWithoutCommit_ListsEverythingAsUntracked()
    {
        _repo.Write("brouillon.txt", "x");

        var deltas = await _reader.ReadWorkingTreeAsync(await Snapshot(), CancellationToken.None);

        Assert.True(Assert.Single(deltas!).IsUntracked);
    }

    [Fact]
    public async Task DiffDriverDeclaredByTheRepository_IsNeverRun()
    {
        _repo.Write("a.txt", Lines(3));
        _repo.Commit("Base");
        var marker = Path.Combine(_repo.Path, "..", "diff-driver-ran-" + Guid.NewGuid().ToString("N"));
        // Un dépôt piégé peut déclarer un programme de diff et un textconv : --no-ext-diff et --no-textconv les ignorent.
        _repo.Git("config", "diff.external", $"touch {marker}");
        _repo.Write(".gitattributes", "*.txt diff=evil\n");
        _repo.Git("config", "diff.evil.textconv", $"touch {marker}");
        _repo.Write("a.txt", Lines(4));

        var snapshot = new RepositorySnapshot
        {
            RepositoryPath = _repo.Path,
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Branch = "main",
            HeadCommit = _repo.Head(),
            Entries = [new StatusEntry("a.txt", FileChangeKind.Modified)],
        };
        var deltas = await _reader.ReadWorkingTreeAsync(snapshot, CancellationToken.None);

        Assert.Equal(1, deltas!.Single(d => d.Path == "a.txt").Added);
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public void RangeCommands_RejectAnythingButShas()
    {
        Assert.Throws<ArgumentException>(() => GitCommand.DiffRange("--output=/tmp/x", "abcdef1"));
        Assert.Throws<ArgumentException>(() => GitCommand.DiffRoot("HEAD"));
    }
}
