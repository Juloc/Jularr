using Microsoft.Playwright;

namespace Jularr.E2E.Tests
{
    // The reader of the new pages (/reader), used with a real mouse.
    [TestClass]
    public sealed class NewReaderTests
    {
        [TestMethod]
        [Timeout(600_000)]
        public async Task ADrag_TurnsExactlyOneSpread_AndNeverShowsTheBars()
        {
            using var reader = await NewReader.StartAsync();
            var page = reader.Page;
            try
            {
                foreach (var (paging, direction) in new[] { ("book", "ltr"), ("flat", "ltr"), ("book", "rtl"), ("flat", "rtl") })
                {
                    var label = paging + " " + direction;
                    var on = direction == "ltr" ? 1 : -1;
                    await reader.OpenAsync(reader.Book, "?s=0&f=0", paging, direction);
                    await ExpectPageAsync(page, "1", label);

                    // Released in the far third, where a click would turn back, and in the middle third, where a click would bring the bars.
                    await reader.DragAsync(.4 * on, -.4 * on);
                    await ExpectPageAsync(page, "3", label + " forward, released in the far third");
                    await reader.DragAsync(.4 * on, 0);
                    await ExpectPageAsync(page, "5", label + " forward, released in the middle");
                    await reader.DragAsync(-.4 * on, .4 * on);
                    await ExpectPageAsync(page, "3", label + " back, released in the far third");
                    await reader.DragAsync(-.4 * on, 0);
                    await ExpectPageAsync(page, "1", label + " back, released in the middle");

                    // A press that hardly moved is still a click.
                    await reader.DragAsync(0, .005);
                    await Assertions.Expect(reader.Reader).ToHaveAttributeAsync("data-bars", "shown");
                }

                // Past the last spread of a chapter the drag opens the next one, and back again, once.
                foreach (var paging in new[] { "book", "flat" })
                {
                    await reader.OpenAsync(reader.Book, "?s=0&f=1", paging, "ltr");
                    var last = await reader.Reader.GetAttributeAsync("data-page");
                    await reader.DragAsync(.4, -.4);
                    await ChapterAsync(page, "1");
                    await ExpectPageAsync(page, "1", paging + " into the next chapter");
                    Assert.AreEqual("1", await reader.Reader.GetAttributeAsync("data-section"), paging + ": one chapter, not two.");
                    await reader.DragAsync(-.4, .4);
                    await ChapterAsync(page, "0");
                    await ExpectPageAsync(page, last!, paging + " back to the end of the chapter before");
                }

                // Pictures: the cover stands alone, then two beside each other.
                foreach (var paging in new[] { "book", "flat" })
                {
                    await reader.OpenAsync(reader.Comic, "?p=0", paging, "ltr");
                    await reader.DragAsync(.4, -.4);
                    await ExpectPageAsync(page, "1", paging + " manga forward");
                    await reader.DragAsync(.4, 0);
                    await ExpectPageAsync(page, "3", paging + " manga forward again");
                    await reader.DragAsync(-.4, .4);
                    await ExpectPageAsync(page, "1", paging + " manga back");
                }

                CollectionAssert.AreEqual(Array.Empty<string>(), reader.Problems);
            }
            catch
            {
                await Evidence.SaveAsync(page, "new-reader-drag-failed");
                throw;
            }
        }

        // While another chapter comes in, two readers stand on the page for a moment.
        private static Task ChapterAsync(IPage page, string section) => page.WaitForFunctionAsync(
            "section => { const all = document.querySelectorAll('.reader'); return all.length === 1 && all[0].dataset.section === section && all[0].dataset.placed === 'true'; }", section, new() { Timeout = 20_000 });

        // The page arrived, stayed (the click after a drag would take it back) and the bars did not come.
        private static async Task ExpectPageAsync(IPage page, string number, string label)
        {
            var reader = page.Locator(".reader");
            await Assertions.Expect(reader).ToHaveAttributeAsync("data-page", number, new() { Timeout = 10_000 });
            await page.WaitForTimeoutAsync(700);
            Assert.AreEqual(number, await reader.GetAttributeAsync("data-page"), label + ": the page stays.");
            Assert.AreNotEqual("shown", await reader.GetAttributeAsync("data-bars"), label + ": no bars.");
        }
    }

    // A started Jularr with the new pages, a signed-in browser, a book of three chapters and a book of pictures.
    internal sealed class NewReader : IDisposable
    {
        private readonly Folders _folders;
        private JularrInstance _jularr = null!;
        private BrowserSession _session = null!;

        private NewReader(Folders folders) => _folders = folders;

        public IPage Page => _session.Page;
        public ILocator Reader => Page.Locator(".reader");
        public string[] Problems => [.. _session.Problems];
        public long Book { get; private set; }
        public long Comic { get; private set; }

