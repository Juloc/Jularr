using System.Text.Json;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Library;

namespace Jularr.Backend.Tests
{
    // A video leaves the library for a newly imported one only when no sound or subtitle language somebody wants is lost with it; the tracks read from both files decide.
    [TestClass]
    public sealed class VideoWantedLanguageTests
    {
        private const string Definition = """{"AllowedQualities":["Bluray-1080p","WEBDL-1080p"],"QualityOrder":["Bluray-1080p","WEBDL-1080p"],"UpgradeAllowed":true,"UpgradeCutoffQuality":"Bluray-1080p"}""";
        private const string Low = "WEBDL-1080p";
        private const string High = "Bluray-1080p";

        private static readonly string[] German = ["ger"];
        private static readonly string[] Indonesian = ["ind"];

        private static WantedTargetData Target(params string[] chains) =>
            new(1, 1, MediaType.Movie, null, "Example Movie", 2020, [], 1, "Movies", Definition, [], false, true, false, 0, [], [], null, null, null, "[]", originalLanguage: "ja", languageChains: chains);

        private static string Tracks(string[] sound, string[]? subtitles = null, bool probed = true, params string[] sidecars) => JsonSerializer.Serialize(
            new[] { new { RelativePath = "Example Movie.mkv", IsSubtitle = false, IsProbed = probed, Audio = sound, Subtitles = subtitles ?? [] } }
                .Concat(sidecars.Select(path => new { RelativePath = path, IsSubtitle = true, IsProbed = false, Audio = Array.Empty<string>(), Subtitles = Array.Empty<string>() })));

        private static string Facts(string languages) =>
            "{\"ReleaseName\":\"Example.Movie.2020." + languages + "1080p.WEB-DL.H264-AAA\",\"SizeBytes\":4000000000,\"IndexerFlags\":[],\"Movie\":true,\"OriginalLanguage\":\"ja\",\"Year\":2020,\"MediaTypeId\":1}";

        private static bool Replaces(string earlier, string replacing, string earlierQuality = Low, string newQuality = Low, string earlierName = "", string newName = "", string[]? household = null, params string[] chains)
        {
            var target = Target(chains.Length > 0 ? chains : ["de||1", "id||1"]);
            var file = new ReplacedFileData(1, 2, 1, "/films", "a.mkv", earlierQuality, 1, newQuality, 1, Facts(earlierName), Facts(newName), earlier, replacing);
            var others = (household ?? []).Select(language => (language, (string?)null)).ToArray();
            return ReplacementLogic.Replaces(AcquisitionSelectionLogic.ReadProfile(target), AcquisitionSelectionLogic.Chains(target), others, file);
        }

        [TestMethod]
        [DataRow(Low, Low)]
        [DataRow(Low, High)]
        [DataRow(High, Low)]
        public void GermanOnlyAndIndonesianOnly_BothStay(string germanQuality, string indonesianQuality)
        {
            Assert.IsFalse(Replaces(Tracks(German), Tracks(Indonesian), germanQuality, indonesianQuality, "German.", "Indonesian."));
            Assert.IsFalse(Replaces(Tracks(Indonesian), Tracks(German), indonesianQuality, germanQuality, "Indonesian.", "German."));
        }

        [TestMethod]
        public void GermanSoundWithIndonesianSubtitles_ReplacesGermanOnlyAndJapaneseOnly()
        {
            var both = Tracks(German, Indonesian);

            Assert.IsTrue(Replaces(Tracks(German), both, Low, High, "German.", "German."));
            Assert.IsTrue(Replaces(Tracks(["jpn"]), both, newName: "German."));
        }

        [TestMethod]
        public void IndonesianSound_IsNotReplacedByIndonesianSubtitles()
        {
            Assert.IsFalse(Replaces(Tracks(Indonesian), Tracks(German, Indonesian), Low, High, "Indonesian.", "German."));
            // Subtitles are covered by sound.
            Assert.IsTrue(Replaces(Tracks(German, Indonesian), Tracks(["ger", "ind"]), Low, High, "German.", "German.Indonesian."));
        }

        [TestMethod]
        public void GermanReplacesJapaneseOnly_AndNotTheOtherWayRound()
        {
            Assert.IsTrue(Replaces(Tracks(["jpn"]), Tracks(German), High, Low, newName: "German."));
            Assert.IsFalse(Replaces(Tracks(German), Tracks(["por", "jpn"]), Low, High, "German.", "Portuguese."));
            Assert.IsFalse(Replaces(Tracks(Indonesian), Tracks(["por", "jpn"]), Low, High, "Indonesian.", "Portuguese."));
        }

        [TestMethod]
        public void SameLanguages_TheBetterQualityReplaces()
        {
            Assert.IsTrue(Replaces(Tracks(German), Tracks(["de"]), Low, High, "German.", "German."));
            Assert.IsFalse(Replaces(Tracks(German), Tracks(["deu"]), High, Low, "German.", "German."));
        }

        [TestMethod]
        [DataRow("")]
        [DataRow("und")]
        [DataRow("xx")]
        public void TracksNotSurelyRead_NothingGoes(string code)
        {
            string[] unread = code.Length == 0 ? [] : [code];

            Assert.IsFalse(Replaces(Tracks(unread), Tracks(["ger", "ind"]), Low, High, newName: "German.Indonesian."));
            Assert.IsFalse(Replaces(Tracks(["jpn"]), Tracks(unread, Indonesian), Low, High, newName: "German."));
            Assert.IsFalse(Replaces(Tracks(["jpn"], probed: false), Tracks(German), Low, High, newName: "German."));
            Assert.IsFalse(Replaces(Tracks(["jpn"]), Tracks(German, probed: false), Low, High, newName: "German."));
        }

