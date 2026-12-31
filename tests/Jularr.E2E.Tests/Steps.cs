using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Security;
using Microsoft.Playwright;

namespace Jularr.E2E.Tests
{
    // What an administrator and a viewer do in the browser, shared by the path tests.
    internal static class Steps
    {
        public static readonly float MediaTimeout = 30_000;

        // A 1x1 PNG: blank provider pictures and comic pages.
        private static readonly byte[] Pixel = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");

        // Browser errors, script errors and server faults a page caused.
        public static ConcurrentQueue<string> Watch(IPage page)
        {
            var problems = new ConcurrentQueue<string>();
            page.Console += (_, message) =>
            {
                // A cover that its provider does not deliver (these tests have no real catalogs) is no fault of the page.
                if (message.Type == "error" && !(message.Text.StartsWith("Failed to load resource", StringComparison.Ordinal) && message.Location.Contains("/api/v1/covers/", StringComparison.Ordinal)))
                {
                    // A resource the browser could not load names its address, so a test can tell which one it was.
                    problems.Enqueue(page.Url + ": " + message.Text + (message.Text.StartsWith("Failed to load resource", StringComparison.Ordinal) ? " " + message.Location : ""));
                }
            };
            page.PageError += (_, error) => problems.Enqueue(page.Url + ": " + error);
            page.Response += (_, response) =>
            {
                if (response.Status >= 500) problems.Enqueue(response.Url + ": HTTP " + response.Status);
            };
            return problems;
        }

        // Pictures from provider hosts get a blank image; anything else leaving this machine fails visibly.
        public static async Task KeepLocalAsync(IBrowserContext context)
        {
            await context.RouteAsync(url => new Uri(url) is { IsLoopback: false, Scheme: "http" or "https" }, route =>
                route.Request.ResourceType == "image" ? route.FulfillAsync(new() { ContentType = "image/png", BodyBytes = Pixel }) : route.AbortAsync());
        }

        public static ILocator FormWith(IPage page, string button) =>
            page.Locator("main form").Filter(new() { Has = page.GetByRole(AriaRole.Button, new() { Name = button, Exact = true }) });

        // Clicks a link or button and waits for the page it leads to, swapped in place or loaded as a new document.
        public static async Task FollowAsync(IPage page, ILocator element)
        {
            // A search asks every indexer rung in turn and may take its time.
            // The page counts as arrived when its content (or the region an action swapped) was replaced and stopped changing for a moment: scripts of the new page still rearrange it right after the swap.
            await page.EvaluateAsync("""
                () => {
                    window.jularrFollowing = true;
                    window.jularrChangedAt = window.jularrStartedAt = performance.now();
                    window.jularrWatcher ??= new MutationObserver(() => { window.jularrChangedAt = performance.now(); });
                    window.jularrWatcher.observe(document.documentElement, { subtree: true, childList: true, attributes: true, characterData: true });
                    document.getElementById('app-content')?.setAttribute('data-followed', '');
                    // the pages on base have no such frame: their content is the main part
                    if (!document.getElementById('app-content')) document.querySelector('main')?.setAttribute('data-followed-main', '');
                    document.querySelectorAll('[data-region]').forEach(region => region.setAttribute('data-followed', ''));
                    window.jularrRegions = document.querySelectorAll('[data-region]').length;
                }
                """);
            await element.ClickAsync();
            await page.WaitForFunctionAsync("""
                () => (!window.jularrFollowing || !!document.querySelector('#app-content, main') && (!document.querySelector('#app-content[data-followed], main[data-followed-main]')
                        || document.querySelectorAll('[data-region][data-followed]').length < window.jularrRegions))
                    && document.readyState !== 'loading' && !document.querySelector('.htmx-request, .htmx-swapping')
                    && (!window.jularrWatcher || performance.now() - window.jularrChangedAt > 150 || performance.now() - window.jularrStartedAt > 5000)
                """, null, new() { Timeout = 120_000 });
        }

        // Submits, waits for the answering page and fails on the error it shows.
        public static async Task SubmitAsync(IPage page, ILocator form)
        {
            // A form saved through the page's pill has no visible button of its own.
            if (await form.GetAttributeAsync("data-save") is not null && await page.Locator("[data-save-pill]").CountAsync() > 0)
            {
                await SaveAsync(page);
                return;
            }

            await FollowAsync(page, form.Locator("button[type=submit]").Last);
            var alert = page.Locator("main [role=alert]:visible");
            if (await alert.CountAsync() > 0)
            {
                Assert.Fail("The form answered: " + await alert.First.InnerTextAsync());
            }
        }

