using ChangeIntelligence.Domain.Common;
using ChangeIntelligence.Infrastructure.Git.Discovery;

namespace ChangeIntelligence.Infrastructure.Git.Tests;

public sealed class DiscoveryOptionsTests
{
    [Fact]
    public void DefaultRoots_FollowTheOperatingSystem()
    {
        var expected = OperatingSystem.IsMacOS() ? DiscoveryOptions.MacDefaultRoots : DiscoveryOptions.WindowsDefaultRoots;

        Assert.Equal(expected, DiscoveryOptions.DefaultRoots);
        Assert.Equal(expected, new DiscoveryOptions().Roots);
    }

    [Fact]
    public void MacDefaultRoots_AreUnderTheHomeFolder()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        foreach (var root in DiscoveryOptions.MacDefaultRoots)
        {
            Assert.StartsWith("~/", root);
            Assert.True(PathUtilities.IsSameOrUnder(PathUtilities.Normalize(root), PathUtilities.Normalize(home)), root);
        }

        Assert.Equal(DiscoveryOptions.MacDefaultRoots.Count, DiscoveryOptions.MacDefaultRoots.Distinct().Count());
    }
}
