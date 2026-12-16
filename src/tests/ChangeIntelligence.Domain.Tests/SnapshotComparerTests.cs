using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Domain.Repositories;

namespace ChangeIntelligence.Domain.Tests;

public class SnapshotComparerTests
{
    private const string Repo = "/home/user/Projects/demo";
    private const string CommitA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string CommitB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    private static readonly DateTimeOffset T0 = new(2026, 10, 22, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset T1 = T0.AddSeconds(20);

    private static RepositorySnapshot Snapshot(
        DateTimeOffset at,
        string? branch = "main",
        string? head = CommitA,
        params StatusEntry[] entries) => new()
    {
        RepositoryPath = Repo,
        CapturedAtUtc = at,
        Branch = branch,
        HeadCommit = head,
        Entries = entries,
    };

    private static ChangeEvent Single(IReadOnlyList<ChangeEvent> events, EventType type) =>
        Assert.Single(events, e => e.Type == type);

    [Fact]
    public void FirstObservation_ProducesSingleFirstObservedEvent_EvenWithPendingChanges()
    {
        var current = Snapshot(T0, entries:
        [
            new StatusEntry("a.txt", FileChangeKind.Modified),
            new StatusEntry("b.txt", FileChangeKind.Untracked),
        ]);

        var events = SnapshotComparer.Compare(null, current);

        var evt = Assert.Single(events);
        Assert.Equal(EventType.FirstObserved, evt.Type);
        Assert.Equal(Repo, evt.RepositoryPath);
        Assert.Equal(T0, evt.DetectedAtUtc);
        Assert.Contains("main", evt.Summary);
    }

    [Fact]
    public void IdenticalSnapshots_ProduceNoEvents()
    {
        var entries = new[] { new StatusEntry("a.txt", FileChangeKind.Modified) };

        var events = SnapshotComparer.Compare(Snapshot(T0, entries: entries), Snapshot(T1, entries: entries));

        Assert.Empty(events);
    }

    [Fact]
    public void IdenticalSnapshots_WithEntriesInDifferentOrder_ProduceNoEvents()
    {
        var a = new StatusEntry("a.txt", FileChangeKind.Modified);
        var b = new StatusEntry("b.txt", FileChangeKind.Untracked);

        var events = SnapshotComparer.Compare(Snapshot(T0, entries: [a, b]), Snapshot(T1, entries: [b, a]));

        Assert.Empty(events);
    }

    [Fact]
    public void NewHead_OnSameBranch_ProducesNewCommit()
    {
        var events = SnapshotComparer.Compare(Snapshot(T0, head: CommitA), Snapshot(T1, head: CommitB));

        var evt = Assert.Single(events);
        Assert.Equal(EventType.NewCommit, evt.Type);
        Assert.Equal(CommitA, evt.BeforeValue);
        Assert.Equal(CommitB, evt.AfterValue);
        Assert.Equal(T1, evt.DetectedAtUtc);
    }

    [Fact]
    public void FirstCommit_InRepositoryWithoutCommits_ProducesNewCommit()
    {
        var events = SnapshotComparer.Compare(Snapshot(T0, head: null), Snapshot(T1, head: CommitA));

        var evt = Single(events, EventType.NewCommit);
        Assert.Null(evt.BeforeValue);
        Assert.Equal(CommitA, evt.AfterValue);
    }

    [Fact]
    public void BranchSwitch_ProducesBranchChangedOnly_EvenIfHeadMoves()
    {
        var events = SnapshotComparer.Compare(
            Snapshot(T0, branch: "main", head: CommitA),
            Snapshot(T1, branch: "feature", head: CommitB));

        var evt = Assert.Single(events);
        Assert.Equal(EventType.BranchChanged, evt.Type);
        Assert.Equal("main", evt.BeforeValue);
        Assert.Equal("feature", evt.AfterValue);
    }

    [Fact]
    public void EnteringDetachedHead_ProducesBranchChanged()
    {
        var events = SnapshotComparer.Compare(
            Snapshot(T0, branch: "main", head: CommitA),
            Snapshot(T1, branch: null, head: CommitB));

        var evt = Assert.Single(events);
        Assert.Equal(EventType.BranchChanged, evt.Type);
        Assert.Equal("main", evt.BeforeValue);
        Assert.Null(evt.AfterValue);
        Assert.Contains("detached", evt.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MovingHead_WhileDetached_ProducesNewCommit()
    {
        var events = SnapshotComparer.Compare(
            Snapshot(T0, branch: null, head: CommitA),
            Snapshot(T1, branch: null, head: CommitB));

        Assert.Equal(EventType.NewCommit, Assert.Single(events).Type);
    }

    [Theory]
    [InlineData(FileChangeKind.Added, EventType.FileAdded)]
    [InlineData(FileChangeKind.Modified, EventType.FileModified)]
    [InlineData(FileChangeKind.Deleted, EventType.FileDeleted)]
    [InlineData(FileChangeKind.Untracked, EventType.FileUntracked)]
    [InlineData(FileChangeKind.Conflicted, EventType.FileConflicted)]
    public void NewStatusEntry_ProducesMatchingFileEvent(FileChangeKind kind, EventType expected)
    {
        var events = SnapshotComparer.Compare(
            Snapshot(T0),
            Snapshot(T1, entries: [new StatusEntry("src/file.cs", kind)]));

        var evt = Assert.Single(events);
        Assert.Equal(expected, evt.Type);
        Assert.Equal("src/file.cs", evt.FilePath);
    }

    [Fact]
    public void Rename_ProducesFileRenamed_WithOriginalPath()
    {
        var events = SnapshotComparer.Compare(
            Snapshot(T0),
            Snapshot(T1, entries: [new StatusEntry("new.cs", FileChangeKind.Renamed, "old.cs")]));

        var evt = Assert.Single(events);
        Assert.Equal(EventType.FileRenamed, evt.Type);
        Assert.Equal("old.cs", evt.BeforeValue);
        Assert.Equal("new.cs", evt.AfterValue);
        Assert.Equal("new.cs", evt.FilePath);
    }

    [Fact]
    public void KindChange_OnSameFile_ProducesEventForNewKind()
    {
        var events = SnapshotComparer.Compare(
            Snapshot(T0, entries: [new StatusEntry("a.txt", FileChangeKind.Modified)]),
            Snapshot(T1, entries: [new StatusEntry("a.txt", FileChangeKind.Deleted)]));

        var evt = Assert.Single(events);
        Assert.Equal(EventType.FileDeleted, evt.Type);
        Assert.Equal(nameof(FileChangeKind.Modified), evt.BeforeValue);
        Assert.Equal(nameof(FileChangeKind.Deleted), evt.AfterValue);
    }

    [Theory]
    [InlineData(FileChangeKind.Modified)]
    [InlineData(FileChangeKind.Untracked)]
    public void SameStatus_WithNewFingerprint_ProducesFileModified(FileChangeKind kind)
    {
        var before = new StatusEntry("a.txt", kind, Fingerprint: new FileFingerprint(10, T0));
        var after = before with { Fingerprint = new FileFingerprint(12, T1) };

        var events = SnapshotComparer.Compare(Snapshot(T0, entries: [before]), Snapshot(T1, entries: [after]));

        var evt = Assert.Single(events);
        Assert.Equal(EventType.FileModified, evt.Type);
        Assert.Equal("a.txt", evt.FilePath);
        Assert.Contains("nouveau", evt.Summary);
    }

    [Fact]
    public void SameStatus_WithSameFingerprint_ProducesNoEvent()
    {
        var entry = new StatusEntry("a.txt", FileChangeKind.Modified, Fingerprint: new FileFingerprint(10, T0));

        Assert.Empty(SnapshotComparer.Compare(Snapshot(T0, entries: [entry]), Snapshot(T1, entries: [entry])));
    }

    [Fact]
    public void SameStatus_WithMissingFingerprintOnEitherSide_ProducesNoEvent()
    {
        var withPrint = new StatusEntry("a.txt", FileChangeKind.Modified, Fingerprint: new FileFingerprint(10, T0));
        var withoutPrint = withPrint with { Fingerprint = null };

        Assert.Empty(SnapshotComparer.Compare(Snapshot(T0, entries: [withoutPrint]), Snapshot(T1, entries: [withPrint])));
        Assert.Empty(SnapshotComparer.Compare(Snapshot(T0, entries: [withPrint]), Snapshot(T1, entries: [withoutPrint])));
    }

    [Fact]
    public void EntryDisappears_WithoutNewCommit_ProducesFileReverted()
    {
        var events = SnapshotComparer.Compare(
            Snapshot(T0, entries:
            [
                new StatusEntry("a.txt", FileChangeKind.Modified),
                new StatusEntry("b.txt", FileChangeKind.Modified),
            ]),
            Snapshot(T1, entries: [new StatusEntry("b.txt", FileChangeKind.Modified)]));

        var evt = Assert.Single(events);
        Assert.Equal(EventType.FileReverted, evt.Type);
        Assert.Equal("a.txt", evt.FilePath);
    }

    [Fact]
    public void UntrackedFolder_ReplacedByItsStagedContent_IsNotReportedAsReverted()
    {
        // Constaté pendant le pilote : « Ingestion/ » non suivi, puis git add du fichier qu'il contient.
        var events = SnapshotComparer.Compare(
            Snapshot(T0, entries: [new StatusEntry("src/Ingestion/", FileChangeKind.Untracked)]),
            Snapshot(T1, entries: [new StatusEntry("src/Ingestion/PostingIngestionService.cs", FileChangeKind.Added)]));

        var evt = Assert.Single(events);
        Assert.Equal(EventType.FileAdded, evt.Type);
        Assert.Equal("src/Ingestion/PostingIngestionService.cs", evt.FilePath);
    }

    [Fact]
    public void UntrackedFolder_DeletedWithoutReplacement_IsStillReported()
    {
        var events = SnapshotComparer.Compare(
            Snapshot(T0, entries: [new StatusEntry("tmp/", FileChangeKind.Untracked), new StatusEntry("a.txt", FileChangeKind.Modified)]),
            Snapshot(T1, entries: [new StatusEntry("a.txt", FileChangeKind.Modified), new StatusEntry("tmpfile.txt", FileChangeKind.Untracked)]));

        Assert.Equal([EventType.FileUntracked, EventType.FileReverted], events.Select(e => e.Type));
        Assert.Equal("tmp/", events[1].FilePath);
    }

    [Fact]
    public void BecomingClean_WithoutNewCommit_ProducesRevertedAndBecameClean()
    {
        var events = SnapshotComparer.Compare(
            Snapshot(T0, entries: [new StatusEntry("a.txt", FileChangeKind.Modified)]),
            Snapshot(T1));

        Assert.Equal([EventType.FileReverted, EventType.BecameClean], events.Select(e => e.Type));
    }

    [Fact]
    public void Commit_ThatCleansWorkingTree_ProducesNewCommitAndBecameClean_NoReverted()
    {
        var events = SnapshotComparer.Compare(
            Snapshot(T0, head: CommitA, entries: [new StatusEntry("a.txt", FileChangeKind.Modified)]),
            Snapshot(T1, head: CommitB));

        Assert.Equal([EventType.NewCommit, EventType.BecameClean], events.Select(e => e.Type));
    }

    [Fact]
    public void AlreadyClean_StaysClean_ProducesNoBecameClean()
    {
        var events = SnapshotComparer.Compare(Snapshot(T0), Snapshot(T1));

        Assert.Empty(events);
    }

    [Fact]
    public void AllEvents_CarryRepositoryPathAndCurrentTimestamp()
    {
        var events = SnapshotComparer.Compare(
            Snapshot(T0, branch: "main", head: CommitA, entries: [new StatusEntry("a.txt", FileChangeKind.Modified)]),
            Snapshot(T1, branch: "dev", head: CommitB, entries: [new StatusEntry("b.txt", FileChangeKind.Added)]));

        Assert.NotEmpty(events);
        Assert.All(events, e =>
        {
            Assert.Equal(Repo, e.RepositoryPath);
            Assert.Equal(T1, e.DetectedAtUtc);
            Assert.False(string.IsNullOrWhiteSpace(e.Summary));
        });
    }

    [Fact]
    public void ComparingSnapshotsOfDifferentRepositories_Throws()
    {
        var other = Snapshot(T1) with { RepositoryPath = "/elsewhere" };

        Assert.Throws<ArgumentException>(() => SnapshotComparer.Compare(Snapshot(T0), other));
    }
}
