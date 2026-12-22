using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Logic.Library;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class MusicTrackMatchingTests
    {
        // Two songs on the first disc, two on the second.
        private static readonly MusicSongData[] Songs = [new(1, 1, "Morning"), new(2, 1, "Noon"), new(3, 2, "Evening"), new(4, 2, "Night (Remastered)")];

        [TestMethod]
        public void CompleteIncompleteAndLargerAlbums_BindWhatFits()
        {
            var complete = new[] { Tagged("a", 1, 1, "Morning"), Tagged("b", 1, 2, "noon"), Tagged("c", 2, 1, "Evening"), Tagged("d", 2, 2, "Night") };
            Assert.AreEqual("a=1 b=2 c=3 d=4", Match(complete));
            Assert.AreEqual("a=1 d=4", Match(complete[0], complete[3]));
            Assert.AreEqual("a=1 b=2 c=3 d=4", Match([.. complete, Tagged("e", 3, 1, "Morning (Demo)"), Tagged("f", 3, 2, "Dawn")]));
            Assert.AreEqual("a=1", Match(Tagged("a", 1, 1, "Morning (Remastered)")));
        }

        [TestMethod]
        public void TitleBeatsNumber_AndAnUnknownTitleIsNotBoundByNumber()
        {
            Assert.AreEqual("a=2 b=1 c=3", Match(Tagged("a", 1, 1, "Noon"), Tagged("b", 1, 2, "Morning"), Tagged("c", 9, 9, "Evening")));
            Assert.AreEqual("", Match(Tagged("a", 1, 1, "Something Else")));
            Assert.AreEqual("a=2 b=3", Match(new MusicFileClaim("a", 1, 2), new MusicFileClaim("b", null, null, "Evening")));
            Assert.AreEqual("a=3", Match(new MusicFileClaim("a", 2, 1)));
        }

        [TestMethod]
        public void UntaggedFiles_SayItInTheirNames()
        {
            Assert.AreEqual("01 - Morning.flac=1 1-02.flac=2 CD 2/01 Evening.flac=3 CD 2/02 - x.flac=4",
                Match(new("01 - Morning.flac"), new("1-02.flac"), new("CD 2/01 Evening.flac"), new("CD 2/02 - x.flac")));
            Assert.AreEqual("02 - Morning.flac=1", Match(new MusicFileClaim("02 - Morning.flac")));
            Assert.AreEqual("99 Lights.flac=1", MatchOn([new(1, null, "99 Lights")], true, new MusicFileClaim("99 Lights.flac")));
        }

        [TestMethod]
        public void NothingKnown_BindsByNaturalOrderOnlyWhenTheCountsAgree()
        {
            MusicFileClaim[] files = [new("side j.flac"), new("side b.flac"), new("side a.flac"), new("side k.flac")];
            Assert.AreEqual("side a.flac=1 side b.flac=2 side j.flac=3 side k.flac=4", Match(files));
            Assert.AreEqual("", Match(files[..3]));
        }

        [TestMethod]
        public void TwoFilesOfOneSong_ShareItOnlyWhereAsked()
        {
            var files = new[] { Tagged("a.flac", 1, 1, "Morning"), Tagged("a.mp3", 1, 1, "Morning") };
            Assert.AreEqual("a.flac=1 a.mp3=1", Match(files));
            Assert.AreEqual("", MatchOn(Songs, false, files));
            Assert.AreEqual("", Match(new("x", null, null, "Noon"), new("y", null, 7, "Noon")));
        }

        [TestMethod]
        public void TheRecordingBinds_AndTheLengthOnlyDecidesBetweenSongsOfTheSameName()
        {
            MusicSongData[] songs =
            [
                new(1, 1, "Intro", "11111111-0000-0000-0000-000000000001", 60_000), new(2, 1, "Intro", "11111111-0000-0000-0000-000000000002", 200_000),
                new(3, 1, "Outro", "11111111-0000-0000-0000-000000000003", 90_000)
            ];

            // The recording wins over a wrong title and number.
            Assert.AreEqual("a=3", MatchOn(songs, true, new MusicFileClaim("a", 1, 1, "Intro", "11111111-0000-0000-0000-000000000003")));

            // A recording no song of this album has is ignored; then the length picks among the two of that name, or nothing is bound.
            Assert.AreEqual("a=2", MatchOn(songs, true, new MusicFileClaim("a", null, null, "Intro", "99999999-0000-0000-0000-000000000009", 202_500)));
            Assert.AreEqual("", MatchOn(songs, true, new MusicFileClaim("a", null, null, "Intro", DurationMs: 130_000)));
            Assert.AreEqual("", MatchOn(songs, true, new MusicFileClaim("a", null, null, "Intro")));

            // A length alone never binds.
            Assert.AreEqual("", MatchOn(songs, true, new MusicFileClaim("a", null, null, "Something Else", DurationMs: 90_000)));
        }

        private static MusicFileClaim Tagged(string path, int disc, int track, string title) => new(path, disc, track, title);

        private static string Match(params MusicFileClaim[] files) => MatchOn(Songs, true, files);

        private static string MatchOn(MusicSongData[] songs, bool sharesSongs, params MusicFileClaim[] files) =>
            string.Join(' ', MusicTrackMatching.Match(songs, files, sharesSongs).OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "=" + pair.Value));
    }
}
