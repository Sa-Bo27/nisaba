using ChangeIntelligence.Domain.Changes;

namespace ChangeIntelligence.Domain.Tests;

public sealed class HistoryImportTests
{
    private const string Repo = "/repos/alpha";
    private static readonly DateTimeOffset Day = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static HistoricalCommit Commit(string sha, int day, string message = "Travail", string? parent = "0000aaa") =>
        new(new CommitInfo(sha, "Alice", Day.AddDays(day), message), parent);

    [Fact]
    public void EachCommit_BecomesANewCommitEvent_DatedAtItsAuthorDate_OldestFirst()
    {
        var events = HistoryImport.ToEvents(Repo, [Commit("ccc3", 3), Commit("aaa1", 1, parent: null), Commit("bbb2", 2)], new HashSet<string>());

        Assert.Equal(["aaa1", "bbb2", "ccc3"], events.Select(e => e.AfterValue));
        Assert.All(events, e => Assert.Equal(EventType.NewCommit, e.Type));
        Assert.Equal([Day.AddDays(1), Day.AddDays(2), Day.AddDays(3)], events.Select(e => e.DetectedAtUtc));
        Assert.Null(events[0].BeforeValue);
        Assert.Equal("0000aaa", events[1].BeforeValue);
        Assert.All(events, e => Assert.Equal(e.AfterValue, Assert.Single(e.Commits!.Commits).Sha));
        Assert.All(events, e => Assert.False(e.Commits!.Truncated));
    }

    [Fact]
    public void KnownAndRepeatedCommits_AreImportedOnce()
    {
        var events = HistoryImport.ToEvents(Repo, [Commit("aaa1", 1), Commit("bbb2", 2), Commit("bbb2", 2)], new HashSet<string> { "aaa1" });

        Assert.Equal("bbb2", Assert.Single(events).AfterValue);
    }

    [Fact]
    public void Summary_SaysTheCommitWasImported_WithItsSubjectOnly()
    {
        var long_subject = new string('x', HistoryImport.MaxSubjectLength + 50);
        var events = HistoryImport.ToEvents(Repo, [Commit("aaa1", 1, "Corrige le calcul\n\nDétails"), Commit("bbb2", 2, long_subject)], new HashSet<string>());

        Assert.Equal(HistoryImport.SummaryPrefix + "Corrige le calcul", events[0].Summary);
        Assert.Equal(HistoryImport.SummaryPrefix.Length + HistoryImport.MaxSubjectLength + 1, events[1].Summary.Length);
        Assert.EndsWith("…", events[1].Summary);
        Assert.Equal("Corrige le calcul\n\nDétails", events[0].Commits!.Commits[0].Message);
    }
}
