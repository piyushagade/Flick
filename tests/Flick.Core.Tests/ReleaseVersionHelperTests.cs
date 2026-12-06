using Flick.Core.Services;
using Xunit;

namespace Flick.Core.Tests;

public class ReleaseVersionHelperTests
{
    [Theory]
    [InlineData("v1.9.1", "1.9.0", true)]
    [InlineData("1.10.0", "1.9.0", true)]
    [InlineData("v2.0.0-beta.1", "1.9.0", true)]
    [InlineData("v1.9.0", "1.9.0", false)]
    [InlineData("v1.8.2", "1.9.0", false)]
    [InlineData("invalid", "1.9.0", false)]
    public void IsNewerVersion_ComparesTagsCorrectly(string tag, string current, bool expected)
    {
        var currentVer = Version.Parse(current);
        Assert.Equal(expected, ReleaseVersionHelper.IsNewerVersion(tag, currentVer));
    }

    [Fact]
    public void SelectBestAsset_PrefersWinX64ZipOverExe()
    {
        var assets = new List<ReleaseAssetInfo>
        {
            new("Flick-Setup.exe", "https://example.com/setup.exe", 1000),
            new("Flick-win-x64.zip", "https://example.com/flick-win-x64.zip", 2000),
            new("Flick-symbols.pdb", "https://example.com/symbols.pdb", 500)
        };

        var best = ReleaseVersionHelper.SelectBestAsset(assets);
        Assert.NotNull(best);
        Assert.Equal("Flick-win-x64.zip", best!.Name);
    }

    [Fact]
    public void SelectBestAsset_FallsBackToExeWhenNoZip()
    {
        var assets = new List<ReleaseAssetInfo>
        {
            new("README.txt", "https://example.com/readme.txt", 100),
            new("Flick.exe", "https://example.com/Flick.exe", 5000)
        };

        var best = ReleaseVersionHelper.SelectBestAsset(assets);
        Assert.NotNull(best);
        Assert.Equal("Flick.exe", best!.Name);
    }
}
