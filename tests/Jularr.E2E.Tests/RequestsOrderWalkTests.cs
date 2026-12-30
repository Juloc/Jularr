using Microsoft.Playwright;

namespace Jularr.E2E.Tests
{
    // The tabs and the order of "My requests", pressed: the address carries both and the rows stand in that order.
    [TestClass]
    public sealed class RequestsOrderWalkTests
    {
        private const string Seed = """
            UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'Requests');
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (9401, 1, 'Zebra Example'), (9402, 1, 'Apple Example');
            INSERT INTO "WorkTitles" ("WorkId", "Title", "IsManual") SELECT "Id", "CanonicalTitle", TRUE FROM "Works" WHERE "Id" IN (9401, 9402);
            INSERT INTO "AcquisitionRequests" ("WorkId", "RequestedByProfileId", "RequestedByAccountId", "AcquisitionRequestStatusTypeId", "UiLocaleId", "CreatedAt")
                SELECT work."Id", own."ProfileId", own."AccountId", 1, (SELECT min("Id") FROM "UiLocales"), now() - (work."Id" - 9401) * interval '1 hour' FROM "AccountProfiles" AS own CROSS JOIN "Works" AS work WHERE work."Id" IN (9401, 9402);
            """;

        [TestMethod]
        [Timeout(600_000)]
        public async Task ATabAndAnOrderStayTogether()
        {
            await using var session = await NewPagesSession.StartAsync(Seed);
            var page = session.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await page.GotoAsync("/requests");
            var titles = page.Locator("#requests-list .media-item h3, #requests-list .media-item .media-link");
            await Assertions.Expect(titles.First).ToContainTextAsync("Zebra Example");
            await page.Locator("b-menu summary:has-text('Newest'), b-menu summary:has-text('Neueste')").ClickAsync();
            await page.Locator(".menu a[href*='sort=title']").ClickAsync();
            await page.WaitForURLAsync(url => url.Contains("sort=title", StringComparison.Ordinal));
            await Assertions.Expect(titles.First).ToContainTextAsync("Apple Example");
            await page.Locator(".tabbar a[href*='list=awaiting']").ClickAsync();
            await page.WaitForURLAsync(url => url.Contains("list=awaiting", StringComparison.Ordinal) && url.Contains("sort=title", StringComparison.Ordinal));
            await Assertions.Expect(titles.First).ToContainTextAsync("Apple Example");
            Assert.IsTrue(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"));
        }
    }
}
