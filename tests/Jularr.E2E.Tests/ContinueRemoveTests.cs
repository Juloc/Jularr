using Microsoft.Playwright;

namespace Jularr.E2E.Tests
{
    // A started title is taken out of Continue from its card's menu: the card goes without a load, the progress stays.
    [TestClass]
    public sealed class ContinueRemoveTests
    {
        private const string Seed = """
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (9301, 1, 'Example Walk One'), (9302, 1, 'Example Walk Two');
            INSERT INTO "WorkEditions" ("WorkId") SELECT "Id" FROM "Works" WHERE "Id" IN (9301, 9302);
            INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT "WorkId", "WorkId", "Id" FROM "WorkEditions" WHERE "WorkId" IN (9301, 9302);
            INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") SELECT "Id", "Id", "Id", 1 FROM "Works" WHERE "Id" IN (9301, 9302);
            INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") VALUES ('Walk Mount', 3, '/walk', FALSE);
            INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") OVERRIDING SYSTEM VALUE SELECT 931, 'Walk Films', 1, "Id", 'films' FROM "StorageMounts" WHERE "Name" = 'Walk Mount';
            INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") SELECT 931, "Id" || '.mkv', 100, now(), now(), "Id" FROM "MediaAssets" WHERE "Id" IN (9301, 9302);
            INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "ProgressPositionTypeId", "PositionMs", "DurationMs")
                SELECT profile."ProfileId", work."Id", 1, 600000, 3600000 FROM "AccountProfiles" AS profile CROSS JOIN "Works" AS work WHERE work."Id" IN (9301, 9302);
            """;

        [TestMethod]
        [Timeout(600_000)]
        public async Task TheMenuOfAStartedCardTakesItOutInPlace()
        {
            await using var session = await NewPagesSession.StartAsync(Seed);
            var page = session.Page;
            await page.SetViewportSizeAsync(390, 844);
            await page.GotoAsync("/library");
            await page.EvaluateAsync("window.stays = true");
            var row = page.Locator("[data-swap=continue]");
            await Assertions.Expect(row.Locator(".media-card")).ToHaveCountAsync(2);
            var card = row.Locator(".media-card", new() { HasText = "Example Walk One" });
            // a right click has the card's own line and the title's whole menu under it
            await card.ClickAsync(new() { Button = MouseButton.Right });
            var menu = page.Locator(".context-place .menu");
            await Assertions.Expect(menu.Locator("button[form=continue-hide]")).ToHaveCountAsync(1);
            await Assertions.Expect(menu.Locator("a[href='/title/9301']").First).ToBeVisibleAsync();
            await page.Keyboard.PressAsync("Escape");
            await card.Locator(".media-tools summary").ClickAsync();
            await card.Locator("button[form=continue-hide]").ClickAsync();

            await Assertions.Expect(row.Locator(".media-card")).ToHaveCountAsync(1);
            await Assertions.Expect(row).ToContainTextAsync("Example Walk Two");
            await Assertions.Expect(page.Locator(".toast")).ToBeVisibleAsync();
            Assert.IsTrue(await page.EvaluateAsync<bool>("window.stays === true"), "the page was loaded again");
            // the progress is kept: the title is still in the library with its place, and gone from the row after a load too
            await page.ReloadAsync();
            await Assertions.Expect(row.Locator(".media-card")).ToHaveCountAsync(1);
            await page.GotoAsync("/title/9301");
            await Assertions.Expect(page.Locator("body")).ToContainTextAsync("Example Walk One");
        }
    }
}
