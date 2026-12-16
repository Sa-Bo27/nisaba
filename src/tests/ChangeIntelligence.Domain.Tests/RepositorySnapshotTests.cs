using ChangeIntelligence.Domain.Repositories;

namespace ChangeIntelligence.Domain.Tests;

public class RepositorySnapshotTests
{
    private static RepositorySnapshot Snapshot(string? branch, string? head, params StatusEntry[] entries) => new()
    {
        RepositoryPath = "/repo",
        CapturedAtUtc = DateTimeOffset.UnixEpoch,
        Branch = branch,
        HeadCommit = head,
        Entries = entries,
    };

    [Fact]
    public void StatusHash_IsIndependentOfEntryOrder()
    {
        var a = new StatusEntry("a", FileChangeKind.Modified);
        var b = new StatusEntry("b", FileChangeKind.Untracked);

        Assert.Equal(Snapshot("main", "x", a, b).StatusHash, Snapshot("main", "x", b, a).StatusHash);
    }

    [Fact]
    public void StatusHash_ChangesWithKind()
    {
        Assert.NotEqual(
            Snapshot("main", "x", new StatusEntry("a", FileChangeKind.Modified)).StatusHash,
            Snapshot("main", "x", new StatusEntry("a", FileChangeKind.Deleted)).StatusHash);
    }

    [Fact]
    public void Entries_AreSortedByPath()
    {
        var snapshot = Snapshot("main", "x", new StatusEntry("z", FileChangeKind.Added), new StatusEntry("a", FileChangeKind.Added));

        Assert.Equal(["a", "z"], snapshot.Entries.Select(e => e.Path));
    }

    [Theory]
    [InlineData("main", "abc", false)]
    [InlineData(null, "abc", true)]
    [InlineData("main", null, false)]
    public void IsDetached_RequiresHeadWithoutBranch(string? branch, string? head, bool expected)
    {
        Assert.Equal(expected, Snapshot(branch, head).IsDetached);
    }

    [Fact]
    public void IsClean_WhenNoEntries()
    {
        Assert.True(Snapshot("main", "x").IsClean);
        Assert.False(Snapshot("main", "x", new StatusEntry("a", FileChangeKind.Untracked)).IsClean);
    }
}