        [TestMethod]
        public void SubtitleFilesBesideAVideo_CountAsItsSubtitles()
        {
            var earlier = Tracks(German, sidecars: "Example Movie.id.srt");

            Assert.IsFalse(Replaces(earlier, Tracks(German), Low, High, "German.", "German."));
            Assert.IsTrue(Replaces(earlier, Tracks(German, Indonesian), Low, High, "German.", "German."));
            Assert.IsTrue(Replaces(earlier, Tracks(German, sidecars: "Example Movie.id.ass"), Low, High, "German.", "German."));
        }

        [TestMethod]
        public void EnglishAsASecondLanguage_KeepsNoFile_OnceTheFirstLanguageIsThere()
        {
            var english = Tracks(["eng"]);

            Assert.IsTrue(Replaces(english, Tracks(German), newName: "German.", chains: ["de|en|1"]));
            // As long as the new file lacks that first language, the English one stays.
            Assert.IsFalse(Replaces(english, Tracks(["jpn"]), Low, High, chains: ["de|en|1"]));
            Assert.IsFalse(Replaces(english, Tracks(German), newName: "German.", chains: ["de||1", "id|en|1"]));
            // Another second language counts as a first one does, and English that somebody wants first always counts.
            Assert.IsFalse(Replaces(Tracks(["jpn"]), Tracks(German), newName: "German.", chains: ["de|ja|1"]));
            Assert.IsFalse(Replaces(english, Tracks(German), newName: "German.", chains: ["de|en|1", "en||1"]));
        }

        [TestMethod]
        public void TheWholeHouseholdCounts_NotOnlyThoseWhoRequested()
        {
            string[] german = ["de||1"];

            Assert.IsTrue(Replaces(Tracks(Indonesian), Tracks(German), Low, High, newName: "German.", chains: german));
            Assert.IsFalse(Replaces(Tracks(Indonesian), Tracks(German), Low, High, newName: "German.", household: ["id"], chains: german));
        }

        [TestMethod]
        [DataRow(Low, Low, true)]
        [DataRow(Low, High, true)]
        [DataRow(High, Low, false)]
        public void MoreWantedSubtitles_ReplaceUnlessTheQualityIsLower(string earlierQuality, string newQuality, bool replaces)
        {
            Assert.AreEqual(replaces, Replaces(Tracks(German), Tracks(German, Indonesian), earlierQuality, newQuality, "German.", "German."));
        }

        [TestMethod]
        [DataRow(Low, Low)]
        [DataRow(High, Low)]
        public void MoreWantedSound_ReplacesAtAnyQuality(string earlierQuality, string newQuality)
        {
            Assert.IsTrue(Replaces(Tracks(German), Tracks(["ger", "ind"]), earlierQuality, newQuality, "German.", "German."));
            // Subtitles the old file had become sound: that is more sound too.
            Assert.IsTrue(Replaces(Tracks(German, Indonesian), Tracks(["ger", "ind"]), earlierQuality, newQuality, "German.", "German."));
        }

        [TestMethod]
        public void NothingMoreThatIsWanted_OrAnUnknownQuality_ReplacesNothingByItself()
        {
            Assert.IsFalse(Replaces(Tracks(German), Tracks(["ger", "por"], ["por"]), newName: "German.", earlierName: "German."));
            Assert.IsFalse(Replaces(Tracks(German), Tracks(German), newName: "German.", earlierName: "German."));
            Assert.IsFalse(Replaces(Tracks(German), Tracks(["ger", "ind"]), "DVD", Low, "German.", "German."));
            Assert.IsFalse(Replaces(Tracks(German), Tracks(["ger", "ind"]), Low, "DVD", "German.", "German."));
        }

        [TestMethod]
        [DataRow("")]
        [DataRow("und")]
        [DataRow("xx")]
        public void AnEarlierSoundTrackWithoutALanguage_KeepsTheFile(string code)
        {
            Assert.IsFalse(Replaces(Tracks(["jpn", code]), Tracks(German), Low, High, newName: "German."));
            Assert.IsTrue(Replaces(Tracks(["jpn"]), Tracks(["ger", code]), Low, High, newName: "German."));
        }

        [TestMethod]
        public void Books_AreJudgedAsBefore()
        {
            var target = new WantedTargetData(1, 1, MediaType.Book, null, "Example Book", 2020, [], 1, "Books",
                """{"AllowedQualities":["EPUB","PDF"],"QualityOrder":["EPUB","PDF"],"UpgradeAllowed":true,"UpgradeCutoffQuality":"EPUB"}""", [], false, true, false, 0, [], [], null, null, null, "[]", originalLanguage: "ja", languageChains: ["de||1"]);
            var file = new ReplacedFileData(1, 2, 1, "/books", "a.pdf", "PDF", 1, "EPUB", 1);

            Assert.IsTrue(ReplacementLogic.Replaces(AcquisitionSelectionLogic.ReadProfile(target), AcquisitionSelectionLogic.Chains(target), [], file));
        }
    }
}