        public static async Task SetTmdbKeyAsync(IPage page)
        {
            await page.GotoAsync("/Admin/Providers");
            var tmdb = page.Locator("#provider-tmdb form[action*='handler=Secret']");
            await tmdb.Locator("[name=Secret]").FillAsync(FakeServices.TmdbToken);
            await SubmitAsync(page, tmdb);

            // A series takes its seasons and episodes from TheTVDB.
            await page.GotoAsync("/Admin/Providers");
            var tvdb = page.Locator("#provider-tvdb form[action*='handler=Secret']");
            await tvdb.Locator("[name=Secret]").FillAsync(FakeServices.TvdbKey);
            await SubmitAsync(page, tvdb);
        }

        // Switches a module on the Modules page; its card is named with the module's description. A module that is blocked by a dependency stays as it is.
        public static async Task SetModuleAsync(IPage page, string description, bool enabled)
        {
            await page.GotoAsync("/Admin/Instance/Modules");
            var card = page.Locator(".setting-card").Filter(new() { Has = page.Locator(".setting-card__name", new() { HasText = description }) });
            if (await card.Locator("input[type=checkbox]").IsCheckedAsync() != enabled)
            {
                await card.Locator(".toggle").ClickAsync();
            }

            await SaveAsync(page);
        }

        // Saves every changed form of the page through its save pill and fails on an error the page shows.
        public static async Task SaveAsync(IPage page)
        {
            await FollowAsync(page, page.Locator("[data-save-pill] [data-save-submit]"));
            var alert = page.Locator("main [role=alert]:visible");
            if (await alert.CountAsync() > 0)
            {
                Assert.Fail("The page answered: " + await alert.First.InnerTextAsync());
            }
        }

        // A segmented choice is tapped on its label, as a person does: on a phone the 44 px label lies over its small radio.
        public static async Task ChooseSegmentAsync(ILocator form, string name, string value)
        {
            var choice = $"[name={name}][value={value}]";
            await form.Locator("label.ui-segment", new() { Has = form.Page.Locator(choice) }).ClickAsync();
            await Assertions.Expect(form.Locator(choice)).ToBeCheckedAsync();
        }

        // The local folder as a writable connection with one library path per media type folder.
        public static async Task AddLibraryAsync(IPage page, string localPath, params LibraryPath[] roots)
        {
            await page.GotoAsync("/Admin/Storage?protocol=Local");
            await page.FillAsync("form [name=Name]", "Library");
            await page.SelectOptionAsync("form [name=SharePath]", localPath);
            await ChooseSegmentAsync(page.Locator("form", new() { Has = page.Locator("[name=IsReadOnly]") }), "IsReadOnly", "False");
            await SubmitAsync(page, page.Locator("form", new() { Has = page.Locator("[name=SharePath]") }));
            var connection = page.Url;
            foreach (var (folder, type, subtype) in roots)
            {
                await page.GotoAsync(connection);
                await page.GetByRole(AriaRole.Link, new() { Name = "Browse folders" }).ClickAsync();
                var picker = page.GetByRole(AriaRole.Dialog, new() { Name = "Browse folders", Exact = true });
                await picker.GetByRole(AriaRole.Link, new() { Name = folder, Exact = true }).ClickAsync();
                await picker.GetByRole(AriaRole.Button, new() { Name = "Use this folder", Exact = true }).ClickAsync();
                var root = FormWith(page, "Add library path");
                await root.Locator("[name=Name]").FillAsync(folder);
                await root.Locator("[name=MediaTypeId]").SelectOptionAsync(new SelectOptionValue { Label = type });
                if (subtype is not null)
                {
                    await root.Locator("[name=MediaSubtypeId]").SelectOptionAsync(new SelectOptionValue { Label = subtype });
                }

                await SubmitAsync(page, root);
                StringAssert.Contains(await page.Locator("main table").Last.InnerTextAsync(), "/" + folder);
            }
        }

