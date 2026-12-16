using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Infrastructure.Git.Parsing;

namespace ChangeIntelligence.Infrastructure.Git.Tests;

public class PorcelainV2ParserTests
{
    private const string Sha = "1234567890abcdef1234567890abcdef12345678";
    private const string Header = $"# branch.oid {Sha}\0# branch.head main\0";

    private static string Ordinary(string xy, string path) => $"1 {xy} N... 100644 100644 100644 {Sha} {Sha} {path}\0";

    [Fact]
    public void CleanRepository_ReadsHeadAndBranch()
    {
        var status = PorcelainV2Parser.Parse(Header + "# branch.upstream origin/main\0# branch.ab +0 -0\0");

        Assert.Equal(Sha, status.HeadCommit);
        Assert.Equal("main", status.Branch);
        Assert.Empty(status.Entries);
    }

    [Fact]
    public void InitialAndDetached_AreMappedToNull()
    {
        Assert.Null(PorcelainV2Parser.Parse("# branch.oid (initial)\0# branch.head main\0").HeadCommit);
        Assert.Null(PorcelainV2Parser.Parse($"# branch.oid {Sha}\0# branch.head (detached)\0").Branch);
    }

    [Theory]
    [InlineData(".M", FileChangeKind.Modified)]
    [InlineData("M.", FileChangeKind.Modified)]
    [InlineData("MM", FileChangeKind.Modified)]
    [InlineData(".T", FileChangeKind.Modified)]
    [InlineData("A.", FileChangeKind.Added)]
    [InlineData("AM", FileChangeKind.Added)]
    [InlineData(".D", FileChangeKind.Deleted)]
    [InlineData("D.", FileChangeKind.Deleted)]
    [InlineData("AD", FileChangeKind.Deleted)]
    public void OrdinaryEntry_IsClassified(string xy, FileChangeKind expected)
    {
        var entry = Assert.Single(PorcelainV2Parser.Parse(Header + Ordinary(xy, "file.txt")).Entries);

        Assert.Equal(new StatusEntry("file.txt", expected), entry);
    }

    [Fact]
    public void Rename_AndCopy_ReadOriginalPathFromNextRecord()
    {
        var output = Header
            + $"2 R. N... 100644 100644 100644 {Sha} {Sha} R100 new name.cs\0old name.cs\0"
            + $"2 C. N... 100644 100644 100644 {Sha} {Sha} C75 copy.cs\0source.cs\0";

        var entries = PorcelainV2Parser.Parse(output).Entries;

        Assert.Equal(new StatusEntry("new name.cs", FileChangeKind.Renamed, "old name.cs"), entries[0]);
        Assert.Equal(new StatusEntry("copy.cs", FileChangeKind.Added), entries[1]);
    }

    [Fact]
    public void UnmergedUntrackedAndIgnored_AreHandled()
    {
        var output = Header
            + $"u UU N... 100644 100644 100644 100644 {Sha} {Sha} {Sha} conflict.txt\0"
            + "? new dir/\0"
            + "! bin/\0";

        var entries = PorcelainV2Parser.Parse(output).Entries;

        Assert.Equal(
            [new StatusEntry("conflict.txt", FileChangeKind.Conflicted), new StatusEntry("new dir/", FileChangeKind.Untracked)],
            entries);
    }

    [Fact]
    public void PathsWithSpacesAccentsAndArrows_AreKeptVerbatim()
    {
        var entry = Assert.Single(PorcelainV2Parser.Parse(Header + Ordinary(".M", "dossier/café à -> b.txt")).Entries);

        Assert.Equal("dossier/café à -> b.txt", entry.Path);
    }

    [Theory]
    [InlineData("1 .M N...\0")]
    [InlineData("? \0")]
    [InlineData("Z unknown\0")]
    [InlineData($"2 R. N... 100644 100644 100644 {Sha} {Sha} R100 new.cs\0")]
    public void MalformedOutput_Throws(string output)
    {
        Assert.Throws<FormatException>(() => PorcelainV2Parser.Parse(Header + output));
    }
}
