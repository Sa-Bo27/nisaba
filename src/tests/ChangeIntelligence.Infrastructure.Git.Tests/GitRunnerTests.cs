using ChangeIntelligence.Infrastructure.Git.Execution;

namespace ChangeIntelligence.Infrastructure.Git.Tests;

public class GitRunnerTests
{
    [Fact]
    public async Task Version_Succeeds()
    {
        var runner = new GitRunner("git", TimeSpan.FromSeconds(10));

        var result = await runner.RunAsync(GitCommand.Version, null, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.StartsWith("git version", result.StandardOutput);
    }

    [Fact]
    public async Task MissingExecutable_ThrowsGitExecutionException()
    {
        var runner = new GitRunner("git-introuvable-" + Guid.NewGuid().ToString("N"), TimeSpan.FromSeconds(10));

        var ex = await Assert.ThrowsAsync<GitExecutionException>(
            () => runner.RunAsync(GitCommand.Version, null, CancellationToken.None));
        Assert.False(ex.TimedOut);
    }

    [Fact]
    public async Task SlowCommand_ExceedingTimeout_ThrowsGitExecutionException_Promptly()
    {
        using var fakeGit = FakeGit.AlwaysSlow();
        var runner = new GitRunner(fakeGit.Path, TimeSpan.FromMilliseconds(500));
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        var ex = await Assert.ThrowsAsync<GitExecutionException>(
            () => runner.RunAsync(GitCommand.Version, null, CancellationToken.None));

        Assert.Contains("délai", ex.Message);
        Assert.True(ex.TimedOut);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"Arrêt trop lent : {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task CallerCancellation_ThrowsOperationCanceled_Promptly()
    {
        using var fakeGit = FakeGit.AlwaysSlow();
        var runner = new GitRunner(fakeGit.Path, TimeSpan.FromSeconds(60));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => runner.RunAsync(GitCommand.Version, null, cts.Token));

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"Arrêt trop lent : {stopwatch.Elapsed}");
    }
}
