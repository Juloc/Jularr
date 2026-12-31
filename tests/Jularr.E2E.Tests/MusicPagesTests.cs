using Microsoft.Playwright;

namespace Jularr.E2E.Tests
{
    // What one presses on the music pages: the playlist card starts its playlist; the big player's panel of what comes next opens, closes and is remembered; its playlist key opens the window;
    // on an artist's page the picture of a record that is not here and the name of a most played song lead where they say.
    [TestClass]
    public sealed class MusicPagesTests
    {
        private const string Release = "00000000-0000-4000-8000-000000000001";

        private const string Seed = """
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear") VALUES (9201, 6, 'Example Album', 2019);
            INSERT INTO "MusicAlbums" ("WorkId", "AlbumKindId") VALUES (9201, 1);
            INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number", "Title") OVERRIDING SYSTEM VALUE SELECT 92010 + number, 9201, 5, number, 'Song ' || number FROM generate_series(1, 4) AS number;
            INSERT INTO "WorkEditions" ("WorkId") VALUES (9201);
            INSERT INTO "WorkVersions" ("WorkId", "WorkEditionId") SELECT "WorkId", "Id" FROM "WorkEditions";
            INSERT INTO "MediaAssets" ("WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId")
                SELECT unit."WorkId", version."Id", unit."Id", 2 FROM "WorkUnits" AS unit JOIN "WorkVersions" AS version ON version."WorkId" = unit."WorkId";
            INSERT INTO "People" ("Id", "Name") OVERRIDING SYSTEM VALUE VALUES (9001, 'The Example Band');
            INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") VALUES (9201, 9001, 9, 1);
            INSERT INTO "MusicArtists" ("PersonId", "ArtistKindId") VALUES (9001, 2);
            INSERT INTO "MusicArtistReleases" ("PersonId", "ReleaseGroupId", "Title", "AlbumKindId", "FirstReleaseDate") VALUES (9001, '00000000-0000-4000-8000-000000000001', 'Example Storm', 1, '2022-03-01');
            INSERT INTO "MusicPlays" ("ProfileId", "WorkId", "WorkUnitId", "SourceId") SELECT "ProfileId", 9201, 92012, 1 FROM "AccountProfiles";
            INSERT INTO "MusicPlaylists" ("Id", "ProfileId", "Name") OVERRIDING SYSTEM VALUE SELECT 70, "ProfileId", 'Example Mix' FROM "AccountProfiles" LIMIT 1;
            INSERT INTO "MusicPlaylistSongs" ("PlaylistId", "WorkId", "WorkUnitId", "SortOrder") SELECT 70, 9201, "Id", "Number" FROM "WorkUnits";
            DO $$ DECLARE mount bigint;
            BEGIN
                INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") VALUES ('Page fixtures', 3, '/page-test-library', FALSE) RETURNING "Id" INTO mount;
                INSERT INTO "LibraryRoots" ("Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES ('Music', 6, mount, 'music');
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId")
                    SELECT (SELECT "Id" FROM "LibraryRoots" LIMIT 1), asset."Id" || '.flac', 100, now(), now(), asset."Id" FROM "MediaAssets" AS asset;
            END $$;
            """;

