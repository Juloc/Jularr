using System.IO.Compression;
using System.Net;
using Jularr.Web.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

public sealed class ReaderPageTests
{
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'Reading');
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (603, 3, 'A Made-Up Book');
        INSERT INTO "WorkEditions" ("Id", "WorkId", "LanguageCode") VALUES (13, 603, 'en');
        INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (13, 603, 13);
        INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (84, 603, 13, 3);
        """;

    [Fact]
    public async Task ABookOpensAsItsTextAndOnlyForThoseWhoMaySeeIt()
    {
        var folder = Directory.CreateTempSubdirectory("jularr-reader-");
        try
        {
            var file = new FileInfo(Path.Combine(Directory.CreateDirectory(Path.Combine(folder.FullName, "Books")).FullName, "book.epub"));
            Epub(file.FullName);
            file.LastWriteTimeUtc = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);      // whole seconds: the file has to be the one the library knows
            file.Refresh();
            await using var db = await TestDatabase.CreateAsync();
            await JularrSchema.InstallAsync(db);
            await db.ExecAsync(Seed + $"""
                INSERT INTO "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") OVERRIDING SYSTEM VALUE VALUES (1, 'media', 3, '{folder.FullName}', FALSE);
                INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES (1, 'Books', 3, 1, 'Books');
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt") VALUES (1, 'book.epub', {file.Length}, '{file.LastWriteTimeUtc:O}', 84, now());
                """);
            await using var app = await DownloadsPageTests.StartAsync(db, b => b.Services.AddSingleton<IClientFiles, MadeUpFiles>());
            var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
            await JularrSchema.ProfilesAsync(db);

            var (status, page) = await DownloadsPageTests.GetAsync(app, ReaderPage.AddressOf(84), member);
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Contains("It was a <em>quiet</em> morning.", page);
            Assert.Contains("The lamp &amp; the door", page);                  // the contents name both chapters
            Assert.DoesNotContain("alert(", page);                             // nothing of a file runs or styles the page
            Assert.DoesNotContain("onclick", page);

            var (_, second) = await DownloadsPageTests.GetAsync(app, ReaderPage.AddressOf(84, 1), member);
            Assert.Contains("Nobody had lit it.", second);
            Assert.DoesNotContain("<em>quiet</em>", second);      // the word alone is also a class of the kit

            // what was looked for stands in the list of places, a heading and its text apart
            var (_, found) = await DownloadsPageTests.GetAsync(app, ReaderPage.AddressOf(84, 1) + "&q=nobody", member);
            Assert.Contains("the door <b>Nobody</b> had lit it.", found);

            Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, ReaderPage.AddressOf(999), member)).Status);
            await db.ExecAsync("""
                INSERT INTO "ProfileMediaRules" ("ProfileId", "MediaTypeId", "IsBlocked")
                SELECT profile."ProfileId", 3, TRUE FROM "AccountProfiles" AS profile JOIN "Accounts" AS account ON account."Id" = profile."AccountId" WHERE account."Username" = 'ulrich'
                """);
            var (hidden, refused) = await DownloadsPageTests.GetAsync(app, ReaderPage.AddressOf(84), member);
            Assert.Equal(HttpStatusCode.NotFound, hidden);
            Assert.DoesNotContain("<em>quiet</em>", refused);
            Assert.DoesNotContain("A Made-Up Book", refused);
            await app.StopAsync();
        }
        finally { folder.Delete(recursive: true); }
    }

    private sealed class MadeUpFiles : IClientFiles
    {
        public string Url(string entry) => "/dist/" + Path.GetFileNameWithoutExtension(entry) + ".js";
        public IReadOnlyList<string> Styles(string entry) => [];
    }

    private static void Epub(string path)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        Write("mimetype", "application/epub+zip");
        Write("META-INF/container.xml", """<?xml version="1.0"?><container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container"><rootfiles><rootfile full-path="content.opf" media-type="application/oebps-package+xml"/></rootfiles></container>""");
        Write("content.opf", """
            <?xml version="1.0"?>
            <package xmlns="http://www.idpf.org/2007/opf" version="3.0">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:title>A Made-Up Book</dc:title><dc:language>en</dc:language></metadata>
              <manifest><item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/><item id="c1" href="c1.xhtml" media-type="application/xhtml+xml"/><item id="c2" href="c2.xhtml" media-type="application/xhtml+xml"/></manifest>
              <spine><itemref idref="c1"/><itemref idref="c2"/></spine>
            </package>
            """);
        Write("nav.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops"><body><nav epub:type="toc"><ol><li><a href="c1.xhtml">The morning</a></li><li><a href="c2.xhtml">The lamp &amp; the door</a></li></ol></nav></body></html>""");
        Write("c1.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><head><title>One</title></head><body><h1 style="color:red" onclick="alert(1)">The morning</h1><script>alert('x')</script><p>It was a <em>quiet</em> morning.</p></body></html>""");
        Write("c2.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><head><title>Two</title></head><body><h1>The lamp &amp; the door</h1><p>Nobody had lit it.</p></body></html>""");

        void Write(string name, string text)
        {
            using var writer = new StreamWriter(archive.CreateEntry(name).Open());
            writer.Write(text);
        }
    }
}
