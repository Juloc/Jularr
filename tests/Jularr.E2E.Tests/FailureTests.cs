using Microsoft.Playwright;

namespace Jularr.E2E.Tests
{
    // Outages and failures along the film path: each ends visible and recoverable, nothing is lost.
    [TestClass]
    public sealed class FailureTests
    {
        private static readonly FakeRelease Film = new("Big.Buck.Bunny.2008.1080p.WEB-DL.H264-JLR", "bunny", 2040, "");
        private static readonly FakeRelease LowerFilm = new("Big.Buck.Bunny.2008.720p.WEB-DL.H264-JLR", "bunny720", 2040, "");

        [TestMethod]
        [Timeout(600_000)]
        public async Task RestartDuringDownload_AndLostDatabaseConnections_Recover()
        {
            using var folders = new Folders("Movies");
            var video = await Steps.WriteVideoAsync(null, Path.Combine(folders.Fixtures, "video.webm"));
            await using var fakes = await FakeServices.StartAsync(folders.Downloads);
            await using var jularr = await StartAsync(fakes, folders);
            await using var session = await BrowserSession.StartAsync(jularr);
            var page = session.Page;

            try
            {
                await PrepareAsync(page, fakes, folders);

                // A failed background job stays on the Jobs page: the queue holds downloads only, so nothing below waits under Needs help.
                await jularr.RunSqlAsync("""
                    INSERT INTO "WorkerJobs" ("Key") VALUES ('operations') ON CONFLICT ("Key") DO NOTHING;
                    INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId", "WorkerJobKey", "ErrorKey", "FinishedAt") VALUES (4, 4, 'operations', 'metadata_unavailable', now()) ON CONFLICT DO NOTHING;
                    """);

                // The download is still running when Jularr stops.
                fakes.HoldDownloads = true;
                fakes.Offer(Film with { File = video });
                await Steps.OpenSearchAsync(page, FakeServices.MovieTitle);
                await Steps.GrabAsync(page, Film);
                await jularr.RestartAsync();

                // Still signed in; the running job, not a new one, is picked up again and imported once it finishes.
                await page.GotoAsync("/Admin/Queue");
                var queued = Steps.ListRow(page, FakeServices.MovieTitle);
                await Assertions.Expect(queued).ToContainTextAsync("Downloading");
                await Assertions.Expect(queued).ToContainTextAsync("40%");

                // The client moves on: the queue and the request show it without a reload.
                await page.EvaluateAsync("window.liveMarker = 1");
                fakes.HeldPercent = 70;
                var slow = new LocatorAssertionsToContainTextOptions { Timeout = 30_000 };
                await Assertions.Expect(queued).ToContainTextAsync("70%", slow);
                await Assertions.Expect(queued.Locator("progress").First).ToHaveAttributeAsync("value", "70");

                // The running download is the queue's one row; nothing waits for a person.
                await Assertions.Expect(page.Locator(".activity-queue .list-body .list-row")).ToHaveCountAsync(1);
                await Assertions.Expect(page.Locator(".activity-queue .list-row--warning")).ToHaveCountAsync(0);
                Assert.AreEqual(1, await page.EvaluateAsync<int>("window.liveMarker ?? 0"), "The queue was reloaded instead of updated.");
                await page.GotoAsync("/requests?list=all");
                var request = page.Locator("#requests-list .media-item", new() { HasText = FakeServices.MovieTitle });
                await Assertions.Expect(request).ToContainTextAsync("Downloading");
                // How far the download is, following without a reload, as the old requests page showed it. Asked for here, asserted at the end so the rest is walked.
                await page.EvaluateAsync("window.liveMarker = 2");
                var shownAt70 = (await request.InnerTextAsync()).Contains("70 %", StringComparison.Ordinal);
                fakes.HeldPercent = 90;
                var follows = await page.WaitForFunctionAsync("title => [...document.querySelectorAll('#requests-list .media-item')].some(row => row.textContent.includes(title) && row.textContent.includes('90 %')) && window.liveMarker === 2",
                    FakeServices.MovieTitle, new() { Timeout = 30_000 }).ContinueWith(waited => waited.IsCompletedSuccessfully);
                fakes.FinishDownloads();
                var details = await Steps.WaitForAvailableAsync(page, FakeServices.MovieTitle);
                Assert.AreEqual(1, fakes.Grabbed.Count);
                Assert.AreEqual(1, Directory.EnumerateFiles(Path.Combine(folders.Library, "Movies"), "*.webm", SearchOption.AllDirectories).Count());

                // Every database connection ends as in a PostgreSQL restart; pages work again without restarting Jularr.
                await page.GotoAsync("/Library");
                Assert.IsTrue(await jularr.DropConnectionsAsync() > 0, "The host held no database connection to lose.");
                await RecoverAsync(page, details);
                session.Problems.Clear();
                await page.GotoAsync("/Library");
                await page.GotoAsync(details);
                Assert.IsTrue(await page.GetByRole(AriaRole.Link, new() { Name = "Play", Exact = true }).CountAsync() > 0);

                CollectionAssert.AreEqual(Array.Empty<string>(), session.Problems.ToArray());
                Assert.IsTrue(shownAt70 && follows, "The requests page does not show how far a download is, nor follow it without a reload.");
            }
            catch (Exception exception) when (exception is not AssertInconclusiveException)
            {
                await Evidence.SaveAsync(page, "failure-restart");
                throw;
            }
        }

