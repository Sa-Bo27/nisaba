using ChangeIntelligence.Domain.Common;

namespace ChangeIntelligence.Domain.Tests;

public class PathUtilitiesTests
{
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    [Fact]
    public void Expand_Tilde_UsesUserProfile()
    {
        Assert.Equal(Home, PathUtilities.Expand("~"));
        Assert.Equal(Home + "/Projects", PathUtilities.Expand("~/Projects"));
    }

    [Fact]
    public void Expand_UserProfileVariable_ResolvesEvenWhenUndefined()
    {
        // Sous Windows la variable existe ; ailleurs elle est remplacée par le dossier utilisateur.
        Assert.Equal(Path.Combine(Home, "source"), PathUtilities.Normalize(@"%USERPROFILE%\source"));
    }

    [Fact]
    public void Expand_DefinedVariable_IsReplaced()
    {
        var name = "CI_TEST_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(name, "valeur");
        try
        {
            Assert.Equal("valeur/x", PathUtilities.Expand($"%{name}%/x"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    [Fact]
    public void Expand_UnknownVariable_IsLeftUntouched()
    {
        Assert.Equal("%CI_UNDEFINED_VAR_XYZ%/x", PathUtilities.Expand("%CI_UNDEFINED_VAR_XYZ%/x"));
    }

    [Fact]
    public void Normalize_RemovesTrailingSeparatorAndRelativeSegments()
    {
        var baseDir = Path.Combine(Path.GetTempPath(), "a");

        Assert.Equal(baseDir, PathUtilities.Normalize(Path.Combine(baseDir, "b", "..") + Path.DirectorySeparatorChar));
    }

    [Theory]
    [InlineData("work/secret", "work/secret", true)]
    [InlineData("work/secret/repo", "work/secret", true)]
    [InlineData("work/secret-not", "work/secret", false)]
    [InlineData("work", "work/secret", false)]
    public void IsSameOrUnder_RespectsSegmentBoundaries(string path, string parent, bool expected)
    {
        var root = Path.GetTempPath();

        Assert.Equal(expected, PathUtilities.IsSameOrUnder(
            PathUtilities.Normalize(Path.Combine(root, path)),
            PathUtilities.Normalize(Path.Combine(root, parent))));
    }
}
