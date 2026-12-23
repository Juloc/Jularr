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

        private static ReleaseJudgement<BookIdentityMatch> Judge(string title, string release) => Judge(title, release, new AudioPlayEpisode("Die drei ???", 242));

        private static ReleaseJudgement<BookIdentityMatch> Judge(string title, string release, AudioPlayEpisode? episode) =>
            BookReleaseJudge.Judge([title], null,
                new ReleaseOffer(release, 1, "Indexer", 10, release, new Uri("https://indexer.example.test/" + Uri.EscapeDataString(release)), null, 1, null, []) { IsAudiobook = true },
                null, new BookSearch(false, new Dictionary<string, QualitySize>(), true) { WantsAudiobook = true, Episode = episode });
    }
}