        [TestMethod]
        [Timeout(600_000)]
        public async Task FailedDownloadRetries_AndNasOutageKeepsBrowsing()
        {
            using var folders = new Folders("Movies");
            var video = await Steps.WriteVideoAsync(null, Path.Combine(folders.Fixtures, "video.webm"));
            await using var fakes = await FakeServices.StartAsync(folders.Downloads);
            await using var jularr = await StartAsync(fakes, folders);
            await using var session = await BrowserSession.StartAsync(jularr);
            var page = session.Page;

            try
            {
                await PrepareAsync(page, fakes, folders);

                // As Sonarr's: a broken download needs no person. It leaves the queue for the History, its release is blocked and the next good one is taken.

                // The good one is offered only once downloads work again: taken by the search in the background while they still fail, it would fail as well.
                fakes.FailDownloads = true;
                fakes.Offer(Film with { File = video });
                await Steps.OpenSearchAsync(page, FakeServices.MovieTitle);
                await Steps.GrabAsync(page, Film);
                await WaitForFailureInHistoryAsync(page);
                fakes.FailDownloads = false;
                fakes.Offer(LowerFilm with { File = video });

                // The queue holds nothing of it; the views of the entry sit next to it.
                await page.GotoAsync("/Admin/Queue");
                await Assertions.Expect(page.Locator("main")).Not.ToContainTextAsync("Download failed");
                var views = page.GetByRole(AriaRole.Navigation, new() { Name = "Pages of this area", Exact = true });
                await Assertions.Expect(views.Locator("a[href='/Admin/Queue/History']")).ToHaveCountAsync(1);
                await Assertions.Expect(views.Locator("a[href='/Admin/Queue/Blocked']")).ToHaveCountAsync(1);
                await Steps.OpenSearchAsync(page, FakeServices.MovieTitle);
                await Assertions.Expect(page.Locator("tr", new() { HasText = Film.Title })).ToContainTextAsync("Failed or blocked before");

                // The search, due again at once, may take it in the background first; then the page says it is already downloading.
                if (!fakes.Grabbed.Contains(fakes.NzbAddress(LowerFilm).ToString()))
                {
                    await Steps.FollowAsync(page, page.Locator("tr", new() { HasText = LowerFilm.Title }).Locator("form")
                        .Filter(new() { Has = page.GetByRole(AriaRole.Button, new() { Name = "In queue" }) }).Locator("button[type=submit]"));
                }

                var details = await Steps.WaitForAvailableAsync(page, FakeServices.MovieTitle);
                CollectionAssert.AreEqual(new[] { fakes.NzbAddress(Film).ToString(), fakes.NzbAddress(LowerFilm).ToString() }, fakes.Grabbed.ToArray());
                // Taken between the check and the click, the page answers that it is already downloading.
                if (session.Problems.All(problem => problem.Contains("409", StringComparison.Ordinal)))
                {
                    session.Problems.Clear();
                }

                // The library folder disappears: its state says so, browsing goes on, nothing plays.
                var offline = folders.Library + ".offline";
                await MoveAsync(folders.Library, offline);
                StringAssert.Contains(await CheckLibraryAsync(page), "Offline");
                // Playing says why it cannot start; only the refused start itself answers 503.
                await page.GotoAsync(details);
                await page.GetByRole(AriaRole.Link, new() { Name = "Play", Exact = true }).First.ClickAsync();
                var status = page.Locator("[data-role=status]");
                await Assertions.Expect(status).ToHaveTextAsync("The storage with this file is not there right now.", new() { Timeout = Steps.MediaTimeout });
                Assert.IsTrue(session.Problems.All(problem => problem.Contains("503", StringComparison.Ordinal)), string.Join(Environment.NewLine, session.Problems));
                session.Problems.Clear();

                // Only the empty mount point is left, as when the NAS drops on the host: not mounted, said on every screen size.
                Directory.CreateDirectory(folders.Library);
                StringAssert.Contains(await CheckLibraryAsync(page), "Not mounted");
                var card = page.Locator(".feature-card", new() { HasText = "Library" });
                var desktop = page.ViewportSize!;
                foreach (var (width, height) in new[] { (375, 812), (820, 1180), (1440, 900) })
                {
                    await page.SetViewportSizeAsync(width, height);
                    await page.ReloadAsync();
                    await Assertions.Expect(card).ToContainTextAsync("the folder is there, but the NAS behind it is missing");
                    Assert.IsFalse(await page.Locator("body").EvaluateAsync<bool>("body => body.scrollWidth > innerWidth + 1"), "The storage page runs wider than " + width + " px.");
                    await Evidence.SaveAsync(page, "storage-not-mounted-" + width);
                }

                await page.SetViewportSizeAsync(desktop.Width, desktop.Height);
                Directory.Delete(folders.Library);

                // Back again, it can be played as before.
                await MoveAsync(offline, folders.Library);
                StringAssert.Contains(await CheckLibraryAsync(page), "Online");
                await page.GotoAsync(details);
                Assert.IsTrue(await page.GetByRole(AriaRole.Link, new() { Name = "Play", Exact = true }).CountAsync() > 0);

                CollectionAssert.AreEqual(Array.Empty<string>(), session.Problems.ToArray());
            }
            catch (Exception exception) when (exception is not AssertInconclusiveException)
            {
                await Evidence.SaveAsync(page, "failure-download-nas");
                throw;
            }
        }

