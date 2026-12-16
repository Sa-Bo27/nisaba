namespace ChangeIntelligence.Infrastructure.Git.Execution;

public sealed record GitCommandResult(int ExitCode, string StandardOutput, string StandardError, TimeSpan Duration)
{
    public bool Succeeded => ExitCode == 0;
}

/// <summary>Git n'a pas pu être lancé ou n'a pas répondu à temps.</summary>
public sealed class GitExecutionException(string message, Exception? inner = null, bool timedOut = false) : Exception(message, inner)
{
    /// <summary>Git a été arrêté faute de réponse dans le délai configuré.</summary>
    public bool TimedOut { get; } = timedOut;
}
