using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Integrations.Logic.Common;
using Jularr.Integrations.Logic.Usenet;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    // Archives of strangers: nothing is unpacked before Jularr has looked at what is in it.
    [TestClass]
    public sealed class ArchiveToolsTests
    {
        [TestMethod]
        [DataRow("Path = ../keys/key.xml", true)]
        [DataRow("Path = pages/../../key.xml", true)]
        [DataRow(@"Path = pages\..\..\key.xml", true)]
        [DataRow("Path = /data/keys/key.xml", true)]
        [DataRow(@"Path = C:\data\key.xml", true)]
        [DataRow("Symbolic Link = /data", true)]
        [DataRow("Hard Link = film.mkv", true)]
        [DataRow("Attributes = A lrwxrwxrwx", true)]
        [DataRow("Attributes = AL", true)]
        [DataRow("Mode = lrwxrwxrwx", true)]
        [DataRow("Symbolic Link = ", false)]
        [DataRow("Hard Link = ", false)]
        [DataRow("Attributes = A -rw-r--r--", false)]
        [DataRow("Attributes = D drwxr-xr-x", false)]
        [DataRow("Path = Film... (2020)/film..mkv", false)]
        [DataRow("Comment = /data/../keys", false)]
        public void LeadsOut_LinksAndNamesOutsideTheFolder(string line, bool leadsOut) => Assert.AreEqual(leadsOut, ArchiveTools.LeadsOut(line));

        // The real program: a link out of the folder, then a file through it.
        [TestMethod]
        public async Task Extract_ALinkOutOfTheFolder_UnpacksNothing()
        {
            if (OperatingSystem.IsWindows() || Executables.Resolve(null, "7zz", "7z") is not { } sevenZip)
            {
                Assert.Inconclusive("7-Zip is not installed.");
                return;
            }

            using var folder = new TemporaryDirectory();
            var tools = new ArchiveTools { SevenZipPath = sevenZip };
            var outside = Directory.CreateDirectory(Path.Combine(folder.Path, "outside")).FullName;
            var bad = Path.Combine(folder.Path, "bad.zip");
            using (var archive = ZipFile.Open(bad, ZipArchiveMode.Create))
            {
                await AddAsync(archive, "good.txt", "good", 0x81A4);
                await AddAsync(archive, "way", outside, 0xA1FF);
                await AddAsync(archive, "way/written.txt", "bad", 0x81A4);
            }

            var target = Directory.CreateDirectory(Path.Combine(folder.Path, "target")).FullName;
            Assert.IsFalse((await tools.ListAsync(bad, null, CancellationToken.None))!.IsSafe);
            Assert.IsNull(await tools.ReadExtractionSizeAsync(bad, null, CancellationToken.None));
            Assert.IsFalse(await tools.ExtractAsync(bad, target, null, CancellationToken.None));
            Assert.IsEmpty(Directory.GetFileSystemEntries(target));
            Assert.IsEmpty(Directory.GetFileSystemEntries(outside));

            var good = Path.Combine(folder.Path, "good.zip");
            using (var archive = ZipFile.Open(good, ZipArchiveMode.Create))
            {
                await AddAsync(archive, "pages/1.txt", "one", 0x81A4);
                await AddAsync(archive, "pages/2.txt", "two!", 0x81A4);
            }

            Assert.AreEqual(new ArchiveListing(7, 2, true), await tools.ListAsync(good, null, CancellationToken.None));
            Assert.IsTrue(await tools.ExtractAsync(good, target, null, CancellationToken.None));
            Assert.AreEqual("two!", await File.ReadAllTextAsync(Path.Combine(target, "pages", "2.txt")));
        }

        // A comic that says it is far larger than any comic, or that holds a link, is refused before anything of it is on the disk.
        [TestMethod]
        [DataRow("Path = 1.png\\nSize = 9000000000\\n")]
        [DataRow("Path = 1.png\\nSize = 10\\nAttributes = A lrwxrwxrwx\\n")]
        public async Task Comic_TooLargeOrWithALink_IsNotUnpacked(string listing)
        {
            if (OperatingSystem.IsWindows()) Assert.Inconclusive("The stand-in 7-Zip is a shell script.");
            using var storage = new TemporaryDirectory();
            using var tools = new TemporaryDirectory();
            var unpacked = Path.Combine(tools.Path, "unpacked");
            var sevenZip = Path.Combine(tools.Path, "7z");
            await File.WriteAllTextAsync(sevenZip, "#!/bin/sh\ncase \"$1\" in\n  l) printf '" + listing + "' ;;\n  *) touch '" + unpacked + "' ;;\nesac\n");
            File.SetUnixFileMode(sevenZip, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, settings: new Dictionary<string, string> { ["Usenet:SevenZipPath"] = sevenZip });
            var mountId = await LibraryTests.CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(CultureInfo.InvariantCulture), "Manga", "Example Manga");
            Directory.CreateDirectory(folder);
            await File.WriteAllBytesAsync(Path.Combine(folder, "Example Manga v01.cbr"), [.. "Rar!"u8, 0x1A, 0x07, 0x01, 0x00, 0, 0, 0, 0]);
            var rootId = await LibraryTests.CreateRootAsync(host, mountId, "Manga", MediaType.Book, MediaSubtype.Manga);
            await LibraryTests.ScanAsync(host, rootId);
            var fileId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%.cbr'"))!;
            using var assigned = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + fileId + "/assignment", new AssignLibraryFileDataV1(null, "Example Manga", null, null, null));
            Assert.AreEqual(HttpStatusCode.OK, assigned.StatusCode, await assigned.Content.ReadAsStringAsync());
            var asset = (long)(await host.ScalarAsync("SELECT \"MediaAssetId\" FROM \"StoredFiles\" WHERE \"Id\" = " + fileId))!;

            using var opened = await host.SendAsync(HttpMethod.Post, "/api/v1/reading/assets/" + asset + "/open");
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, opened.StatusCode, await opened.Content.ReadAsStringAsync());
            StringAssert.Contains(await opened.Content.ReadAsStringAsync(), "reading_invalid_file");
            Assert.IsFalse(File.Exists(unpacked));
        }

        // The Unix type and rights stand in the upper half of the entry's attributes; a link's content is where it leads.
        private static async Task AddAsync(ZipArchive archive, string name, string content, int mode)
        {
            var entry = archive.CreateEntry(name);
            entry.ExternalAttributes = mode << 16;
            await using var stream = entry.Open();
            await stream.WriteAsync(Encoding.UTF8.GetBytes(content));
        }
    }
}