        // A download whose files do not clearly name the film waits in the queue with its reason; removing and blocking it takes the next good release at once.
        [TestMethod]
        [Timeout(600_000)]
        public async Task UnclearDownload_WaitsInTheQueue_AndRemoveAndBlockTakesTheNextRelease()
        {
            using var folders = new Folders("Movies");
            var video = await Steps.WriteVideoAsync(null, Path.Combine(folders.Fixtures, "video.webm"));

            // The first release holds a file of another year.
            var wrong = Path.Combine(folders.Fixtures, "wrong-year");
            Directory.CreateDirectory(wrong);
            File.Copy(video, Path.Combine(wrong, "Big.Buck.Bunny.2005.1080p.WEB-DL.H264-JLR.webm"));
            await using var fakes = await FakeServices.StartAsync(folders.Downloads);
            await using var jularr = await StartAsync(fakes, folders);
            await using var session = await BrowserSession.StartAsync(jularr);
            var page = session.Page;

            try
            {
                await Owner.SetUpAndSignInAsync(page);
                await Steps.SetTmdbKeyAsync(page);
                await Steps.AddLibraryAsync(page, folders.Library, new LibraryPath("Movies", "Movie"));
                await Steps.AddUsenetAsync(page, fakes, "2000,2040", searchesAutomatically: true);

                // Nobody searches by hand: the only release on offer is taken.
                fakes.Offer(Film with { File = wrong });
                await Steps.RequestAsync(page, "Bunny", FakeServices.MovieTitle);
                var waited = System.Diagnostics.Stopwatch.StartNew();
                while (!fakes.Grabbed.Contains(fakes.NzbAddress(Film).ToString()))
                {
                    Assert.IsTrue(waited.Elapsed < TimeSpan.FromMinutes(6), "The release was not taken automatically within six minutes.");
                    await Task.Delay(250);
                }

                // The doubt shows with its reason and the actions that decide it; there is nothing to pause while it waits.
                var waiting = await WaitForQueueRowAsync(page, "does not clearly match the film");
                await Assertions.Expect(waiting.GetByRole(AriaRole.Button, new() { Name = "Retry import", Exact = true })).ToBeVisibleAsync();
                await Assertions.Expect(waiting.GetByRole(AriaRole.Button, new() { Name = "Pause", Exact = true })).ToHaveCountAsync(0);
                await Evidence.SaveAsync(page, "queue-waiting");

                // As Sonarr's queue: the row's bin opens the remove dialog at once, which asks how to remove and whether to block.
                await waiting.GetByRole(AriaRole.Link, new() { Name = "Remove", Exact = true }).ClickAsync();
                var dialog = page.Locator("dialog#queue-remove[open]");
                await Assertions.Expect(dialog.GetByText("Remove from download client", new() { Exact = true })).ToBeVisibleAsync();
                await Evidence.SaveAsync(page, "queue-remove-dialog");
                fakes.Offer(LowerFilm with { File = video });
                await dialog.GetByText("Block and search again", new() { Exact = true }).ClickAsync();
                await Steps.SubmitAsync(page, dialog.Locator("form"));
                // The removal deletes the job from SABnzbd's queue and history; the next release may already be grabbed, imported and cleared after it.
                var commands = fakes.Commands.ToArray();
                CollectionAssert.AreEqual(new[] { "queue:delete:SABnzbd_nzo_bunny", "history:delete:SABnzbd_nzo_bunny" }, commands.Take(2).ToArray(), string.Join(", ", commands));
                Assert.IsFalse(commands.Skip(2).Any(command => command.EndsWith(":SABnzbd_nzo_bunny", StringComparison.Ordinal)), string.Join(", ", commands));

                // The blocked release is never taken again; the next one is searched at once and imports.
                waited.Restart();
                while (!fakes.Grabbed.Contains(fakes.NzbAddress(LowerFilm).ToString()))
                {
                    Assert.IsTrue(waited.Elapsed < TimeSpan.FromMinutes(6), "The next release was not taken within six minutes.");
                    await Task.Delay(250);
                }

                var details = await Steps.WaitForAvailableAsync(page, FakeServices.MovieTitle);
                CollectionAssert.AreEqual(new[] { fakes.NzbAddress(Film).ToString(), fakes.NzbAddress(LowerFilm).ToString() }, fakes.Grabbed.ToArray());
                await page.GotoAsync("/Admin/Queue/Blocked");
                await Assertions.Expect(Steps.ListRow(page, Film.Title)).ToHaveCountAsync(1);
                Assert.IsTrue(details.Length > 0);
            }
            catch (Exception exception) when (exception is not AssertInconclusiveException)
            {
                await Evidence.SaveAsync(page, "failure-unclear-download");
                throw;
            }
        }

