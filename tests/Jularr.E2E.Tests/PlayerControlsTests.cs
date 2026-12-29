using Microsoft.Playwright;

namespace Jularr.E2E.Tests
{
    // The new player (/watch) as a person uses it: the chapters in their panel, the sign of play and pause, two subtitle lines at once, the sync strip with its ruler and wave,
    // and the larger keys on a narrow picture.
    [TestClass]
    public sealed class PlayerControlsTests
    {
        // A film of a minute with three chapters and an English subtitle file; its playback, its subtitle and its waveform are stand-ins below, so no FFmpeg is needed.
        private const string Seed = """
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear") VALUES (9401, 1, 'Example Film', 2021);
            INSERT INTO "WorkEditions" ("WorkId") SELECT "Id" FROM "Works";
            INSERT INTO "WorkVersions" ("WorkId", "WorkEditionId") SELECT "WorkId", "Id" FROM "WorkEditions";
            INSERT INTO "MediaAssets" ("WorkId", "WorkVersionId", "MediaAssetTypeId") SELECT "WorkId", "Id", 1 FROM "WorkVersions";
            DO $$ DECLARE mount bigint; root bigint; asset bigint; film bigint;
            BEGIN
                INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") VALUES ('Page fixtures', 3, '/page-test-library', FALSE) RETURNING "Id" INTO mount;
                INSERT INTO "LibraryRoots" ("Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES ('Films', 1, mount, 'films') RETURNING "Id" INTO root;
                SELECT "Id" INTO asset FROM "MediaAssets" WHERE "WorkId" = 9401;
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") VALUES (root, 'film.mp4', 100, now(), now(), asset) RETURNING "Id" INTO film;
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") VALUES (root, 'film.en.srt', 10, now(), now(), asset);
                UPDATE "StoredFiles" SET "ProbedAt" = now(), "DurationMs" = 60000 WHERE "Id" = film;
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Codec", "Language", "Channels", "IsDefault", "IsForced")
                    VALUES (film, 0, 1, 'h264', NULL, NULL, TRUE, FALSE), (film, 1, 2, 'aac', 'de', 2, TRUE, FALSE);
                INSERT INTO "MediaChapters" ("StoredFileId", "ChapterIndex", "StartMs", "EndMs", "Title")
                    VALUES (film, 0, 0, 20000, 'Opening'), (film, 1, 20000, 40000, 'Middle'), (film, 2, 40000, 60000, 'End');
            END $$;
            """;

        // Two people at once, the second a moment later, and a line further on.
        private const string Subtitle = "WEBVTT\n\n00:00:01.000 --> 00:00:30.000\nFirst voice\n\n00:00:02.000 --> 00:00:30.000\nSecond voice\n\n00:00:33.000 --> 00:00:36.000\nLater line\n";

        private static byte[] Tone()
        {
            const int rate = 8000, samples = rate * 60;
            var data = new byte[44 + samples];
            void Text(int at, string text) { for (var index = 0; index < text.Length; index++) data[at + index] = (byte)text[index]; }
            void Number(int at, int value) => BitConverter.GetBytes(value).CopyTo(data, at);
            void Short(int at, short value) => BitConverter.GetBytes(value).CopyTo(data, at);
            Text(0, "RIFF"); Number(4, 36 + samples); Text(8, "WAVEfmt "); Number(16, 16); Short(20, 1); Short(22, 1); Number(24, rate); Number(28, rate); Short(32, 1); Short(34, 8); Text(36, "data"); Number(40, samples);
            for (var index = 0; index < samples; index++) data[44 + index] = (byte)(128 + 40 * Math.Sin(index / 8.0));
            return data;
        }

        private static Task<double> TimeAsync(IPage page) => page.EvaluateAsync<double>("() => document.querySelector('video').currentTime");

        // The keys hide while something plays; a moved mouse brings them back.
        private static async Task WakeAsync(IPage page)
        {
            await page.Mouse.MoveAsync(300, 300);
            await page.Mouse.MoveAsync(360, 320);
        }

        private static async Task<LocatorBoundingBoxResult> BoxAsync(ILocator locator) => (await locator.BoundingBoxAsync())!;