        // Manual-flow tests use a manual-only indexer; automatic-flow tests explicitly opt in to automatic searching.
        // The fake indexer and SABnzbd; finished jobs appear under the downloads folder.
        public static async Task AddUsenetAsync(IPage page, FakeServices fakes, string categories, bool searchesAutomatically = false)
        {
            await page.GotoAsync("/Admin/Acquisition");
            await FollowAsync(page, page.GetByRole(AriaRole.Link, new() { Name = "Add indexer", Exact = true }).And(page.Locator("[href*='Type=Newznab']")));
            await page.FillAsync("dialog#connection-editor form [name=Name]", "Indexer");
            await page.FillAsync("dialog#connection-editor form [name=BaseUrl]", new Uri(fakes.Address, "newznab/").ToString());
            await page.FillAsync("dialog#connection-editor form [name=ApiKey]", FakeServices.IndexerKey);
            await page.FillAsync("dialog#connection-editor form [name=Categories]", categories);
            // As Sonarr's indexer flags: a manual-flow indexer neither reads its feed nor searches automatically.
            foreach (var flag in new[] { "RSS feed", "Automatic search" })
            {
                var toggle = page.Locator("dialog#connection-editor form").GetByRole(AriaRole.Switch, new() { Name = flag, Exact = true });
                if (await toggle.IsCheckedAsync() != searchesAutomatically)
                {
                    await toggle.FocusAsync();
                    await page.Keyboard.PressAsync("Space");
                }

                Assert.AreEqual(searchesAutomatically, await toggle.IsCheckedAsync());
            }
            await SubmitAsync(page, page.Locator("dialog#connection-editor form"));
            await page.GotoAsync("/Admin/Downloads/Clients");
            await page.GetByRole(AriaRole.Button, new() { Name = "Add client", Exact = true }).ClickAsync();
            await FollowAsync(page, page.Locator("dialog#downloaders-add").GetByRole(AriaRole.Link, new() { Name = "SABnzbd", Exact = true }));
            await page.FillAsync("dialog#connection-editor form [name=Name]", "SABnzbd");
            await page.FillAsync("dialog#connection-editor form [name=BaseUrl]", new Uri(fakes.Address, "sabnzbd/").ToString());
            await page.FillAsync("dialog#connection-editor form [name=ApiKey]", FakeServices.ClientKey);
            await page.FillAsync("dialog#connection-editor form [name=LocalPath]", fakes.Downloads);
            await SubmitAsync(page, page.Locator("dialog#connection-editor form"));
        }

        // The one sign-in: base's page, name and password together. A page that asked for it leads on to where the person wanted to go.
        public static async Task SignInAsync(IPage page, string username, string password)
        {
            if (!page.Url.Contains("/sign-in", StringComparison.Ordinal)) await page.GotoAsync("/sign-in");
            await page.FillAsync("[name=user]", username);
            await page.FillAsync("[name=password]", password);
            await page.Locator("form button[type=submit]").First.ClickAsync();
            await page.WaitForURLAsync(url => !url.Contains("/sign-in", StringComparison.Ordinal));
        }

        // A second person through base: the Owner invites them as a member; at the link they choose a password, leave the second factor for later and are signed in on user.
        public static async Task InviteAsync(IPage owner, IPage user, string username, string password)
        {
            await owner.GotoAsync("/people/new");
            await owner.FillAsync("[name=name]", username);
            await owner.Locator("button[form=add-person-form]").ClickAsync();
            var link = new Uri((await owner.Locator(".link-box").InnerTextAsync()).Trim());
            await user.GotoAsync(link.PathAndQuery);
            await user.FillAsync("[name=password]", password);
            await user.Locator("form:has([name=password]) button[type=submit]").ClickAsync();
            await user.Locator("form:has([name=later]) button[type=submit]").ClickAsync();
            await user.WaitForURLAsync(url => !url.Contains("/invite/", StringComparison.Ordinal));
        }

        public static async Task SignOutAsync(IPage page)
        {
            await page.GotoAsync("/account");
            await page.Locator("main").GetByRole(AriaRole.Button, new() { Name = "Sign out", Exact = true }).ClickAsync();
            await page.WaitForURLAsync(url => url.Contains("/sign-in", StringComparison.Ordinal));
        }

        // Found in Discover and requested by its card's cover; the Owner's request is approved at once.
        public static async Task RequestAsync(IPage page, string query, string title)
        {
            await page.GotoAsync("/discover?q=" + Uri.EscapeDataString(query));
            await RequestByCoverAsync(page, title);
        }

        // Found in its catalog on Discover and requested by its card's cover. The medium is the word of its address there ("anime", "buecher").
        public static async Task RequestFromCatalogAsync(IPage page, string medium, string title)
        {
            await page.GotoAsync("/discover/" + medium + "?q=" + Uri.EscapeDataString(title));
            await RequestByCoverAsync(page, title);
        }

        // The cover of a title that is not there requests it with the defaults; the page comes back and says so. What the net finds comes after the page.
        private static async Task RequestByCoverAsync(IPage page, string title)
        {
            var key = page.Locator(".media-card", new() { HasText = title }).First.GetByRole(AriaRole.Button, new() { Name = "Request " + title, Exact = true });
            await key.ClickAsync();
            await Assertions.Expect(page.GetByText("Requested", new() { Exact = true }).First).ToBeVisibleAsync(new() { Timeout = 15000 });
        }