        // The queue row with this reason once the download monitor has read the finished download.
        private static async Task<ILocator> WaitForQueueRowAsync(IPage page, string reason)
        {
            var row = Steps.ListRow(page, reason);
            await Steps.WaitForDownloadMonitorAsync(page, async () =>
            {
                await page.GotoAsync("/Admin/Queue");
                return await row.CountAsync() > 0;
            }, "No download waited with '" + reason + "'", TimeSpan.FromMinutes(2));
            return row.First;
        }

        private static Task<JularrInstance> StartAsync(FakeServices fakes, Folders folders) => JularrInstance.StartAsync(new Dictionary<string, string>
        {
            ["Providers:Tmdb"] = fakes.Tmdb3.ToString(),
            ["Providers:Tvdb"] = fakes.Tvdb4.ToString(),
            ["Providers:OpenLibrary"] = fakes.OpenLibrary.ToString(),
            ["Providers:AniList"] = fakes.AniList.ToString(),
            ["Providers:Images:image.tmdb.org"] = fakes.Images.ToString(),
            ["Providers:Images:artworks.thetvdb.com"] = fakes.Images.ToString(),
            ["Storage:LocalPaths:0"] = folders.Library
        });

        private static async Task PrepareAsync(IPage page, FakeServices fakes, Folders folders)
        {
            await Owner.SetUpAndSignInAsync(page);
            await Steps.SetTmdbKeyAsync(page);
            await Steps.AddLibraryAsync(page, folders.Library, new LibraryPath("Movies", "Movie"));
            await Steps.AddUsenetAsync(page, fakes, "2000,2040");
            await Steps.RequestAsync(page, "Bunny", FakeServices.MovieTitle);
        }

        // Pages may fail while the connections are gone; within half a minute they answer again.
        private static async Task RecoverAsync(IPage page, string address)
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (true)
            {
                var response = await page.GotoAsync(address);
                if (response is { Status: < 500 })
                {
                    return;
                }

                Assert.IsTrue(DateTime.UtcNow < deadline, "Jularr did not answer again after the database connections ended.");
                await page.WaitForTimeoutAsync(1000);
            }
        }

        // The failure reaches the History (and leaves the queue) with the download monitor's next pass.
        private static async Task WaitForFailureInHistoryAsync(IPage page) =>
            await Steps.WaitForDownloadMonitorAsync(page, async () =>
            {
                await page.GotoAsync("/Admin/Queue/History");
                return await Steps.ListRow(page, "Download failed").CountAsync() > 0;
            }, "No failed download in the History", TimeSpan.FromMinutes(2));

        // Another process may hold a file inside for a moment.
        private static async Task MoveAsync(string from, string to)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    Directory.Move(from, to);
                    return;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && attempt < 10)
                {
                    await Task.Delay(300);
                }
            }
        }

        // Checks the library connection and reports the state it shows.
        private static async Task<string> CheckLibraryAsync(IPage page)
        {
            await page.GotoAsync("/Admin/Storage");
            await Steps.FollowAsync(page, page.Locator(".feature-card", new() { HasText = "Library" }).GetByRole(AriaRole.Button, new() { Name = "Check now", Exact = true }));
            return await page.Locator(".feature-card", new() { HasText = "Library" }).InnerTextAsync();
        }
    }
}
