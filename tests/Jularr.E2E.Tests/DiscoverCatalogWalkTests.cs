using Microsoft.Playwright;

namespace Jularr.E2E.Tests
{
    // A filter only the provider knows, pressed in the sheet: the page stands, the titles come after, the chip takes it off; a provider that does not answer offers another try.
    [TestClass]
    public sealed class DiscoverCatalogWalkTests
    {
        private const string Seed = """
            UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'LocalDiscovery');
            UPDATE "ExternalWorkSyncs" SET "CompletedAt" = now() WHERE "Namespace" = 'anilist';
            INSERT INTO "Works" ("Id", "CatalogNamespace", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "ReleaseYear", "Popularity", "TrendingRank", "GenreIds", "CatalogFormatId", "CountryOfOrigin", "ImageUrl")
            SELECT 9800 + rank, 'anilist', 2, 1, 'Robot ' || rank, 2020, 1000 - rank, rank, '{10}', 1, CASE WHEN rank = 7 THEN 'KR' ELSE 'JP' END, 'https://images.example.com/' || rank || '.jpg' FROM generate_series(1, 25) AS rank;
            INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") SELECT "Id", 'anilist', "Id"::text FROM "Works" WHERE "Id" BETWEEN 9801 AND 9825;
            """;

        [TestMethod]
        [Timeout(600_000)]
        public async Task ACountryOfTheSheetNarrowsAndAChipTakesItOff()
        {
            await using var session = await NewPagesSession.StartAsync(Seed);
            var page = session.Page;
            await page.SetViewportSizeAsync(390, 844);
            await page.GotoAsync("/discover/anime");
            await page.Locator(".media-bar-filter").ClickAsync();
            var sheet = page.Locator("#filter");
            await sheet.Locator("b-dropdown:has(select[name=country]) .dd-button").ClickAsync();
            await page.GetByRole(AriaRole.Option, new() { NameRegex = new System.Text.RegularExpressions.Regex("Korea") }).Locator("visible=true").ClickAsync();
            await sheet.Locator(".filter-foot button[type=submit]").ClickAsync();

            await page.WaitForURLAsync(url => url.Contains("country=KR", StringComparison.Ordinal));
            var titles = page.Locator("#discover-titles .media-card");
            await Assertions.Expect(titles).ToHaveCountAsync(1);
            await Assertions.Expect(titles.First).ToContainTextAsync("Robot 7");
            await page.Locator(".chips a", new() { HasText = "Korea" }).ClickAsync();
            await page.WaitForURLAsync(url => !url.Contains("country=", StringComparison.Ordinal));

            // without the whole catalog the provider is asked, and it does not answer
            await session.Jularr.RunSqlAsync("""UPDATE "ExternalWorkSyncs" SET "CompletedAt" = NULL WHERE "Namespace" = 'anilist';""");
            await page.GotoAsync("/discover/anime?country=JP");
            await Assertions.Expect(page.Locator("b-pager .pager-retry")).ToBeVisibleAsync(new() { Timeout = 30_000 });
            await Assertions.Expect(page.Locator("b-pager .pager-fail")).ToBeVisibleAsync();
        }
    }
}