        // Runs a background job now, as the Owner's Run now on the Jobs page does, instead of waiting for its schedule; a pass already running is followed by
        // another. For tests whose subject is what the job does, not when it runs.
        public static async Task RunJobAsync(IPage page, string key) => await PostJobAsync(page, key, "run", null);

        // Pauses a background job, as the Owner's Pause on the Jobs page does, and waits until a pass that was running has ended: for tests whose subject the
        // job would otherwise change behind their back.
        public static async Task PauseJobAsync(IPage page, string key)
        {
            await PostJobAsync(page, key, "pause", new { isPaused = true });
            await WaitUntilAsync(async () => await JobStateAsync(page, key) == 2, "The job " + key + " did not stop", TimeSpan.FromSeconds(60));
        }

        // Waits for a condition the page or the database shows, looking again every quarter of a second until the deadline.
        public static async Task WaitUntilAsync(Func<Task<bool>> condition, string failure, TimeSpan within)
        {
            var waited = Stopwatch.StartNew();
            while (!await condition())
            {
                if (waited.Elapsed > within)
                {
                    throw new AssertFailedException(failure + " within " + within.TotalSeconds + " seconds.");
                }

                await Task.Delay(250);
            }
        }

        // The job's state as the Jobs API reports it (1 running, 2 paused).
        private static async Task<int> JobStateAsync(IPage page, string key)
        {
            var response = await page.APIRequest.GetAsync("/api/v1/admin/jobs");
            Assert.AreEqual(200, response.Status, await response.TextAsync());
            using var jobs = System.Text.Json.JsonDocument.Parse(await response.TextAsync());
            return jobs.RootElement.EnumerateArray().Single(job => job.GetProperty("key").GetString() == key).GetProperty("workerJobStateTypeId").GetInt32();
        }

        // The service API's write of the Jobs page; every read of the API hands out the request token a write needs.
        private static async Task PostJobAsync(IPage page, string key, string action, object? data)
        {
            var jobs = await page.APIRequest.GetAsync("/api/v1/admin/jobs");
            Assert.AreEqual(200, jobs.Status, await jobs.TextAsync());
            var response = await page.APIRequest.PostAsync("/api/v1/admin/jobs/" + key + "/" + action, new()
            {
                Headers = new Dictionary<string, string> { ["RequestVerificationToken"] = jobs.Headers["requestverificationtoken"] },
                DataObject = data
            });
            Assert.AreEqual(200, response.Status, key + " " + action + ": " + await response.TextAsync());
        }

        // A row of the admin list on the page (the list kit): the one whose text holds this.
        public static ILocator ListRow(IPage page, string text) => page.Locator(".list-body .list-row", new() { HasText = text });

        // The same inside one part of the page (a group of the queue).
        public static ILocator ListRow(ILocator within, string text) => within.Locator(".list-body .list-row", new() { HasText = text });

        // A target in any state (Missing, the list's default, leaves out what is already there): the All view lists every one.
        public static async Task OpenWantedAsync(IPage page, string title)
        {
            await page.GotoAsync("/Admin/Wanted?View=All");
            await FollowAsync(page, ListRow(page, title).GetByRole(AriaRole.Link, new() { Name = "Edit target" }));
        }

        // The manual search of a target, opened as the dialog over its page and waited for until every source has answered.
        public static async Task OpenSearchAsync(IPage page, string title)
        {
            await OpenWantedAsync(page, title);

            // Films open on their management page, the other types on their wanted page.
            var interactive = page.GetByRole(AriaRole.Link, new() { Name = "Interactive search", Exact = true });
            await interactive.Or(page.GetByRole(AriaRole.Link, new() { Name = "Search manually", Exact = true })).First.ClickAsync();
            await WaitForSearchAsync(page);
        }

        // The panel of the open search is idle again once every source has answered.
        public static async Task WaitForSearchAsync(IPage page) =>
            await Assertions.Expect(page.Locator("[data-search-panel][aria-busy=false]")).ToBeVisibleAsync(new() { Timeout = 120_000 });

        // The releases of one episode, searched from its row on the series page.
        public static async Task SearchEpisodeAsync(IPage page, string title, string episodeNumber)
        {
            await OpenWantedAsync(page, title);
            var row = page.Locator("tr.work-row").Filter(new() { Has = page.Locator("td[data-col=number]").GetByText(episodeNumber, new() { Exact = true }) });
            await row.GetByRole(AriaRole.Link, new() { Name = "Interactive search for this episode" }).ClickAsync();
            await WaitForSearchAsync(page);
        }

