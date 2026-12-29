using Jularr.Backend.Logic.Media;

namespace Jularr.Backend.Tests;

[TestClass]
public sealed class GameRomNameTests
{
    [TestMethod]
    [DataRow("Example Quest (USA).gba", "USA", "", null)]
    [DataRow("Example Quest (Europe) (En,De).gba", "Europe", "En,De", null)]
    [DataRow("Example Quest (Japan)", "Japan", "", null)]
    [DataRow("Example Quest (USA, Europe).md", "USA,Europe", "", null)]
    [DataRow("Example Quest (Europe) (En+Fr,De) (Rev 1)", "Europe", "En,Fr,De", "Rev 1")]
    [DataRow("Example Quest (USA) (Beta) (Proto 2).nes", "USA", "", "Beta, Proto 2")]
    [DataRow("Example Quest (2002).gba", "", "", null)]
    [DataRow("example.gba", "", "", null)]
    public void RegionLanguagesAndRevisionAreReadFromTheName(string name, string regions, string languages, string? revision)
    {
        var release = GameRomName.Parse(name);

        Assert.AreEqual(regions, string.Join(',', release.Regions));
        Assert.AreEqual(languages, string.Join(',', release.Languages));
        Assert.AreEqual(revision, release.Revision);
    }
}
