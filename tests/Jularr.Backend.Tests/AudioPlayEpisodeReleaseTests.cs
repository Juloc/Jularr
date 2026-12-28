using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Logic.Acquisition;

namespace Jularr.Backend.Tests
{
    // Which release names are the wished episode of an audio play series.
    [TestClass]
    public sealed class AudioPlayEpisodeReleaseTests
    {
        private const string Title = "Die drei ??? 242: und das weiße Auge";

        [TestMethod]
        [DataRow("Die.drei.Fragezeichen.242.und.das.weisse.Auge.2026.Hoerspiel.GERMAN.MP3-GRP")]
        [DataRow("Die Drei ??? - 242 - Und das weiße Auge (2026) MP3 320")]
        [DataRow("Die drei ??? Folge 242 und das weiße Auge (Hörspiel)")]
        public void Episode_ItsReleases_AreTakenWithoutAMark(string release)
        {
            var judged = Judge(Title, release);
            Assert.AreEqual((BookIdentityMatch.Matches, null, null), (judged.Match, judged.Rejection, judged.Flag), release);
        }

        [TestMethod]
        public void Episode_TheTitleWithoutSeriesAndNumber_StillAsksForThem()
        {
            Assert.AreEqual(BookIdentityMatch.Matches, Judge("und das weiße Auge", "Die.drei.Fragezeichen.242.und.das.weisse.Auge.Hoerspiel.MP3-GRP").Match);
            Assert.AreEqual(BookIdentityMatch.WrongTitle, Judge("und das weiße Auge", "Die drei ??? - 142 - Und das weiße Auge MP3").Match);
        }

        [TestMethod]
        [DataRow("Die drei ??? - 24 - Und das weiße Auge (2026) MP3")]
        [DataRow("Die drei ??? - 142 - Und das weiße Auge (2026) MP3")]
        [DataRow("Die.drei.Fragezeichen.Kids.242.und.das.weisse.Auge.Hoerspiel.GERMAN.MP3-GRP")]
        [DataRow("Die drei ??? - 241 - 242 - Und das weiße Auge (Hörspiel) MP3")]
        [DataRow("Die drei ??? Box Folge 240-242 und das weiße Auge MP3")]
        public void Episode_OtherEpisodesSeriesAndBoxes_AreNeverTakenByThemselves(string release) =>
            Assert.AreNotEqual(BookIdentityMatch.Matches, Judge(Title, release).Match, release);

        [TestMethod]
        public void OtherBooks_KeepTheAudioPlayMark()
        {
            var judged = Judge("Example Book", "Example Book (Hörspiel) MP3", null);
            Assert.AreEqual("AudioPlay", judged.Flag?.Code);
        }

        // Wished (empty, reading or play), release, mark.
        [TestMethod]
        [DataRow(false, "Example Book (Hörspiel) MP3", "AudioPlay")]
        [DataRow(false, "Example Book (Ungekürzte Lesung) MP3", null)]
        [DataRow(false, "Example Book MP3", null)]
        [DataRow(true, "Example Book (Hörspiel) MP3", null)]
        [DataRow(true, "Example Book Hoerspiel MP3", null)]
        [DataRow(true, "Example Book Audio Drama MP3", null)]
        [DataRow(true, "Example Book (Ungekürzte Lesung) MP3", "OtherEdition")]
        [DataRow(true, "Example Book MP3", "OtherEdition")]
        public void Wish_ForAReadingOrAPlay_TakesOnlyItsOwnByItself(bool play, string release, string? mark)
        {
            var judged = BookReleaseJudge.Judge(["Example Book"], null,
                new ReleaseOffer(release, 1, "Indexer", 10, release, new Uri("https://indexer.example.test/a"), null, 1, null, []) { IsAudiobook = true },
                null, new BookSearch(false, new Dictionary<string, QualitySize>(), true) { WantsAudiobook = true, WantsAudioPlay = play });
            Assert.AreEqual((BookIdentityMatch.Matches, mark), (judged.Match, judged.Flag?.Code), release);
        }

        private static ReleaseJudgement<BookIdentityMatch> Judge(string title, string release) => Judge(title, release, new AudioPlayEpisode("Die drei ???", 242));

        private static ReleaseJudgement<BookIdentityMatch> Judge(string title, string release, AudioPlayEpisode? episode) =>
            BookReleaseJudge.Judge([title], null,
                new ReleaseOffer(release, 1, "Indexer", 10, release, new Uri("https://indexer.example.test/" + Uri.EscapeDataString(release)), null, 1, null, []) { IsAudiobook = true },
                null, new BookSearch(false, new Dictionary<string, QualitySize>(), true) { WantsAudiobook = true, Episode = episode });
    }
}
