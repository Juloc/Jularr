using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Service.System.Operation.V1;
using Jularr.Integrations.Data.Media;
using Jularr.Integrations.Logic.Media;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class MusicFileQualityTests
    {
        private const string Facts = """
            SELECT string_agg("RelativePath" || '=' || coalesce("AudioCodec", '-') || '/' || coalesce("AudioBitDepth"::text, '-') || '/' || coalesce("AudioSampleRate"::text, '-')
                || '/' || coalesce("QualityKey", '-'), ' ' ORDER BY "RelativePath") FROM "StoredFiles"
            """;

        [TestMethod]
        public void Reader_NamesCodecDepthRateAndBitrateOfTheStream()
        {
            using var folder = new TemporaryDirectory();
            var flac = Path.Combine(folder.Path, "a.flac");
            WriteFlac(flac, 24, 96000);
            var lossless = AudioTagReader.Read(flac)!;
            Assert.AreEqual(("flac", 24, 96000), (lossless.Codec, lossless.BitDepth, lossless.SampleRate));
            var mp3 = Path.Combine(folder.Path, "b.mp3");
            WriteMp3(mp3);
            var constant = AudioTagReader.Read(mp3)!;
            Assert.AreEqual(("mp3", 320, false, 44100), (constant.Codec, constant.BitRate, constant.IsVariableBitRate, constant.SampleRate));
        }

        [TestMethod]
        [DataRow("flac", 16, null, false, "FLAC-24", "FLAC")]
        [DataRow("flac", 24, null, false, "FLAC", "FLAC-24")]
        [DataRow("mp3", null, 320, false, "FLAC", "MP3-320")]
        [DataRow("mp3", null, 245, true, null, "MP3-V0")]
        [DataRow("mp3", null, 195, true, "MP3-V0", "MP3-V0")]
        [DataRow("mp3", null, 195, true, null, "MP3")]
        [DataRow("mp3", null, 256, false, "MP3-320", "MP3")]
        [DataRow("aac", null, 256, false, "FLAC", "AAC")]
        [DataRow("opus", null, 160, true, null, "OPUS")]
        [DataRow("alac", 24, null, false, null, "ALAC")]
        [DataRow(null, null, null, false, "MP3-320", "MP3-320")]
        public void Quality_ComesFromTheStream_AndTheNameOnlyWhereItSaysNothing(string? codec, int? depth, int? rate, bool variable, string? named, string expected) =>
            Assert.AreEqual(expected, MusicFileQuality.Of(new AudioTags(null, null, null, null) { Codec = codec, BitDepth = depth, BitRate = rate, IsVariableBitRate = variable }, named));

        [TestMethod]
        public async Task Scan_ReadsTheStream_KeepsIt_AndNeverReplacesWhatAPersonSet()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (rootId, folder) = await CreateRootAsync(host, storage.Path);
            WriteFlac(Path.Combine(folder, "01.flac"), 24, 96000);
            WriteFlac(Path.Combine(folder, "02 [MP3 320].flac"), 16, 44100);
            WriteMp3(Path.Combine(folder, "03.mp3"));

            await LibraryTests.ScanAsync(host, rootId);
            const string expected = "01.flac=flac/24/96000/FLAC-24 02 [MP3 320].flac=flac/16/44100/FLAC 03.mp3=mp3/-/44100/MP3-320";
            Assert.AreEqual(expected, await host.ScalarAsync(Facts));
            await LibraryTests.ScanAsync(host, rootId);
            Assert.AreEqual(expected, await host.ScalarAsync(Facts));

            // A person's quality stays, also over another reading of the stream.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (10, 6, 'Alpha');
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (10, 10);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (10, 10, 10);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (10, 10, 10, 2);
                UPDATE "StoredFiles" SET "MediaAssetId" = 10 WHERE "RelativePath" = '01.flac';
                """);
            var fileId = (long)(await host.ScalarAsync("""SELECT "Id" FROM "StoredFiles" WHERE "RelativePath" = '01.flac'"""))!;
            using var changed = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/facts", new UpdateLibraryFileFactsDataV1([fileId], "MP3"));
            Assert.AreEqual(HttpStatusCode.OK, changed.StatusCode, await changed.Content.ReadAsStringAsync());

            // One set by hand before that was recorded, on an imported file, is one neither the names nor the stream give.
            await host.Fixture.RunSqlAsync("""
                UPDATE "StoredFiles" SET "QualityKey" = 'ALAC', "ReleaseName" = 'Artist - Album' WHERE "RelativePath" = '03.mp3';
                UPDATE "StoredFiles" SET "AudioCheckedAt" = NULL;
                """);
            await LibraryTests.ScanAsync(host, rootId);
            await LibraryTests.ScanAsync(host, rootId);
            Assert.AreEqual("01.flac=MP3 03.mp3=ALAC", await host.ScalarAsync("""
                SELECT string_agg("RelativePath" || '=' || "QualityKey", ' ' ORDER BY "RelativePath") FROM "StoredFiles" WHERE "IsQualityChosen"
                """));
        }

        [TestMethod]
        public async Task Scan_ReadsABoundedNumberOfFilesAPass_AndComesToAnEnd()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (rootId, folder) = await CreateRootAsync(host, storage.Path);
            for (var index = 0; index <= MusicFileFacts.FilesPerScan; index++)
            {
                WriteFlac(Path.Combine(folder, index + ".flac"), 16, 44100);
            }

            const string Checked = """SELECT count(*) FROM "StoredFiles" WHERE "AudioCheckedAt" IS NOT NULL""";
            await LibraryTests.ScanAsync(host, rootId);
            Assert.AreEqual((long)MusicFileFacts.FilesPerScan, await host.ScalarAsync(Checked));
            await LibraryTests.ScanAsync(host, rootId);
            Assert.AreEqual((long)MusicFileFacts.FilesPerScan + 1, await host.ScalarAsync(Checked));
            var last = await host.ScalarAsync("""SELECT max("AudioCheckedAt")::text FROM "StoredFiles" """);
            await LibraryTests.ScanAsync(host, rootId);
            Assert.AreEqual(last, await host.ScalarAsync("""SELECT max("AudioCheckedAt")::text FROM "StoredFiles" """));
            // No scan queued itself again (operation type 1, queued).
            Assert.AreEqual(0L, await host.ScalarAsync("""SELECT count(*) FROM "Operations" WHERE "OperationTypeId" = 1 AND "OperationStatusTypeId" = 1"""));
        }

        [TestMethod]
        public async Task MusicProfiles_NameOpus()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            Assert.AreEqual("""["FLAC-24", "FLAC", "ALAC", "MP3-320", "MP3-V0", "MP3", "OPUS", "AAC", "AUDIO"]|true""", await host.ScalarAsync("""
                SELECT ("Definition" -> 'QualityOrder')::text || '|' || (("Definition" -> 'AllowedQualities') = ("Definition" -> 'QualityOrder'))::text
                FROM "AcquisitionProfiles" WHERE "Name" = 'Music'
                """));
        }

        private static async Task<(long RootId, string Folder)> CreateRootAsync(Host host, string storage)
        {
            var mount = await LibraryTests.CreateMountAsync(host);
            var folder = Directory.CreateDirectory(Path.Combine(storage, mount.ToString(System.Globalization.CultureInfo.InvariantCulture), "Music")).FullName;
            return (await LibraryTests.CreateRootAsync(host, mount, "Music", MediaType.Music), folder);
        }

        // A FLAC stream header without audio, in stereo.
        internal static void WriteFlac(string path, int depth, int sampleRate)
        {
            var info = new byte[34];
            info[0] = 0x10;
            info[2] = 0x10;
            BinaryPrimitives.WriteUInt64BigEndian(info.AsSpan(10), ((ulong)sampleRate << 44) | (1UL << 41) | ((ulong)(depth - 1) << 36));
            File.WriteAllBytes(path, [.. "fLaC"u8, 0x80, 0, 0, 34, .. info, .. new byte[64]]);
        }

        // Twenty silent MPEG-1 Layer III frames of 320 kbit/s at 44.1 kHz.
        private static void WriteMp3(string path)
        {
            var frame = new byte[1044];
            frame[0] = 0xFF;
            frame[1] = 0xFB;
            frame[2] = 0xE0;
            frame[3] = 0x44;
            File.WriteAllBytes(path, [.. Enumerable.Range(0, 20).SelectMany(_ => frame)]);
        }
    }
}