        [TestMethod]
        [Timeout(600_000)]
        public async Task Chapters_PlaySign_TwoVoices_AndSync_WorkAsAPersonUsesThem()
        {
            var tone = Tone();
            var settings = new Dictionary<string, string>();
            await using var jularr = await JularrInstance.StartAsync(settings);
            await using var session = await BrowserSession.StartAsync(jularr);
            var page = session.Page;
            await Owner.SetUpAndSignInAsync(page);
            // The first run is the old one; with the switch on after it, the new pages are served beside the old ones.
            settings["JULARR_NEW_PAGES"] = "library";
            await jularr.RestartAsync();
            await jularr.RunSqlAsync(Seed);
            var asset = await jularr.ScalarAsync("SELECT \"Id\" FROM \"MediaAssets\" WHERE \"WorkId\" = 9401");

            await page.RouteAsync("**/api/v1/playback/assets/*/sessions", route => route.FulfillAsync(new()
            {
                ContentType = "application/json", Body = "{\"playbackSessionId\":\"test\",\"playbackModeTypeId\":1,\"streamUrl\":\"/test/tone.wav\",\"resumePositionMs\":0}"
            }));
            await page.RouteAsync("**/api/v1/playback/sessions/**", route => route.FulfillAsync(new() { ContentType = "application/json", Body = "{}" }));
            await page.RouteAsync("**/test/tone.wav", route =>
            {
                if (!route.Request.Headers.TryGetValue("range", out var range))
                    return route.FulfillAsync(new() { ContentType = "audio/wav", BodyBytes = tone, Headers = new Dictionary<string, string> { ["Accept-Ranges"] = "bytes" } });
                var parts = range.Replace("bytes=", "").Split('-');
                var from = int.Parse(parts[0]);
                var to = Math.Min(parts[1].Length > 0 ? int.Parse(parts[1]) : tone.Length - 1, tone.Length - 1);
                return route.FulfillAsync(new() { Status = 206, ContentType = "audio/wav", BodyBytes = tone[from..(to + 1)], Headers = new Dictionary<string, string> { ["Accept-Ranges"] = "bytes", ["Content-Range"] = $"bytes {from}-{to}/{tone.Length}" } });
            });
            await page.RouteAsync("**/api/v1/playback/assets/*/subtitles/*", route => route.FulfillAsync(new() { ContentType = "text/vtt", Body = Subtitle }));
            var waves = 0;
            await page.RouteAsync("**/audio/1/waveform?*", route =>
            {
                waves++;
                return route.FulfillAsync(new() { ContentType = "application/octet-stream", BodyBytes = [.. Enumerable.Range(0, 1800).Select(index => (byte)(index % 40 < 20 ? 200 : 4))] });
            });

            try
            {
                // what the old page said while the program was started anew is not the player's
                session.Problems.Clear();
                await page.SetViewportSizeAsync(1400, 900);
                await page.GotoAsync("/watch/" + asset);
                // the new pages have a sign-in of their own
                await page.GetByLabel("User name").FillAsync(Owner.Username);
                await page.GetByLabel("Password", new() { Exact = true }).FillAsync(Owner.Password);
                await page.GetByRole(AriaRole.Button, new() { Name = "Next", Exact = true }).ClickAsync();
                await page.WaitForURLAsync("**/watch/*");
                await page.WaitForFunctionAsync("() => document.querySelector('video').currentTime > 0.5");

                // The chapters open from the key at the top right; a row jumps there, and the line has a gap at each start.
                await WakeAsync(page);
                await page.Locator("[data-action=chapters]").ClickAsync();
                var rows = page.Locator("#player-chapters .player__chapter");
                await Assertions.Expect(rows).ToHaveCountAsync(3);
                await Assertions.Expect(rows.Nth(0)).ToHaveAttributeAsync("aria-current", "true");
                await rows.Nth(1).ClickAsync();
                await Assertions.Expect(page.Locator("#player-chapters")).ToBeHiddenAsync();
                await page.WaitForFunctionAsync("() => document.querySelector('video').currentTime >= 20");
                Assert.IsTrue(await page.EvaluateAsync<bool>("() => document.querySelector('[data-role=timeline]').style.getPropertyValue('--gaps').startsWith('linear-gradient')"));

                // Play and pause show their sign in the middle, also while the keys are shown.
                await WakeAsync(page);
                await page.Keyboard.PressAsync("Space");
                await Assertions.Expect(page.Locator("[data-role=transport-feedback]")).ToBeVisibleAsync();
                await Assertions.Expect(page.Locator(".player:not(.player--idle)")).ToHaveCountAsync(1);
                Assert.IsTrue(await page.EvaluateAsync<bool>("() => document.querySelector('video').paused"));

                // Two lines at once: the one that starts later stands above, both in the middle of the picture.
                await page.EvaluateAsync("() => { document.querySelector('video').currentTime = 5; }");
                await WakeAsync(page);
                await page.Locator(".player__options [data-action=subtitles]:visible").ClickAsync();
                var subtitles = page.Locator("#player-subtitles");
                await Assertions.Expect(subtitles.GetByRole(AriaRole.Heading, new() { Name = "Your languages" })).ToBeVisibleAsync();
                await subtitles.Locator("label.over-line", new() { HasText = "English" }).ClickAsync();
                var lines = page.Locator("[data-role=lines-first] p");
                await Assertions.Expect(lines).ToHaveCountAsync(2);
                var first = await BoxAsync(lines.Filter(new() { HasText = "First voice" }).Locator("span"));
                var second = await BoxAsync(lines.Filter(new() { HasText = "Second voice" }).Locator("span"));
                Assert.IsTrue(second.Y + second.Height <= first.Y + 1, $"second {second.Y} above first {first.Y}");
                await subtitles.Locator("[data-action=look]").ClickAsync();
                await Assertions.Expect(page.Locator("#player-look")).ToBeVisibleAsync();
                var example = await BoxAsync(page.Locator("[data-role=lines-first] p span"));
                Assert.AreEqual(700, example.X + example.Width / 2, 2, "The lines stay in the middle while the look is set.");
                await page.Keyboard.PressAsync("Escape");
                await page.Keyboard.PressAsync("Escape");

                // The strip: a press on a line puts its start at now, a press that barely moves is no drag, Done ends it, and the key then says what is set.
                await WakeAsync(page);
                await page.Locator(".player__options [data-action=subtitles]:visible").ClickAsync();
                await subtitles.Locator("[data-action=sync-subtitle]").ClickAsync();
                var figure = page.Locator("[data-role=sync-figure]");
                await Assertions.Expect(figure).ToHaveValueAsync("0 ms");
                await Assertions.Expect(page.Locator("[data-sync=reset]")).ToBeHiddenAsync();
                await page.EvaluateAsync("() => { const video = document.querySelector('video'); video.pause(); video.currentTime = 31; }");
                var later = page.Locator(".player__block", new() { HasText = "Later line" });
                await Assertions.Expect(later).ToBeVisibleAsync();
                var block = await BoxAsync(later);
                await page.Mouse.MoveAsync(block.X + 10, block.Y + block.Height / 2);
                await page.Mouse.DownAsync();
                await page.Mouse.MoveAsync(block.X + 13, block.Y + block.Height / 2);
                await page.Mouse.UpAsync();
                await Assertions.Expect(figure).ToHaveValueAsync("\u22122.00 s");
                await Assertions.Expect(page.Locator("[data-role=sync-words]")).ToHaveTextAsync("2.00 s earlier than in the file");
                await page.WaitForFunctionAsync("() => { const canvas = document.querySelector('[data-role=sync-ruler] canvas'); return !canvas.hidden && canvas.getContext('2d').getImageData(0, 0, canvas.width, canvas.height).data.some(value => value !== 0); }");
                Assert.IsTrue(waves > 0);
                await page.Locator("[data-sync=close] button").ClickAsync();
                await Assertions.Expect(page.Locator("[data-role=sync]")).ToBeHiddenAsync();
                await WakeAsync(page);
                await page.Locator(".player__options [data-action=subtitles]:visible").ClickAsync();
                await Assertions.Expect(subtitles.Locator("[data-action=sync-subtitle]")).ToContainTextAsync("2.00 s");
                await Assertions.Expect(subtitles.Locator("label.over-line", new() { HasText = "English" })).ToContainTextAsync("2.00 s");
                await page.Keyboard.PressAsync("Escape");

                // In the bar the keys are the small ones, in the middle of a narrow picture the large ones.
                await Assertions.Expect(page.Locator(".player__middle [data-action=toggle]")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("in-bar"));
                await page.SetViewportSizeAsync(390, 844);
                await Assertions.Expect(page.Locator(".player__middle [data-action=toggle]")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("main"));

                CollectionAssert.AreEqual(Array.Empty<string>(), session.Problems.ToArray(), string.Join("\n", session.Problems));
            }
            catch (Exception exception) when (exception is not AssertInconclusiveException)
            {
                await Evidence.SaveAsync(page, "player-controls");
                throw;
            }
        }
    }
}
