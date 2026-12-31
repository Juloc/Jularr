using Microsoft.Playwright;

namespace Jularr.E2E.Tests
{
    [TestClass]
    public sealed class ContentAvailabilityTests
    {
        private static ILocator Card(IPage page, string title) => page.Locator(".media-card", new() { HasText = title }).First;

        [TestMethod]
        [Timeout(300_000)]
        public async Task Settings_LibraryAndTrending_UseBothContentLanguagesAndMatchingSubtitles()
        {
            await using var jularr = await JularrInstance.StartAsync();
            await using var browser = await BrowserSession.StartAsync(jularr);
            var page = browser.Page;
            await Owner.SetUpAndSignInAsync(page);
            await jularr.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "CatalogNamespace", "ReleasedOn", "ImageUrl", "TrendingRank", "Popularity", "Rating", "Votes") VALUES
                    (7801, 1, 'Accepted film', 'tmdb_movie', '2000-01-01', 'https://127.0.0.1/7801.jpg', 1, 80, 8, 100),
                    (7802, 1, 'Subtitled film', 'tmdb_movie', '2000-01-01', 'https://127.0.0.1/7802.jpg', 2, 60, 8, 100),
                    (7803, 3, 'Accepted book', NULL, NULL, NULL, NULL, NULL, NULL, NULL);
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'LocalDiscovery';
                UPDATE "ExternalWorkSyncs" SET "CompletedAt" = now() WHERE "Namespace" = 'tmdb_movie';
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES
                    (7801, 'tmdb_movie', '7801'), (7802, 'tmdb_movie', '7802');
                """);
            await jularr.SeedLibraryFilesAsync();
            await jularr.RunSqlAsync("""
                UPDATE "WorkEditions" SET "LanguageCode" = 'en' WHERE "WorkId" = 7803;
                INSERT INTO "WantedItems" ("WorkId", "IsPaused") VALUES (7801, TRUE), (7802, FALSE), (7803, FALSE);
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Language", "IsDefault", "IsForced")
                SELECT file."Id", 0, 2, CASE WHEN asset."WorkId" = 7801 THEN 'eng' ELSE 'jpn' END, TRUE, FALSE
                FROM "StoredFiles" AS file JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId" WHERE asset."WorkId" IN (7801, 7802);
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Language", "IsDefault", "IsForced")
                SELECT "Id", 1, 3, 'deu', FALSE, FALSE FROM "StoredFiles" WHERE "MediaAssetId" = 7802;
                """);

            // The content languages are saved on their settings page; the menu language remains English.
            await page.GotoAsync("/settings/languages");
            await page.Locator("select[name=first]").SelectOptionAsync("de", new() { Force = true });
            await page.Locator("select[name=second]").SelectOptionAsync("en", new() { Force = true });
            await Evidence.SaveAsync(page, "content-languages-settings");
            await page.RunAndWaitForResponseAsync(() => page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync(),
                response => new Uri(response.Url).AbsolutePath == "/settings/languages" && response.Request.Method == "POST");
            await page.GotoAsync("/settings/languages");
            await Assertions.Expect(page.Locator("select[name=first]")).ToHaveValueAsync("de");
            await Assertions.Expect(page.Locator("select[name=second]")).ToHaveValueAsync("en");

            var bookSaid = true;
            foreach (var width in new[] { 1280, 390 })
            {
                await page.SetViewportSizeAsync(width, 844);

                // A card says with the flags of the person's own languages whether a title is heard or only read in them.
                await page.GotoAsync("/library");
                await Assertions.Expect(Card(page, "Accepted film").GetByRole(AriaRole.Img, new() { Name = "English (audio)", Exact = true })).ToHaveCountAsync(1);
                await Assertions.Expect(Card(page, "Subtitled film").GetByRole(AriaRole.Img, new() { Name = "German (subtitles)", Exact = true })).ToHaveCountAsync(1);
                await Assertions.Expect(Card(page, "Subtitled film").GetByRole(AriaRole.Img, new() { Name = "English (audio)", Exact = true })).ToHaveCountAsync(0);
                // what is there is not marked as looked for
                await Assertions.Expect(page.Locator(".media-card .media-mark")).ToHaveCountAsync(0);
                await Evidence.SaveAsync(page, "content-availability-library-" + width);

                await page.GotoAsync("/library/buecher");
                await Assertions.Expect(Card(page, "Accepted book")).ToBeVisibleAsync();
                // the old card said that the book is there in the person's language; asked here, asserted at the end so the rest is walked
                bookSaid &= await Card(page, "Accepted book").Locator(".lang-flag").CountAsync() > 0;

                // Cached Trending gets current local availability, including paused-but-present media.
                await page.GotoAsync("/discover/filme?list=trend");
                await Assertions.Expect(Card(page, "Accepted film").GetByRole(AriaRole.Img, new() { Name = "English (audio)", Exact = true })).ToHaveCountAsync(1);
                await Assertions.Expect(Card(page, "Subtitled film").GetByRole(AriaRole.Img, new() { Name = "German (subtitles)", Exact = true })).ToHaveCountAsync(1);
                await Evidence.SaveAsync(page, "content-availability-trending-" + width);
            }

            Assert.IsTrue(bookSaid, "A book's card in the library does not say that it is there in a language of the person.");
        }
    }
}
