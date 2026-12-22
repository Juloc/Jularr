using Jularr.Backend.Logic.Media;

namespace Jularr.Web.Tests;

public sealed class GameRomNameTests
{
    [Theory]
    [InlineData("Example Quest (USA).gba", "USA", "", null)]
    [InlineData("Example Quest (Europe) (En,De).gba", "Europe", "En,De", null)]
    [InlineData("Example Quest (Japan)", "Japan", "", null)]
    [InlineData("Example Quest (USA, Europe).md", "USA,Europe", "", null)]
    [InlineData("Example Quest (Europe) (En+Fr,De) (Rev 1)", "Europe", "En,Fr,De", "Rev 1")]
    [InlineData("Example Quest (USA) (Beta) (Proto 2).nes", "USA", "", "Beta, Proto 2")]
    [InlineData("Example Quest (2002).gba", "", "", null)]
    [InlineData("example.gba", "", "", null)]
    public void RegionLanguagesAndRevisionAreReadFromTheName(string name, string regions, string languages, string? revision)
    {
        var release = GameRomName.Parse(name);

        Assert.Equal(regions, string.Join(',', release.Regions));
        Assert.Equal(languages, string.Join(',', release.Languages));
        Assert.Equal(revision, release.Revision);
    }
}