        public static async Task GrabAsync(IPage page, FakeRelease release)
        {
            await SubmitAsync(page, page.Locator("tr", new() { HasText = release.Title }).Locator("form")
                .Filter(new() { Has = page.GetByRole(AriaRole.Button, new() { Name = "In queue" }) }));
        }

        // The title page of a work once something of it can be played or read. A test of the automatic path (or a page without the Owner's rights)
        // leaves the download monitor to its own ticks.
        public static async Task<string> WaitForAvailableAsync(IPage page, string title, string action = "Play", bool asksMonitor = true)
        {
            string? details = null;
            var words = action == "Read" ? "(Read|Continue reading)" : System.Text.RegularExpressions.Regex.Escape(action);
            await WaitForDownloadMonitorAsync(page, async () =>
            {
                await page.GotoAsync("/library?q=" + Uri.EscapeDataString(title));
                var card = page.Locator("main a.media-link", new() { HasText = title });
                if (await card.CountAsync() == 0) return false;
                await card.First.ClickAsync();
                await page.WaitForURLAsync("**/title/*");

                // The primary action may name the unit it opens ("Read · Volume 1").
                if (await page.Locator("main").GetByRole(AriaRole.Link, new() { NameRegex = new System.Text.RegularExpressions.Regex("^" + words + "( · .*)?$") }).CountAsync() == 0) return false;
                details = new Uri(page.Url).PathAndQuery;
                return true;
            }, title + " did not become available", TimeSpan.FromMinutes(2), asksMonitor);
            return details!;
        }

        // Waits until the page shows what the download monitor brings (an import, a waiting or failed download). The monitor looks now, and again every
        // five seconds, instead of at its next tick (a minute, or fifteen seconds while a download runs).
        public static async Task WaitForDownloadMonitorAsync(IPage page, Func<Task<bool>> shown, string failure, TimeSpan within, bool asksMonitor = true)
        {
            if (asksMonitor) await RunJobAsync(page, "downloads");
            var asked = Stopwatch.StartNew();
            await WaitUntilAsync(async () =>
            {
                if (await shown()) return true;
                if (asksMonitor && asked.Elapsed > TimeSpan.FromSeconds(5))
                {
                    await RunJobAsync(page, "downloads");
                    asked.Restart();
                }

                return false;
            }, failure, within);
        }

        // An album of the given tracks as FLAC, a tone each; without FFmpeg only bytes for the import.
        public static async Task<string> WriteAlbumAsync(string? ffmpeg, string folder, params string[] tracks)
        {
            Directory.CreateDirectory(folder);
            for (var number = 1; number <= tracks.Length; number++)
            {
                var file = Path.Combine(folder, number.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + " - " + tracks[number - 1] + ".flac");
                if (ffmpeg is null)
                {
                    await File.WriteAllBytesAsync(file, new byte[16 * 1024]);
                    continue;
                }

                using var process = Process.Start(new ProcessStartInfo(ffmpeg, ["-v", "error", "-f", "lavfi", "-i", "sine=frequency=" + (220 * number) + ":duration=10", "-y", file])
                { RedirectStandardError = true })!;
                var errors = await process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                Assert.AreEqual(0, process.ExitCode, errors);
            }

            return folder;
        }

        // A Work from the type's metadata provider through the Works page, then requested on its details.
        public static async Task<string> ImportAndRequestAsync(IPage page, string type, string? subtype, string title, string? provider = null)
        {
            await page.GotoAsync("/Admin/Works");
            await page.GetByRole(AriaRole.Button, new() { Name = "Add title", Exact = true }).ClickAsync();
            var search = page.Locator("main form", new() { Has = page.Locator("[name=Query]") });
            await search.Locator("[name=MediaTypeId]").SelectOptionAsync(new SelectOptionValue { Label = type });
            if (subtype is not null)
            {
                await search.Locator("[name=MediaSubtypeId]").SelectOptionAsync(new SelectOptionValue { Label = subtype });
            }

            await search.Locator("[name=Query]").FillAsync(title);
            await SubmitAsync(page, search);
            var result = page.Locator("tr", new() { HasText = title });
            if (provider is not null)
            {
                result = result.Filter(new() { Has = page.Locator("input[name=Namespace][value='" + provider + "']") });
            }

            await SubmitAsync(page, result.First.Locator("form"));
            var details = "/title/" + new Uri(page.Url).Segments.Last();
            await page.GotoAsync(details);
            var main = page.Locator("main");
            var request = main.GetByRole(AriaRole.Button, new() { Name = "Request", Exact = true }).Or(main.GetByRole(AriaRole.Link, new() { Name = "Request", Exact = true }));
            await request.First.ClickAsync();
            // a book asks which edition is wanted; the ebook is chosen already
            if (type == "Book" && subtype is null) await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Request", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByText("Requested", new() { Exact = true }).First).ToBeVisibleAsync(new() { Timeout = 15000 });
            return details;
        }

