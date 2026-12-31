using Microsoft.Playwright;

namespace Jularr.E2E.Tests
{
    // Two people who use one browser never get each other's game saves, although EmulatorJS keeps every save of the browser in one folder.
    [TestClass]
    public sealed class GameSavesTests
    {
        private const string Username = "player_e2e";
        private const string Password = "E2e-Player-Password-123!";

        // The save memory of the first person; the homebrew has none of its own.
        private const string Memory = "74,85,76,65,82,82";

        private const string ReadMemory = """
            () => {
                const game = window.EJS_emulator.gameManager;
                const path = game.getSaveFilePath();
                return game.FS.analyzePath(path).exists ? game.FS.readFile(path).join(",") : "";
            }
            """;

        [TestMethod]
        [Timeout(600_000)]
        public async Task TwoPeopleInOneBrowser_KeepTheirOwnSaves()
        {
            using var folders = new Folders("Games");
            var homebrew = Directory.CreateDirectory(Path.Combine(folders.Library, "Games", "Homebrew")).FullName;
            await File.WriteAllBytesAsync(Path.Combine(homebrew, "Jularr Homebrew.nds"), HomebrewRoms.NintendoDs());
            await using var fakes = await FakeServices.StartAsync(folders.Downloads);
            await using var jularr = await JularrInstance.StartAsync(new Dictionary<string, string>
            {
                ["Providers:Libretro"] = fakes.Libretro.ToString(),
                ["Storage:LocalPaths:0"] = folders.Library
            });
            await using var session = await BrowserSession.StartAsync(jularr);
            var page = session.Page;

            try
            {
                await Owner.SetUpAndSignInAsync(page);
                await Steps.AddLibraryAsync(page, folders.Library, new LibraryPath("Games", "Game"));
                await page.GotoAsync("/Admin/Storage");
                await Steps.FollowAsync(page, page.Locator(".feature-card", new() { HasText = "Library" }).GetByRole(AriaRole.Link, new() { Name = "Edit", Exact = true }));
                await Steps.SubmitAsync(page, page.Locator("tr", new() { HasText = "/Games" }).Locator("form").Filter(new() { Has = page.GetByRole(AriaRole.Button, new() { Name = "Scan" }) }));
                // Until the scan has made the file a game, its row plays the bare file, whose saves stay in the browser.
                var file = page.Locator("tr", new() { HasText = "Jularr Homebrew.nds" });
                var play = file.Locator("a[href^='/play/']");
                await Steps.WaitUntilAsync(async () =>
                {
                    await page.GotoAsync("/games/files");
                    return await play.CountAsync() > 0;
                }, "The scan did not make the file a game.", TimeSpan.FromMinutes(1));
                // the row has the link twice, one of them for the narrow layout
                await file.GetByRole(AriaRole.Link, new() { Name = "Play", Exact = true }).ClickAsync();
                await page.WaitForURLAsync("**/play/*");
                var game = new Uri(page.Url).AbsolutePath;

                // The second person joins by the Owner's invitation, in a browser of their own that is gone afterwards.
                await using (var joining = await BrowserSession.StartAsync(jularr))
                {
                    await Steps.InviteAsync(page, joining.Page, Username, Password);
                }

                // The first person plays and saves.
                await page.GotoAsync(game);
                var running = (await GamePathTests.StartPlayAsync(page)).Frame;
                // the frame of the emulator reads the memory every few seconds, and the page stores what changed
                await page.RunAndWaitForResponseAsync(() => running.EvaluateAsync($$"""
                    () => {
                        const game = window.EJS_emulator.gameManager;
                        const path = game.getSaveFilePath();
                        let folder = "";
                        for (const part of path.split("/").slice(1, -1)) {
                            folder += "/" + part;
                            if (!game.FS.analyzePath(folder).exists) game.FS.mkdir(folder);
                        }
                        game.FS.writeFile(path, new Uint8Array([{{Memory}}]));
                        game.loadSaveFiles();
                    }
                    """), response => response.Url.Contains("/memory?basedOn=", StringComparison.Ordinal) && response.Request.Method == "PUT" && response.Ok);

                // The second person, in the same browser, finds nothing of the first and uploads nothing.
                await Steps.SignOutAsync(page);
                await Steps.SignInAsync(page, Username, Password);
                await page.GotoAsync(game);
                running = (await GamePathTests.StartPlayAsync(page)).Frame;
                Assert.AreEqual("", await running.EvaluateAsync<string>(ReadMemory), "The second person got the save of the first.");
                // longer than the frame waits between two looks at the memory
                await page.WaitForTimeoutAsync(6000);
                await jularr.RunSqlAsync("""
                    DO $$ BEGIN IF (SELECT count(*) FROM "GameSaves") <> 1 THEN RAISE EXCEPTION 'The second person has a save.'; END IF; END $$
                    """);

                await Steps.SignOutAsync(page);
                await Steps.SignInAsync(page, Owner.Username, Owner.Password);
                await page.GotoAsync(game);
                running = (await GamePathTests.StartPlayAsync(page)).Frame;
                Assert.AreEqual(Memory, await running.EvaluateAsync<string>(ReadMemory), "The first person lost the save.");
            }
            catch (Exception exception) when (exception is not AssertInconclusiveException)
            {
                await Evidence.SaveAsync(page, "game-saves");
                throw;
            }
        }
    }
}
