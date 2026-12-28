using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Logic.Acquisition;

namespace Jularr.Backend.Tests
{
    // An album is as good as its weakest song, and a release is weighed by its year and number of songs.
    [TestClass]
    public sealed class MusicAlbumQualityTests
    {
        private const string Definition = """{"AllowedQualities":["FLAC","MP3-320"],"QualityOrder":["FLAC","MP3-320"],"UpgradeAllowed":true,"UpgradeCutoffQuality":"FLAC"}""";

        [TestMethod]
        public void AlbumWithOneWeakerSong_TakesABetterRelease_AndOneThatIsMetTakesNone()
        {
            var mixed = Target("FLAC", "MP3-320");
            var profile = AcquisitionSelectionLogic.ReadProfile(mixed);
            Assert.AreEqual("MP3-320", AcquisitionSelectionLogic.Installed(profile, mixed)!.Value.Quality);
            Assert.AreEqual("Artist - Album (2019) [FLAC]", Select(mixed, "Artist - Album (2019) [FLAC]").Winner!.Candidate.Parsed!.RawTitle);
            Assert.IsNull(Select(mixed, "Artist - Album (2019) MP3 320").Winner);

            var met = Target("FLAC", "FLAC");
            Assert.IsFalse(AcquisitionSelectionLogic.NeedsUpgrade(profile, AcquisitionSelectionLogic.Installed(profile, met)!.Value));
            Assert.IsNull(Select(met, "Artist - Album (2019) [FLAC]", "Artist - Album (2019) MP3 320").Winner);

            // The release the files came from is not taken again, whatever its name promises.
            Assert.IsNull(Select(mixed, "Artist - Album [FLAC] taken").Winner);
        }

        [TestMethod]
        public void AlbumWithSongsMissing_TakesAnotherReleaseOfItsQuality_NotAWorseOne()
        {
            var partial = Target(3, "FLAC", "FLAC");
            Assert.IsNotNull(Select(partial, "Artist - Album (2019) [FLAC]").Winner);
            Assert.IsNull(Select(partial, "Artist - Album (2019) MP3 320").Winner);
            Assert.IsNull(Select(partial, "Artist - Album [FLAC] taken").Winner);
            Assert.IsNull(Select(Target(2, "FLAC", "FLAC"), "Artist - Album (2019) [FLAC]").Winner);
        }

        [TestMethod]
        [DataRow("Artist - Album (2019) [FLAC]", "Matches")]
        [DataRow("Artist - Album (2024) [FLAC]", "Matches")]
        [DataRow("Artist - Album [FLAC]", "Matches")]
        [DataRow("Artist - Album (1991) [FLAC]", "AmbiguousTitle")]
        [DataRow("Artist - Album (1991 2021 Remaster) [FLAC]", "Matches")]
        [DataRow("Artist - Album (2019) 3 Tracks [FLAC]", "AmbiguousTitle")]
        [DataRow("Artist - Album (2019) 14 Tracks [FLAC]", "Matches")]
        public void Release_OfAnEarlierYearOrFewSongs_IsAnotherAlbum(string release, string expected) =>
            Assert.AreEqual(expected, MusicReleaseJudge.Judge(["Album"], "Artist", Offer(release), 2019, 12).Match.ToString());

        [TestMethod]
        public void Release_OfTheAlbumsYearAndSongs_WeighsMore() =>
            Assert.AreEqual((10, 0), (MusicReleaseJudge.Judge(["Album"], "Artist", Offer("Artist - Album (2019) 12 Tracks"), 2019, 12).Points.Sum(point => point.Points),
                MusicReleaseJudge.Judge(["Album"], "Artist", Offer("Artist - Album (2024)"), 2019, 12).Points.Sum(point => point.Points)));

        // One present file a song, all from the release "Artist - Album [FLAC] taken".
        private static WantedTargetData Target(params string[] qualities) => Target(qualities.Length, qualities);

        private static WantedTargetData Target(int songs, params string[] qualities)
        {
            var files = "[" + string.Join(',', qualities.Select((quality, index) => "{\"Quality\":\"" + quality + "\",\"WorkUnitId\":" + (index + 1)
                + ",\"Facts\":{\"ReleaseName\":\"Artist - Album [FLAC] taken\",\"SizeBytes\":30000000,\"IndexerFlags\":[],\"Movie\":false,\"OriginalLanguage\":null,\"Year\":2019,\"MediaTypeId\":6}}")) + "]";
            return new(1, 1, MediaType.Music, null, "Album", 2019, [], 1, "Music", Definition, [], false, true, false, 0, [], [], "Artist", null, null, files, trackCount: songs);
        }

        private static ReleaseOffer Offer(string title) =>
            new(title, 1, "Indexer", 0, title, new Uri("https://example.org/" + Uri.EscapeDataString(title)), null, 300_000_000, null, ["title"]);

        private static SelectionResult Select(WantedTargetData target, params string[] titles) =>
            AcquisitionSelectionLogic.Select(AcquisitionSelectionLogic.ReadProfile(target), target, AcquisitionKind.Music, null, titles.Select(Offer), automatic: true);
    }
}
