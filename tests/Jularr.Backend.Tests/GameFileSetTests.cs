using Jularr.Backend.Logic.Media;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class GameFileSetTests
    {
        // Each set as "path:number" in its order, the number left out for tracks.
        private static string[] Sets(string[] paths, params (string Path, string Text)[] texts) =>
            [.. GameFileSet.Find(paths, texts.ToDictionary(text => text.Path, text => text.Text, StringComparer.Ordinal))
                .Select(set => string.Join(' ', set.Files.Select(file => file.Path + (file.PartNumber is { } number ? ":" + number : "")))).Order(StringComparer.Ordinal)];

        private static string Cue(params string[] files) => string.Concat(files.Select(file => $"FILE \"{file}\" BINARY\r\n  TRACK 01 MODE2/2352\r\n    INDEX 01 00:00:00\r\n"));

        [TestMethod]
        public void FileSet_PlaylistStartsItsDiscsInItsOrderWithTheirTracks()
        {
            var sets = Sets(["q/quest.m3u", "q/b.cue", "q/b.bin", "q/a.cue", "q/a.bin"],
                ("q/quest.m3u", "#EXTM3U\nb.cue\r\na.cue\n"), ("q/b.cue", Cue("b.bin")), ("q/a.cue", Cue("a.bin")));
            CollectionAssert.AreEqual(new[] { "q/quest.m3u:1 q/b.cue:2 q/a.cue:3 q/a.bin q/b.bin" }, sets);
        }

        [TestMethod]
        public void FileSet_SheetTakesTheTracksItNamesOrWithoutItsTextThoseNamedLikeIt()
        {
            CollectionAssert.AreEqual(new[] { "Quest.cue:1 data.bin sound.wav" },
                Sets(["Quest.cue", "data.bin", "sound.wav", "Quest.bin"], ("Quest.cue", "FILE data.bin BINARY\nFILE \"sound.wav\" WAVE\n")));
            CollectionAssert.AreEqual(new[] { "disc.gdi:1 track01.bin track02.raw" },
                Sets(["disc.gdi", "track01.bin", "track02.raw"], ("disc.gdi", "2\n1 0 4 2352 track01.bin 0\n2 450 0 2352 \"track02.raw\" 0\n")));

            // Two games in one folder keep their own tracks; a longer name is not the shorter one's.
            CollectionAssert.AreEqual(new[] { "Quest 2.cue:1 Quest 2.bin", "Quest.cue:1 Quest (Track 1).bin Quest (Track 2).bin" },
                Sets(["Quest.cue", "Quest (Track 1).bin", "Quest (Track 2).bin", "Quest 2.cue", "Quest 2.bin", "Questions.bin"]));
        }

        [TestMethod]
        public void FileSet_DiscsWithoutAPlaylistFormASetByTheirDiscMark()
        {
            CollectionAssert.AreEqual(new[] { "Quest (Disc 1).chd:1 Quest (Disc 2).chd:2" }, Sets(["Quest (Disc 2).chd", "Quest (Disc 1).chd"]));
            CollectionAssert.AreEqual(new[] { "Quest (Disk 1).iso:1 Quest (Disk 2).iso:2" }, Sets(["Quest (Disk 1).iso", "Quest (Disk 2).iso"]));
            CollectionAssert.AreEqual(new[] { "Quest (CD 1).cue:1 Quest (CD 2).cue:2 Quest (CD 1).bin Quest (CD 2).bin" },
                Sets(["Quest (CD 1).cue", "Quest (CD 1).bin", "Quest (CD 2).cue", "Quest (CD 2).bin"]));
            CollectionAssert.AreEqual(new[] { "Quest Disc 1 of 2.iso:1 Quest Disc 2 of 2.iso:2" }, Sets(["Quest Disc 1 of 2.iso", "Quest Disc 2 of 2.iso"]));
            CollectionAssert.AreEqual(new[] { "Quest (Disc A).iso:1 Quest (Disc B).iso:2" }, Sets(["Quest (Disc A).iso", "Quest (Disc B).iso"]));
        }

        [TestMethod]
        public void FileSet_WhatIsUnclearIsNoSet()
        {
            Assert.AreEqual(0, Sets(["Quest (Disc 1).iso", "Other (Disc 2).iso"]).Length);
            Assert.AreEqual(0, Sets(["Quest (Disc 1).iso", "Quest (Disc 2).chd"]).Length);
            Assert.AreEqual(0, Sets(["a/Quest (Disc 1).iso", "b/Quest (Disc 2).iso"]).Length);
            Assert.AreEqual(0, Sets(["Quest (Disc 1).iso", "Quest (Disk 1).iso", "Quest (Disc 2).iso"]).Length);
            // Cartridge files never form a set by name, whatever numbers they carry.
            Assert.AreEqual(0, Sets(["Quest (Disc 1).sfc", "Quest (Disc 2).sfc", "Quest 1.nes", "Quest 2.nes"]).Length);
            // A PC installer's data is no disc track.
            Assert.AreEqual(0, Sets(["setup.exe", "setup.bin", "setup-1.bin"]).Length);
            // Two sheets that name one file leave each other unclear.
            Assert.AreEqual(0, Sets(["a.cue", "b.cue", "data.bin"], ("a.cue", Cue("data.bin")), ("b.cue", Cue("data.bin"))).Length);
            // Only files of the sheet's folder and below count.
            Assert.AreEqual(0, Sets(["q/quest.cue", "x.bin", "q/x.bin"], ("q/quest.cue", Cue("../x.bin", "/x.bin", "C:\\x.bin"))).Length);
            CollectionAssert.AreEqual(new[] { "q/quest.cue:1 q/tracks/x.bin" }, Sets(["q/quest.cue", "q/tracks/x.bin"], ("q/quest.cue", Cue("tracks\\x.bin"))));
        }

        // A sheet comes from a download: blank lines or spaces up to the largest text read must not keep the import busy.
        [TestMethod]
        [Timeout(5000, CooperativeCancellation = false)]
        public void FileSet_BrokenSheet_IsReadQuickly()
        {
            foreach (var text in new[] { new string('\n', GameFileSet.MaximumTextBytes), "FILE a" + new string(' ', GameFileSet.MaximumTextBytes) + "!" })
            {
                Assert.AreEqual(0, Sets(["quest.cue", "quest.gdi", "data.bin"], ("quest.cue", text), ("quest.gdi", text)).Length);
            }
        }
    }
}
