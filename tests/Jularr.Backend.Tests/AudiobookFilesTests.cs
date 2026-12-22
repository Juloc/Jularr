using System.Buffers.Binary;
using System.Text;
using Jularr.Backend.Logic.Library;
using Jularr.Integrations.Data.Media;
using Jularr.Integrations.Logic.Media;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class AudiobookFilesTests
    {
        [TestMethod]
        public void AudioTagReader_ReadsAnAudiobook_FromMp4Atoms()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var path = Path.Combine(folder.Path, "a.m4b");
            File.WriteAllBytes(path, [.. Box("ftyp", Encoding.ASCII.GetBytes("M4B \0\0\0\0M4B isom")), .. Box("moov", Box("mvhd", new byte[100])), .. Box("mdat", new byte[64])]);
            using (var file = TagLib.File.Create(path, TagLib.ReadStyle.None))
            {
                var apple = (TagLib.Mpeg4.AppleTag)file.GetTag(TagLib.TagTypes.Apple, true);
                SetStandard(apple);
                apple.SetText("nrt", "Anna (Erzählerin); Ben (Kai); anna");
                foreach (var (field, value) in new[] { ("Language", "deu"), ("PUBLISHER", "Lichtspiel"), ("SERIES-PART", "3"), ("isbn", "978-3-16-148410-0"), ("ANILIST_ID", "42") })
                {
                    apple.SetDashBox("com.apple.iTunes", field, value);
                }

                file.Save();
            }

            AssertTags(path);
        }

        [TestMethod]
        public void AudioTagReader_ReadsAnAudiobook_FromId3Frames_AndNothingFromABrokenFile()
        {
            using var folder = new LibraryTests.TemporaryDirectory();
            var path = Path.Combine(folder.Path, "a.mp3");
            File.WriteAllBytes(path, new byte[2048]);
            using (var file = TagLib.File.Create(path, TagLib.ReadStyle.None))
            {
                var id3 = (TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2, true);
                SetStandard(id3);
                id3.SetTextFrame("TLAN", "deu");
                id3.SetTextFrame("TPUB", "Lichtspiel");
                foreach (var (field, value) in new[] { ("narrator", "Anna (Erzählerin); Ben (Kai); anna"), ("VOLUME", "3"), ("ISBN", "9783161484100"), ("AniList_Id", "42") })
                {
                    TagLib.Id3v2.UserTextInformationFrame.Get(id3, field, true).Text = [value];
                }

                file.Save();
            }

            AssertTags(path);
            using var broken = new MemoryStream("not an mp4 file at all"u8.ToArray());
            Assert.IsNull(AudioTagReader.ReadAudiobook("broken.m4b", broken));
        }

        [TestMethod]
        public void Group_ASingleFile_IsAnAudiobookWithOnePart()
        {
            var book = AudiobookFiles.Group([new(1, "Night Train/Night Train.m4b", Tags("Night Train", narrators: ["Anna"], language: "eng", isbn: "316148410X"), "ger", 7)]).Single();
            Assert.AreEqual(("Night Train", "Night Train", "de", "9783161484100"), (book.SearchTitle, book.Folder, book.LanguageCode, book.Isbn));
            Assert.AreEqual(7L, book.WorkIds.Single());
            Assert.AreEqual("Anna", book.FirstPartNarrators.Single().Name);
            Assert.AreEqual(new AudiobookPart(1, 1, "Night Train"), book.Parts.Single());
        }

        [TestMethod]
        public void Group_Chapters_FollowTheirTracks_AndAllNarratorsCount()
        {
            var book = AudiobookFiles.Group([
                Source(1, "Book/a end.mp3", Tags("Book", title: "End", track: 2, narrators: ["Ben", "Anna"])),
                Source(2, "Book/z start.mp3", Tags("book ", title: "Start", track: 1, narrators: ["Anna"])),
                Source(3, "Book/cover notes.mp3", Tags(track: 3))]).Single();
            CollectionAssert.AreEqual(new long[] { 2, 1, 3 }, Ids(book));
            CollectionAssert.AreEqual(new[] { "Anna", "Ben" }, book.Narrators.Select(narrator => narrator.Name).ToArray());
            Assert.AreEqual("Anna", book.FirstPartNarrators.Single().Name);
        }

        [TestMethod]
        public void Group_DiscFolders_AreOneAudiobook_AndRepeatedTracksFallBackToThePath()
        {
            var tagged = AudiobookFiles.Group([
                Source(1, "Book/CD 2/x.mp3", Tags("Book", track: 1, disc: 2)),
                Source(2, "Book/CD1/y.mp3", Tags("Book", track: 1, disc: 1))]).Single();
            CollectionAssert.AreEqual(new long[] { 2, 1 }, Ids(tagged));

            var doubled = AudiobookFiles.Group([
                Source(1, "Book/Teil 10/01.mp3", Tags("Book", track: 1)),
                Source(2, "Book/Teil 2/02.mp3", Tags("Book", track: 2)),
                Source(3, "Book/Teil 2/01.mp3", Tags("Book", track: 1))]).Single();
            CollectionAssert.AreEqual(new long[] { 3, 2, 1 }, Ids(doubled));
            Assert.AreEqual("Book", doubled.Folder);
        }

        [TestMethod]
        public void Group_WithoutTags_UsesTheNaturalOrder_AndNoChapterAsVolume()
        {
            var book = AudiobookFiles.Group([Source(10, "Book/Chapter 10.mp3"), Source(2, "Book/Chapter 2.mp3"), Source(3, "Book/03 - The Sea.mp3")]).Single();
            CollectionAssert.AreEqual(new long[] { 3, 2, 10 }, Ids(book));
            Assert.IsNull(book.VolumeNumber);
            CollectionAssert.AreEqual(new[] { "The Sea", "Chapter 2", "Chapter 10" }, book.Parts.Select(part => part.PartTitle).ToArray());
        }

        [TestMethod]
        public void Group_SeparatesAlbumsAndVolumes_AndKeepsRootFilesAlone()
        {
            var books = AudiobookFiles.Group([
                Source(1, "Saga/one.m4b", Tags("Saga, Band 1")),
                Source(2, "Saga/two.m4b", Tags("Saga Vol. 2")),
                Source(3, "Tale/Band 4/01.mp3"),
                Source(4, "Tale/Volume 5/01.mp3"),
                Source(5, "First.mp3", Tags("Same")),
                Source(6, "Second.mp3", Tags("Same"))]);
            CollectionAssert.AreEquivalent(new[] { "Saga:1", "Saga:2", "Tale:4", "Tale:5", "Same:", "Same:" }, books.Select(book => $"{book.SearchTitle}:{book.VolumeNumber}").ToArray());
        }

        private static long[] Ids(Audiobook book) => [.. book.Parts.Select(part => part.StoredFileId)];

        private static AudiobookSourceFile Source(long id, string path, AudiobookTags? tags = null) => new(id, path, tags, null, null);

        private static AudiobookTags Tags(string? album = null, string? title = null, int? track = null, int? disc = null, string[]? narrators = null, string? language = null,
            string? isbn = null) => new(album, null, title, track, disc, false, [.. (narrators ?? []).Select(name => new AudiobookNarrator(name, null))], language, null, null, null, isbn, null);

        private static void SetStandard(TagLib.Tag tag)
        {
            tag.Album = " Night Train, Band 3 ";
            tag.AlbumArtists = ["Example Author"];
            tag.Title = "Departure";
            tag.Track = 4;
            tag.Disc = 2;
            tag.Year = 2020;
            tag.Genres = ["Fantasy", "hörspiel"];
        }

        private static void AssertTags(string path)
        {
            using var stream = File.OpenRead(path);
            var tags = AudioTagReader.ReadAudiobook(Path.GetFileName(path), stream)!;
            Assert.AreEqual(("Night Train, Band 3", "Example Author", "Departure", 4, 2), (tags.Album, tags.Authors, tags.Title, tags.Track, tags.Disc));
            Assert.IsTrue(tags.IsAudioPlay);
            CollectionAssert.AreEqual(new[] { new AudiobookNarrator("Anna", "Erzählerin"), new AudiobookNarrator("Ben", "Kai") }, tags.Narrators.ToArray());
            Assert.AreEqual(("deu", "Lichtspiel", 2020, 3m, "9783161484100", 42), (tags.Language, tags.Publisher, tags.Year, tags.Volume, tags.Isbn, tags.AniListId));
        }

        private static byte[] Box(string type, params byte[][] content)
        {
            var body = content.SelectMany(part => part).ToArray();
            var size = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(size, body.Length + 8);
            return [.. size, .. Encoding.ASCII.GetBytes(type), .. body];
        }
    }
}