        public static async Task OpenReaderAsync(IPage page, string details)
        {
            await page.GotoAsync(details);
            await page.Locator("main").GetByRole(AriaRole.Link, new() { NameRegex = new System.Text.RegularExpressions.Regex("^(Read|Continue reading)( · .*)?$") }).First.ClickAsync();
        }

        // Opens the next section and reads a little in it; the reader saves the position shortly after scrolling.
        public static async Task ReadNextSectionAsync(IPage page)
        {
            await page.Locator("[data-role=next]").First.ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("s=1"));
            await page.Locator(".reader__canvas").HoverAsync();
            await page.RunAndWaitForResponseAsync(() => page.Mouse.WheelAsync(0, 800),
                response => response.Request.Method == "PUT" && response.Ok, new() { Timeout = MediaTimeout });
        }

        // Turns to the next page; the comic reader saves it at once.
        public static async Task TurnAsync(IPage page)
        {
            await page.RunAndWaitForResponseAsync(() => page.Locator("[data-role=next]").First.ClickAsync(),
                response => response.Request.Method == "PUT" && response.Ok, new() { Timeout = MediaTimeout });
        }

        // A two-chapter EPUB 3.
        // A text PDF: one Helvetica line per entry, top to bottom, each page in its own content stream.
        public static string WritePdf(string file, params string[][] pages) => WritePdf(file, null, null, pages);

        // The pages with a coloured picture below the text of one of them.
        public static string WritePdfWithPicture(string file, int picturePage, params string[][] pages) => WritePdf(file, picturePage, null, pages);

        // The pages with a coloured picture that fills one of them, as a plate in a printed book does.
        public static string WritePdfWithPlate(string file, int platePage, params string[][] pages) => WritePdf(file, null, platePage, pages);

