using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Jularr.E2E.Tests
{
    // The header search of the administration: typed words suggest the kept titles, and one opens its page.
    [TestClass]
    public sealed class HeaderSearchTests
    {
        [TestMethod]
        [Timeout(300_000)]
        public async Task AdministrationSearch_SuggestsKeptTitles_AndOpensTheChosenOne()
        {
            await using var jularr = await JularrInstance.StartAsync();
            await using var browser = await BrowserSession.StartAsync(jularr);
            var page = browser.Page;
            await Owner.SetUpAndSignInAsync(page);
            await jularr.RunSqlAsync("""
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'LocalDiscovery';
                UPDATE "ExternalWorkSyncs" SET "CompletedAt" = now() WHERE "Namespace" = 'tmdb_movie';
                INSERT INTO "Works" ("Id", "CatalogNamespace", "MediaTypeId", "CanonicalTitle", "ReleasedOn", "ImageUrl", "Popularity", "Rating", "Votes") VALUES
                    (9603, 'tmdb_movie', 1, 'The Matrix', '1999-03-31', 'https://127.0.0.1/603.jpg', 80, 8.7, 25000),
                    (9604, 'tmdb_movie', 1, 'The Matrix Reloaded', '2003-05-15', 'https://127.0.0.1/604.jpg', 60, 7.0, 10000);
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (9603, 'tmdb_movie', '603'), (9604, 'tmdb_movie', '604');
                """);

            await page.GotoAsync("/Admin/Jobs");
            var search = page.Locator(".app-header .search-box input[type=search]");
            var popup = page.Locator(".app-search__popup");
            var suggestions = popup.Locator(".app-search__hit");
            var answer = await page.RunAndWaitForResponseAsync(() => search.FillAsync("matr"), response => response.Url.Contains("/HeaderSearch", StringComparison.Ordinal));
            Assert.AreEqual(200, answer.Status, answer.Url);
            StringAssert.Contains(await answer.TextAsync(), "app-search__hit", answer.Url);
            await Assertions.Expect(suggestions).ToHaveCountAsync(2);
            await Assertions.Expect(popup.Locator(".app-search__type")).ToHaveTextAsync(["Movies"]);
            await Assertions.Expect(suggestions.First).ToHaveAttributeAsync("href", "/title/9603");
            await Assertions.Expect(popup.Locator(".app-search__all")).ToHaveAttributeAsync("href", "/?q=matr");
            await search.PressAsync("Escape");
            await Assertions.Expect(popup).ToBeHiddenAsync();

            // On a phone the icon opens the field, the suggestions fill the width, and one opens its title page.
            await page.SetViewportSizeAsync(390, 844);
            await page.Locator(".app-search__icon").ClickAsync();
            await search.FillAsync("matrix");
            await Assertions.Expect(suggestions).ToHaveCountAsync(2);
            Assert.AreEqual(390, (await popup.BoundingBoxAsync())!.Width, 1);
            await Evidence.SaveAsync(page, "admin-suggestions-phone");
            await suggestions.First.ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new Regex("/title/9603$"));
            await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "The Matrix", Exact = true }).First).ToBeVisibleAsync();

            // Enter searches every suggestion's type on base's Discover.
            await page.GotoAsync("/Admin/Jobs");
            await page.SetViewportSizeAsync(1280, 800);
            await search.FillAsync("matr");
            await search.PressAsync("Enter");
            await Assertions.Expect(page).ToHaveURLAsync(new Regex("/discover.*q=matr"));
            // the made-up covers of the two titles answer nobody
            var problems = browser.Problems.Where(problem => !problem.Contains(".jpg", StringComparison.Ordinal)).ToArray();
            CollectionAssert.AreEqual(Array.Empty<string>(), problems, string.Join(Environment.NewLine, problems));
        }
    }
}
