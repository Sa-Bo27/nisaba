using ChangeIntelligence.Domain.Changes;
using ChangeIntelligence.Infrastructure.Git.Execution;
using ChangeIntelligence.Infrastructure.Git.Readers;

namespace ChangeIntelligence.Infrastructure.Git.Tests;

public sealed class CommitLogReaderTests : IDisposable
{
    private readonly TempGitRepository _repo = TempGitRepository.Create();
    private readonly CommitLogReader _reader = new(new GitRunner("git", TimeSpan.FromSeconds(10)));

    public void Dispose() => _repo.Dispose();

    private string CommitWith(string author, params string[] messageParagraphs)
    {
        _repo.Write($"file-{Guid.NewGuid():N}.txt", "x");
        _repo.Git("add", "-A");
        var arguments = new List<string> { "-c", $"user.name={author}", "commit" };
        foreach (var paragraph in messageParagraphs)
        {
            arguments.AddRange(["-m", paragraph]);
        }

        _repo.Git([.. arguments]);
        return _repo.Head();
    }

    [Fact]
    public async Task NewCommits_AreRead_WithFullMessageAuthorAndDate_NewestFirst()
    {
        var before = CommitWith("Test", "Base");
        CommitWith("Zoé Dupré", "Ajoute l'ingestion des sources", "Détail du changement.\nDeuxième ligne : café, accents.");
        var after = CommitWith("Bob", "Corrige le build");

        var log = await _reader.ReadAsync(_repo.Path, before, after, CancellationToken.None);

        Assert.NotNull(log);
        Assert.False(log.Truncated);
        Assert.Equal(2, log.Commits.Count);
        Assert.Equal((after, "Bob", "Corrige le build"), (log.Commits[0].Sha, log.Commits[0].Author, log.Commits[0].Message));

        var detailed = log.Commits[1];
        Assert.Equal("Zoé Dupré", detailed.Author);
        Assert.Equal("Ajoute l'ingestion des sources", detailed.Subject);
        Assert.Equal("Ajoute l'ingestion des sources\n\nDétail du changement.\nDeuxième ligne : café, accents.", detailed.Message);
        Assert.Equal(TimeSpan.Zero, detailed.AuthoredAtUtc.Offset);
        Assert.True(DateTimeOffset.UtcNow - detailed.AuthoredAtUtc < TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task FirstCommitOfRepository_IsRead_WithoutPreviousHead()
    {
        var head = CommitWith("Test", "Initial commit");

        var log = await _reader.ReadAsync(_repo.Path, null, head, CancellationToken.None);

        Assert.Equal("Initial commit", Assert.Single(log!.Commits).Message);
    }

    [Fact]
    public async Task LargePull_IsCappedAndMarkedTruncated()
    {
        var before = CommitWith("Test", "Base");
        for (var i = 1; i <= CommitLog.MaxCommits + 5; i++)
        {
            CommitWith("Test", $"Commit {i}");
        }

        var log = await _reader.ReadAsync(_repo.Path, before, _repo.Head(), CancellationToken.None);

        Assert.True(log!.Truncated);
        Assert.Equal(CommitLog.MaxCommits, log.Commits.Count);
        Assert.Equal($"Commit {CommitLog.MaxCommits + 5}", log.Commits[0].Subject);
    }

    [Fact]
    public async Task HeadMovedBackwards_ReturnsNoCommits()
    {
        var older = CommitWith("Test", "Ancien");
        var newer = CommitWith("Test", "Récent");

        // reset vers un ancêtre : aucun commit « arrivé » entre l'ancien et le nouveau HEAD.
        var log = await _reader.ReadAsync(_repo.Path, newer, older, CancellationToken.None);

        Assert.Empty(log!.Commits);
    }

    [Fact]
    public async Task UnknownCommit_ReturnsNull_InsteadOfThrowing()
    {
        CommitWith("Test", "Base");

        var log = await _reader.ReadAsync(_repo.Path, null, new string('a', 40), CancellationToken.None);

        Assert.Null(log);
    }

    [Theory]
    [InlineData("--output=/tmp/x")]
    [InlineData("HEAD")]
    [InlineData("abc")]
    [InlineData("a1b2;rm")]
    public void CommitLogCommand_RejectsAnythingButShas(string value)
    {
        Assert.Throws<ArgumentException>(() => GitCommand.CommitLog(null, value, 5));
        Assert.Throws<ArgumentException>(() => GitCommand.CommitLog(value, "abcdef1", 5));
    }

    [Fact]
    public void CommitLogCommand_IsReadOnlyLog_EndingWithPathSeparator()
    {
        var command = GitCommand.CommitLog("abcdef1", "1234567", 21);

        Assert.Equal("log", command.Arguments[0]);
        Assert.Equal("abcdef1..1234567", command.Arguments[^2]);
        Assert.Equal("--", command.Arguments[^1]);
    }
}