        public static async Task<NewReader> StartAsync()
        {
            var reader = new NewReader(new Folders("Books", "Manga"));
            var library = reader._folders.Library;
            ReaderV3Tests.WriteReaderEpub(Path.Combine(library, "Books", "midnight.epub"), "The Midnight Archive", "Local fixture", 3, 60);
            Steps.WriteComic(Path.Combine(library, "Manga", "Lantern v01.cbz"), 12);
            var settings = new Dictionary<string, string> { ["Storage:LocalPaths:0"] = library };
            var dump = Path.Combine(reader._folders.Fixtures, "pg-dump.sh");
            await File.WriteAllTextAsync(dump, "#!/bin/sh\nfor a in \"$@\"; do case \"$a\" in --file=*) printf 'PGDMP' > \"${a#--file=}\";; esac; done\n");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(dump, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            settings["Backup:PgDumpPath"] = dump;
            reader._jularr = await JularrInstance.StartAsync(settings);
            reader._session = await BrowserSession.StartAsync(reader._jularr);
            var page = reader.Page;

            // The library is set up with the pages that have that form; then Jularr starts again with the new pages, as an installation switches them on.
            await Owner.SetUpAndSignInAsync(page);
            await Steps.AddLibraryAsync(page, library, new LibraryPath("Books", "Book"), new LibraryPath("Manga", "Book", "Manga"));
            reader.Book = await reader.IdentifyAsync("Scan Books", "midnight", "The Midnight Archive");
            reader.Comic = await reader.IdentifyAsync("Scan Manga", "Lantern", "The Lantern");
            settings["JULARR_NEW_PAGES"] = "all";
            await reader._jularr.RestartAsync();
            await reader._session.Context.ClearCookiesAsync();
            await page.GotoAsync("/sign-in");
            await page.FillAsync("[name=user]", Owner.Username);
            await page.FillAsync("[name=password]", Owner.Password);
            await page.Locator("form button[type=submit]").First.ClickAsync();
            await page.WaitForURLAsync(url => !url.Contains("/sign-in", StringComparison.Ordinal));
            return reader;
        }

        private async Task<long> IdentifyAsync(string scan, string file, string title)
        {
            await Page.GotoAsync("/Admin/Library");
            await Steps.SubmitAsync(Page, Steps.FormWith(Page, scan));
            var line = Page.Locator("main form").Filter(new() { Has = Page.Locator("[name=Title]") });
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (true)
            {
                await Page.GotoAsync("/Admin/Library/Unmatched");
                if (await line.CountAsync() > 0) break;
                Assert.IsTrue(DateTime.UtcNow < deadline, "The file was not scanned: " + file);
                await Task.Delay(500);
            }

            await Page.Locator("form [name=Title]").First.FillAsync(title);
            await Steps.SubmitAsync(Page, Steps.FormWith(Page, "Create work and identify").First);
            return Convert.ToInt64(await _jularr.ScalarAsync($"SELECT \"MediaAssetId\" FROM \"StoredFiles\" WHERE \"RelativePath\" ILIKE '%{file}%'"), System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>Opens a book as a device that reads this way, and waits until the page stands.</summary>
        public async Task OpenAsync(long asset, string query, string paging, string direction, int width = 1440, int height = 900)
        {
            await Page.SetViewportSizeAsync(width, height);
            await Page.Mouse.MoveAsync(width / 2, height / 2);
            await Page.EvaluateAsync("settings => localStorage.setItem('jularr.reader', settings)", $$"""{"paging":"{{paging}}","direction":"{{direction}}"}""");
            await Page.GotoAsync("/reader/" + asset + query);
            await Page.WaitForFunctionAsync("paging => { const r = document.querySelector('.reader'); return (r?.dataset.bookReady === 'true') === (paging === 'book') && (r.dataset.format === 'comic' || r.dataset.placed === 'true'); }",
                paging, new() { Timeout = 30_000 });
            await Page.WaitForTimeoutAsync(500);
        }

        /// <summary>Drags the mouse across the page: the places as shares of the page's width from its middle.</summary>
        public async Task DragAsync(double from, double to)
        {
            var box = (await Page.Locator(".reader__paper").BoundingBoxAsync())!;
            double middle = box.X + box.Width / 2, y = box.Y + box.Height / 2;
            await Page.Mouse.MoveAsync((float)(middle + from * box.Width), (float)y);
            await Page.Mouse.DownAsync();
            await Page.Mouse.MoveAsync((float)(middle + to * box.Width), (float)y + 2, new() { Steps = 8 });
            await Page.Mouse.UpAsync();
        }

        public void Dispose()
        {
            _session?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _jularr?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _folders.Dispose();
        }
    }
}
