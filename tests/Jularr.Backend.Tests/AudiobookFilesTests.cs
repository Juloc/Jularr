using System.Buffers.Binary;
using System.Text;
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

        private static void SetStandard(TagLib.Tag tag)
