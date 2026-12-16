using ChangeIntelligence.Infrastructure.Git.Execution;

namespace ChangeIntelligence.Infrastructure.Git.Tests;

public class GitCommandTests
{
    private static readonly HashSet<string> ReadOnlyVerbs = ["--version", "status", "config", "diff"];

    private static readonly HashSet<string> ForbiddenWords =
        ["commit", "push", "reset", "clean", "checkout", "switch", "restore", "merge", "rebase", "stash", "gc", "-d", "-D", "-m", "-M"];

    [Fact]
    public void Whitelist_ContainsOnlyReadOnlyCommands()
    {
        Assert.All(GitCommand.All, command =>
        {
            Assert.Contains(command.Arguments[0], ReadOnlyVerbs);
            Assert.DoesNotContain(command.Arguments, ForbiddenWords.Contains);
        });
    }

    [Fact]
    public void ConfigCommand_OnlyLists()
    {
        Assert.Equal(["config", "--list", "--show-scope", "-z"], GitCommand.LocalConfig.Arguments);
    }

    [Fact]
    public void Status_DoesNotRecurseIntoSubmodules()
    {
        Assert.Contains("--ignore-submodules=dirty", GitCommand.Status.Arguments);
    }

    [Fact]
    public void All_ListsEveryPublicCommand()
    {
        var declared = typeof(GitCommand)
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(f => f.FieldType == typeof(GitCommand))
            .Select(f => f.GetValue(null));

        Assert.Equal(declared.Count(), GitCommand.All.Count);
        Assert.All(declared, c => Assert.Contains((GitCommand)c!, GitCommand.All));
    }

    [Fact]
    public void GitCommand_HasNoPublicConstructor()
    {
        Assert.Empty(typeof(GitCommand).GetConstructors());
    }
}
