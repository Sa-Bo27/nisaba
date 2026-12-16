using ChangeIntelligence.Agent.Platform;

namespace ChangeIntelligence.Agent.Tests;

public sealed class SingleInstanceLockTests : IDisposable
{
    private readonly string _directory = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "ci-tests", "lock-" + Guid.NewGuid().ToString("N"))).FullName;

    private string LockFile => Path.Combine(_directory, "agent.lock");

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void SecondAcquire_FailsWhileFirstIsHeld()
    {
        using var first = SingleInstanceLock.TryAcquire(LockFile);

        Assert.NotNull(first);
        Assert.Null(SingleInstanceLock.TryAcquire(LockFile));
    }

    [Fact]
    public void Release_AllowsNewAcquire_AndRemovesFile()
    {
        SingleInstanceLock.TryAcquire(LockFile)!.Dispose();

        Assert.False(File.Exists(LockFile));
        using var again = SingleInstanceLock.TryAcquire(LockFile);
        Assert.NotNull(again);
    }

    [Fact]
    public void LeftoverFileFromCrashedAgent_DoesNotBlock()
    {
        File.WriteAllText(LockFile, "12345");

        using var acquired = SingleInstanceLock.TryAcquire(LockFile);

        Assert.NotNull(acquired);
    }
}
