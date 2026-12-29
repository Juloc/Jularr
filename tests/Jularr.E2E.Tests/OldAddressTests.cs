using Microsoft.Playwright;

namespace Jularr.E2E.Tests
{
    // The old addresses of the user pages in a real browser: they lead to the new pages, the title leads to its film series, and the invite of a TV's QR code
    // still arrives at the remote; the old player of a song starts it in the big player.
    [TestClass]
    public sealed class OldAddressTests
    {
        private const string Seed = """
            UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'Franchises', 'Playback', 'Music');
            INSERT INTO "Franchises" ("Id", "Name") VALUES (9001, 'A Made-Up Film Series With A Rather Long Name That Has To Wrap On A Phone');
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "FranchiseId", "FranchisePosition") VALUES
                (9001, 1, 'Made-Up Part One', 9001, 1), (9002, 1, 'Made-Up Part Two', 9001, 2);
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (9100, 6, 'Made-Up Album');
            INSERT INTO "MusicAlbums" ("WorkId", "AlbumKindId") VALUES (9100, 1);
            INSERT INTO "WorkEditions" ("Id", "WorkId") OVERRIDING SYSTEM VALUE VALUES (9100, 9100);
            INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") OVERRIDING SYSTEM VALUE VALUES (9100, 9100, 9100);
            INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number", "Title") OVERRIDING SYSTEM VALUE VALUES (9101, 9100, 5, 1, 'Made-Up Song');
            INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") OVERRIDING SYSTEM VALUE VALUES (9101, 9100, 9100, 9101, 2);
            DO $$ DECLARE mount bigint; root bigint;
            BEGIN
                INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") VALUES ('Made-up files', 3, '/made-up', FALSE) RETURNING "Id" INTO mount;
                INSERT INTO "LibraryRoots" ("Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES ('Music', 6, mount, 'music') RETURNING "Id" INTO root;
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") VALUES (root, 'song.flac', 100, now(), now(), 9101);
            END $$;
            """;

        [TestMethod]
        [Timeout(300_000)]
        public async Task OldAddresses_LeadToTheNewPages_AndTheTitleLeadsToItsSeries()
        {
            await using var jularr = await JularrInstance.StartAsync();
            await using var session = await BrowserSession.StartAsync(jularr);
            var page = session.Page;
            await Owner.SetUpAndSignInAsync(page);
            await jularr.RunSqlAsync(Seed);
            await page.SetViewportSizeAsync(390, 844);

            await page.GotoAsync("/Library?type=movies");
            Assert.AreEqual("/library/filme", new Uri(page.Url).AbsolutePath);
            await page.GotoAsync("/Details/9001");
            Assert.AreEqual("/title/9001", new Uri(page.Url).AbsolutePath);

            await page.GetByRole(AriaRole.Link, new() { NameRegex = new("Made-Up Film Series") }).ClickAsync();
            await page.WaitForURLAsync("**/series/9001**");
            await Assertions.Expect(page.Locator("h1")).ToContainTextAsync("Made-Up Film Series");
            await Assertions.Expect(page.Locator(".media-card")).ToHaveCountAsync(2);
            await Assertions.Expect(page.Locator(".media-card").First).ToContainTextAsync("Made-Up Part One");
            Assert.AreEqual(0, await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth"), "the series page scrolls sideways");

            // the old player's address of a song: the big player asks for the album from that song on, with the token a write needs. The made-up song's file
            // is not on any disk, so only the question and the token are checked: a write without the token would be refused as a bad request.
            var queued = page.WaitForResponseAsync(response => response.Request.Method == "PUT" && response.Url.EndsWith("/api/v1/music/queue", StringComparison.Ordinal));
            await page.GotoAsync("/Player/9101");
            var answer = await queued;
            StringAssert.Contains(answer.Request.PostData, "\"albumWorkId\":9100");
            StringAssert.Contains(answer.Request.PostData, "\"startWorkUnitId\":9101");
            Assert.AreNotEqual(400, answer.Status);
            Assert.AreEqual("/listen", new Uri(page.Url).AbsolutePath);
            Assert.AreEqual("", new Uri(page.Url).Query);

            // what the public page behind a TV's QR code keeps for this tab goes into the form and is sent; a made-up invite is refused in words
            await page.EvaluateAsync("() => sessionStorage.setItem('jularr.companion.pendingInvite.v1', 'made-up-invite')");
            var sent = page.WaitForRequestAsync(request => request.Method == "POST" && request.Url.Contains("/settings/remote", StringComparison.Ordinal));
            await page.GotoAsync("/Companion");
            StringAssert.Contains((await sent).PostData, "made-up-invite");
            Assert.IsNull(await page.EvaluateAsync<string?>("() => sessionStorage.getItem('jularr.companion.pendingInvite.v1')"));
        }
    }
}