        [TestMethod]
        [Timeout(600_000)]
        public async Task Cards_BigPlayer_AndTheArtistPage_DoWhatTheirKeysSay()
        {
            var settings = new Dictionary<string, string> { ["Providers:AniList"] = "http://127.0.0.1:9/", ["Providers:OpenLibrary"] = "http://127.0.0.1:9/", ["Providers:MusicBrainz"] = "http://127.0.0.1:9/" };
            using var folders = new Folders("Music");
            // the new pages take a backup before they make their tables
            var dump = Path.Combine(folders.Fixtures, "pg-dump.sh");
            await File.WriteAllTextAsync(dump, "#!/bin/sh\nfor a in \"$@\"; do case \"$a\" in --file=*) printf 'PGDMP' > \"${a#--file=}\";; esac; done\n");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(dump, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            settings["Backup:PgDumpPath"] = dump;
            await using var jularr = await JularrInstance.StartAsync(settings);
            await using var session = await BrowserSession.StartAsync(jularr);
            var page = session.Page;
            await Owner.SetUpAndSignInAsync(page);
            await jularr.RunSqlAsync(Seed);
            // set up with the pages that have that form, then started again with the new ones, as an installation switches them on
            settings["JULARR_NEW_PAGES"] = "all";
            await jularr.RestartAsync();
            await session.Context.ClearCookiesAsync();
            await page.GotoAsync("/sign-in");
            await page.FillAsync("[name=user]", Owner.Username);
            await page.FillAsync("[name=password]", Owner.Password);
            await page.Locator("form button[type=submit]").First.ClickAsync();
            await page.WaitForURLAsync(url => !url.Contains("/sign-in", StringComparison.Ordinal));
            // no sound is needed: the player only has to take the queue over
            await page.RouteAsync("**/api/v1/playback/**", route => route.FulfillAsync(new() { ContentType = "application/json", Body = "{}" }));

            try
            {
                await page.SetViewportSizeAsync(1440, 900);
                await page.GotoAsync("/library/musik");
                var card = page.Locator(".media-card", new() { HasText = "Example Mix" });
                await card.HoverAsync();
                await card.Locator(".media-cover button").ClickAsync();
                await Assertions.Expect(page.Locator(".listen-bar [data-f=chapter]")).ToHaveTextAsync("Song 1");

                await page.GotoAsync("/listen");
                var next = page.Locator(".listen-dock [data-act=queue]");
                var panel = page.Locator(".listen-side .over-panel").Last;
                await Assertions.Expect(panel).ToBeHiddenAsync();
                await next.ClickAsync();
                await Assertions.Expect(panel).ToBeVisibleAsync();
                await page.ReloadAsync();
                await Assertions.Expect(panel).ToBeVisibleAsync();
                await panel.Locator(".over-head button").ClickAsync();
                await Assertions.Expect(panel).ToBeHiddenAsync();
                await page.Locator(".listen-dock [data-act=add]").ClickAsync();
                await Assertions.Expect(page.Locator("dialog[open]")).ToContainTextAsync("Example Mix");
                await page.Keyboard.PressAsync("Escape");
                await Assertions.Expect(page.Locator("dialog[open]")).ToHaveCountAsync(0);
                // the window is closed before the history is back at the page: it took steps of its own, without changing the address, and a next page asked for
                // while they are still walked back is given up (ERR_ABORTED)
                await page.WaitForFunctionAsync("() => !history.state?.baseStep && !history.state?.baseStill");

                // A cover lies over the sign that stands there without one.
                Assert.AreEqual("IMG", await page.EvaluateAsync<string>("""
                    () => { const box = document.querySelector('.listen-picture'), picture = box.querySelector('img'), at = box.getBoundingClientRect();
                        picture.src = 'data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw=='; picture.hidden = false;
                        return document.elementFromPoint(at.x + at.width / 2, at.y + at.height / 2).tagName; }
                    """));

                // the heart in the bar and the heart in the album's row are one: a tap on either shows on both
                await page.GotoAsync("/title/9201");
                var barHeart = page.Locator(".listen-bar [data-act=like]").First;
                // which song the bar holds depends on what the made-up server let play; its row is the one asked
                var title = page.Locator(".listen-bar [data-f=chapter]");
                await Assertions.Expect(title).ToHaveTextAsync(new System.Text.RegularExpressions.Regex("^Song [1-4]$"));
                var unit = 92010 + int.Parse((await title.InnerTextAsync())["Song ".Length..], System.Globalization.CultureInfo.InvariantCulture);
                var rowHeart = page.Locator($"#u{unit} .media-heart button");
                await Assertions.Expect(rowHeart).ToHaveAttributeAsync("aria-pressed", "false");
                // the server takes the tap before the row is pressed
                var liked = await page.RunAndWaitForResponseAsync(() => barHeart.ClickAsync(), r => r.Url.EndsWith($"/api/v1/music/songs/{unit}/like", StringComparison.Ordinal));
                Assert.IsTrue(liked.Ok, "the bar's like was refused: " + liked.Status);
                await Assertions.Expect(rowHeart).ToHaveAttributeAsync("aria-pressed", "true");
                await rowHeart.ScrollIntoViewIfNeededAsync();
                await page.Locator($"#u{unit}").HoverAsync();
                await page.RunAndWaitForRequestAsync(() => rowHeart.ClickAsync(), r => r.Url.Contains($"/song-heart/{unit}", StringComparison.Ordinal));
                await Assertions.Expect(barHeart).ToHaveAttributeAsync("aria-pressed", "false");
                await Assertions.Expect(rowHeart).ToHaveAttributeAsync("aria-pressed", "false");
                // one medium at a time: the bar's sound takes the focus from a video, and a video takes it back
                await page.EvaluateAsync("() => { window.stopped = []; globalThis.__jularrFocus.claim('player', () => window.stopped.push('video')); document.querySelector('[data-listen-root] audio').dispatchEvent(new Event('play')); }");
                Assert.AreEqual("video listen", await page.EvaluateAsync<string>("() => window.stopped.join() + ' ' + globalThis.__jularrFocus.owner()"));
                await page.EvaluateAsync("() => globalThis.__jularrFocus.claim('player', () => {})");
                Assert.AreEqual("player", await page.EvaluateAsync<string>("() => globalThis.__jularrFocus.owner()"));
                await page.GotoAsync("/listen");

                await page.SetViewportSizeAsync(390, 844);
                await Assertions.Expect(page.Locator(".listen-dock [data-act=add]")).ToBeVisibleAsync();
                await next.ClickAsync();
                await Assertions.Expect(page.Locator("#listen-queue")).ToBeVisibleAsync();

                await page.SetViewportSizeAsync(1440, 900);
                await page.GotoAsync("/person/9001");
                await page.Locator(".media-card", new() { HasText = "Example Storm" }).Locator(".media-cover").ClickAsync();
                await page.WaitForURLAsync("**/person/9001/release/" + Release + "**");
                await Assertions.Expect(page.Locator("h2", new() { HasText = "Example Storm" })).ToBeVisibleAsync();

                await page.GotoAsync("/person/9001");
                await page.Locator(".track-list a.episode-link", new() { HasText = "Song 2" }).ClickAsync();
                await page.WaitForURLAsync("**/title/9201**");
                await Assertions.Expect(page.Locator("#u92012")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("current"));
            }
            catch (Exception exception) when (exception is not AssertInconclusiveException)
            {
                await Evidence.SaveAsync(page, "music-pages");
                throw;
            }
        }
    }
}
