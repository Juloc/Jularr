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
                var play = file.GetByRole(AriaRole.Link, new() { Name = "Play", Exact = true });
                await Steps.WaitUntilAsync(async () =>
                {
                    await page.GotoAsync("/Games/Files");
                    return await file.GetByRole(AriaRole.Link, new() { Name = "Jularr Homebrew", Exact = true }).CountAsync() > 0;
                }, "The scan did not make the file a game.", TimeSpan.FromMinutes(1));
                await play.ClickAsync();
                await page.WaitForURLAsync("**/Game/*");
                var game = new Uri(page.Url).AbsolutePath;

                // The second person asks for an account; the Owner enables it.
                await Steps.SetModuleAsync(page, "Let visitors ask for an account", true);
                await SignOutAsync(page);
                await page.GotoAsync("/Account/Register");
                var form = Steps.FormWith(page, "Create account & request access");
                await form.Locator("[name=Username]").FillAsync(Username);
                await form.Locator("[name=Password]").FillAsync(Password);
                await form.Locator("[name=PasswordConfirmation]").FillAsync(Password);
                await Steps.SubmitAsync(page, form);
                await SignInAsync(page, Owner.Username, Owner.Password);
                await page.GotoAsync("/Admin/Accounts");
                await Steps.FollowAsync(page, page.Locator("tr", new() { HasText = Username }).GetByRole(AriaRole.Link, new() { Name = "Edit" }));
                var account = page.Locator("main form", new() { Has = page.Locator("[name=IsEnabled]") });
                await account.Locator("[name=IsEnabled]").SelectOptionAsync("True");
                await Steps.SubmitAsync(page, account);

                // The first person plays and saves.
                await page.GotoAsync(game);
                await GamePathTests.StartAsync(page, tap: false);
                await page.RunAndWaitForResponseAsync(() => page.EvaluateAsync($$"""
                    () => {
                        const game = window.EJS_emulator.gameManager;
                        const path = game.getSaveFilePath();
                        let folder = "";
                        for (const part of path.split("/").slice(1, -1)) {
                            folder += "/" + part;
                            if (!game.FS.analyzePath(folder).exists) game.FS.mkdir(folder);
                        }
                        game.FS.writeFile(path, new Uint8Array([{{Memory}}]));
                        game.saveSaveFiles();
                    }
                    """), response => response.Url.EndsWith("/saves/Memory", StringComparison.Ordinal) && response.Request.Method == "PUT" && response.Ok);
                await page.EvaluateAsync("() => new Promise(done => window.EJS_emulator.gameManager.FS.syncfs(false, done))");

                // The second person, in the same browser, finds nothing of the first and uploads nothing.
                await SignOutAsync(page);
                await SignInAsync(page, Username, Password);
                await page.GotoAsync(game);
                await GamePathTests.StartAsync(page, tap: false);
                Assert.AreEqual("", await page.EvaluateAsync<string>(ReadMemory), "The second person got the save of the first.");
                await page.EvaluateAsync("() => window.EJS_emulator.gameManager.saveSaveFiles()");
                await page.WaitForTimeoutAsync(1000);
                await jularr.RunSqlAsync("""
                    DO $$ BEGIN IF (SELECT count(*) FROM "GameSaves") <> 1 THEN RAISE EXCEPTION 'The second person has a save.'; END IF; END $$
                    """);

                await SignOutAsync(page);
                await SignInAsync(page, Owner.Username, Owner.Password);
                await page.GotoAsync(game);
                await GamePathTests.StartAsync(page, tap: false);
                Assert.AreEqual(Memory, await page.EvaluateAsync<string>(ReadMemory), "The first person lost the save.");
            }
            catch (Exception exception) when (exception is not AssertInconclusiveException)
            {
                await Evidence.SaveAsync(page, "game-saves");
                throw;
            }
        }

        private static async Task SignOutAsync(IPage page)
        {
            await page.GotoAsync("/Account/Logout");
            await Steps.SubmitAsync(page, Steps.FormWith(page, "Sign out"));
        }

        private static async Task SignInAsync(IPage page, string username, string password)
        {
            await page.GotoAsync("/Account/Login");
            await page.FillAsync("[name=Username]", username);
            await page.FillAsync("[name=Password]", password);
            await page.Locator("form button[type=submit]").First.ClickAsync();
            await page.WaitForURLAsync(url => !url.Contains("/Account/Login", StringComparison.Ordinal));
        }
    }
}