        // A scan: every page is one coloured picture over the whole page, a different colour each, and there is no text at all.
        public static string WriteScannedPdf(string file, int pages)
        {
            var objects = new List<string> { "<< /Type /Catalog /Pages 2 0 R >>", "" };
            var kids = new List<string>();
            for (var number = 0; number < pages; number++)
            {
                var samples = new string([.. Enumerable.Range(0, 64 * 48).SelectMany(pixel => new[] { (char)(40 + number * 70), (char)(pixel / 64 * 5), (char)(200 - number * 50) })]);
                objects.Add("<< /Type /XObject /Subtype /Image /Width 64 /Height 48 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Length " + samples.Length + " >>\nstream\n" + samples + "\nendstream");
                var image = objects.Count;
                var stream = "q 595 0 0 842 0 0 cm /Im1 Do Q\n";
                objects.Add("<< /Length " + stream.Length + " >>\nstream\n" + stream + "endstream");
                objects.Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /XObject << /Im1 " + image + " 0 R >> >> /Contents " + (objects.Count) + " 0 R >>");
                kids.Add(objects.Count + " 0 R");
            }

            objects[1] = "<< /Type /Pages /Kids [" + string.Join(' ', kids) + "] /Count " + kids.Count + " >>";
            var body = new System.Text.StringBuilder("%PDF-1.4\n");
            var offsets = new List<int>();
            for (var index = 0; index < objects.Count; index++)
            {
                offsets.Add(body.Length);
                body.Append(index + 1).Append(" 0 obj\n").Append(objects[index]).Append("\nendobj\n");
            }

            var xref = body.Length;
            body.Append("xref\n0 ").Append(objects.Count + 1).Append("\n0000000000 65535 f \n");
            foreach (var offset in offsets)
            {
                body.Append(offset.ToString("D10", System.Globalization.CultureInfo.InvariantCulture)).Append(" 00000 n \n");
            }

            body.Append("trailer\n<< /Size ").Append(objects.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
            File.WriteAllText(file, body.ToString(), System.Text.Encoding.Latin1);
            return file;
        }

        private static string WritePdf(string file, int? picturePage, int? platePage, string[][] pages)
        {
            static string Escape(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("(", "\\(", StringComparison.Ordinal).Replace(")", "\\)", StringComparison.Ordinal);
            var objects = new List<string> { "<< /Type /Catalog /Pages 2 0 R >>", "", "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>" };
            var kids = new List<string>();
            for (var number = 0; number < pages.Length; number++)
            {
                var lines = pages[number];
                var stream = string.Concat(lines.Select((line, index) => "BT /F1 11 Tf 54 " + (780 - index * 15) + " Td (" + Escape(line) + ") Tj ET\n"));
                var pictures = "";
                if (number == picturePage || number == platePage)
                {
                    // RGB samples, uncompressed: 64 by 48 drawn below the text, or a plate of 320 by 400, large enough to zoom past the screen.
                    var (wide, high) = number == platePage ? (320, 400) : (64, 48);
                    var samples = new string([.. Enumerable.Range(0, wide * high).SelectMany(pixel => new[] { (char)(pixel % wide * 255 / wide), (char)(pixel / wide * 255 / high), (char)160 })]);
                    objects.Add("<< /Type /XObject /Subtype /Image /Width " + wide + " /Height " + high + " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Length " + samples.Length + " >>\nstream\n" + samples
                        + "\nendstream");
                    pictures = " /XObject << /Im1 " + objects.Count + " 0 R >>";
                    stream += number == platePage ? "q 515 0 0 640 40 100 cm /Im1 Do Q\n" : "q 192 0 0 144 54 " + (780 - lines.Length * 15 - 160) + " cm /Im1 Do Q\n";
                }

                objects.Add("<< /Length " + stream.Length + " >>\nstream\n" + stream + "endstream");
                objects.Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >>" + pictures + " >> /Contents " + objects.Count + " 0 R >>");
                kids.Add(objects.Count + " 0 R");
            }

            objects[1] = "<< /Type /Pages /Kids [" + string.Join(' ', kids) + "] /Count " + kids.Count + " >>";
            var body = new System.Text.StringBuilder("%PDF-1.4\n");
            var offsets = new List<int>();
            for (var index = 0; index < objects.Count; index++)
            {
                offsets.Add(body.Length);
                body.Append(index + 1).Append(" 0 obj\n").Append(objects[index]).Append("\nendobj\n");
            }

            var xref = body.Length;
            body.Append("xref\n0 ").Append(objects.Count + 1).Append("\n0000000000 65535 f \n");
            foreach (var offset in offsets)
            {
                body.Append(offset.ToString("D10", System.Globalization.CultureInfo.InvariantCulture)).Append(" 00000 n \n");
            }

            body.Append("trailer\n<< /Size ").Append(objects.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
            File.WriteAllText(file, body.ToString(), System.Text.Encoding.Latin1);
            return file;
        }

        public static string WriteEpub(string file, string title, string author, string? firstChapter = null, int paragraphsPerChapter = 60)
        {
            using var archive = ZipFile.Open(file, ZipArchiveMode.Create);
            var mimetype = archive.CreateEntry("mimetype", CompressionLevel.NoCompression);
            using (var writer = new StreamWriter(mimetype.Open()))
            {
                writer.Write("application/epub+zip");
            }

            Entry(archive, "META-INF/container.xml", """<?xml version="1.0"?><container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container"><rootfiles><rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/></rootfiles></container>""");
            Entry(archive, "OEBPS/content.opf", $"""<?xml version="1.0"?><package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="id"><metadata xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:identifier id="id">e2e-book</dc:identifier><dc:title>{SecurityElement.Escape(title)}</dc:title><dc:creator>{SecurityElement.Escape(author)}</dc:creator><dc:language>en</dc:language><meta property="dcterms:modified">2026-01-01T00:00:00Z</meta></metadata><manifest><item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/><item id="one" href="one.xhtml" media-type="application/xhtml+xml"/><item id="two" href="two.xhtml" media-type="application/xhtml+xml"/></manifest><spine><itemref idref="one"/><itemref idref="two"/></spine></package>""");
            Entry(archive, "OEBPS/nav.xhtml", """<?xml version="1.0"?><html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops"><head><title>Contents</title></head><body><nav epub:type="toc"><ol><li><a href="one.xhtml">Chapter One</a></li><li><a href="two.xhtml">Chapter Two</a></li></ol></nav></body></html>""");
            // Chapters long enough to scroll through.
            var text = string.Concat(Enumerable.Range(1, paragraphsPerChapter).Select(number => "<p>Paragraph " + number + " of a long chapter, written to be read on.</p>"));
            Entry(archive, "OEBPS/one.xhtml", """<?xml version="1.0"?><html xmlns="http://www.w3.org/1999/xhtml"><head><title>Chapter One</title></head><body><h1>Chapter One</h1>""" + (firstChapter ?? text) + "</body></html>");
            Entry(archive, "OEBPS/two.xhtml", """<?xml version="1.0"?><html xmlns="http://www.w3.org/1999/xhtml"><head><title>Chapter Two</title></head><body><h1>Chapter Two</h1>""" + text + "</body></html>");
            return file;
        }

        // A comic archive of numbered pages.
        public static string WriteComic(string file, int pages, byte[][]? pictures = null)
        {
            using var archive = ZipFile.Open(file, ZipArchiveMode.Create);
            for (var number = 1; number <= pages; number++)
            {
                using var stream = archive.CreateEntry(number.ToString("000", System.Globalization.CultureInfo.InvariantCulture) + ".png").Open();
                stream.Write(pictures is { Length: > 0 } ? pictures[(number - 1) % pictures.Length] : Pixel);
            }

            return file;
        }

        private static void Entry(ZipArchive archive, string name, string content)
        {
            using var writer = new StreamWriter(archive.CreateEntry(name).Open());
            writer.Write(content);
        }

        // Plays from four seconds on and pauses after five; pausing saves the position.
        public static async Task PlayAndPauseAsync(IPage page, ILocator action)
        {
            await action.ClickAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('video')?.readyState >= 1", null, new() { Timeout = MediaTimeout });
            await page.Locator("video").EvaluateAsync("video => { video.currentTime = 4; return video.play(); }");
            await page.WaitForFunctionAsync("() => document.querySelector('video').currentTime > 5", null, new() { Timeout = MediaTimeout });
            await page.RunAndWaitForResponseAsync(() => page.Locator("video").EvaluateAsync("video => video.pause()"),
                response => response.Request.Method == "PUT" && response.Ok, new() { Timeout = MediaTimeout });
        }

        public static async Task SignOutAndInAsync(IPage page)
        {
            // every session of the browser is dropped; base's sign-in is the one sign-in
            await page.Context.ClearCookiesAsync();
            await page.GotoAsync("/sign-in");
            await page.FillAsync("[name=user]", Owner.Username);
            await page.FillAsync("[name=password]", Owner.Password);
            await page.Locator("form button[type=submit]").First.ClickAsync();
            await page.WaitForURLAsync(url => !url.Contains("/sign-in", StringComparison.Ordinal));
        }

        // Continues and reports where playback starts.
        public static async Task<double> ResumeAsync(IPage page, ILocator action)
        {
            await action.ClickAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('video')?.readyState >= 1", null, new() { Timeout = MediaTimeout });
            return await page.Locator("video").EvaluateAsync<double>("video => video.currentTime");
        }

        // A short test pattern with sound, as WebM the browser plays directly; without FFmpeg only bytes for the import.
        public static async Task<string> WriteVideoAsync(string? ffmpeg, string file, string? soundLanguage = null)
        {
            if (ffmpeg is null)
            {
                await File.WriteAllBytesAsync(file, new byte[64 * 1024]);
                return file;
            }

            using var process = Process.Start(new ProcessStartInfo(ffmpeg, ["-v", "error", "-f", "lavfi", "-i", "testsrc=size=320x180:rate=24:duration=10",
                "-f", "lavfi", "-i", "sine=frequency=440:duration=10", "-c:v", "libvpx-vp9", "-deadline", "realtime", "-cpu-used", "8", "-b:v", "200k",
                "-c:a", "libopus", .. soundLanguage is null ? Array.Empty<string>() : ["-metadata:s:a:0", "language=" + soundLanguage], "-shortest", "-y", file])
            { RedirectStandardError = true })!;
            var errors = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.AreEqual(0, process.ExitCode, errors);
            return file;
        }

        public static string? FfprobeBeside(string? ffmpeg) =>
            ffmpeg is null ? null : Path.Combine(Path.GetDirectoryName(ffmpeg)!, Path.GetFileName(ffmpeg).Replace("ffmpeg", "ffprobe", StringComparison.Ordinal));
    }

    // A library path: its folder below the connection, media type and optional subtype as the form names them.
    internal sealed record LibraryPath(string Folder, string Type, string? Subtype = null);

    // Fixture, download and library folders; disposed after the instance, which may still hold files.
    internal sealed class Folders : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("jularr-e2e-").FullName;

        public Folders(params string[] libraryFolders)
        {
            Directory.CreateDirectory(Fixtures);
            Directory.CreateDirectory(Downloads);
            foreach (var folder in libraryFolders)
            {
                Directory.CreateDirectory(Path.Combine(Library, folder));
            }
        }

        public string Fixtures => Path.Combine(_root, "fixtures");
        public string Downloads => Path.Combine(_root, "downloads");
        public string Library => Path.Combine(_root, "library");

        public void Dispose()
        {
            try
            {
                Directory.Delete(_root, true);
            }
            catch (IOException exception)
            {
                Evidence.Log("[test] " + _root + " stays: " + exception.Message);
            }
        }
    }
}
