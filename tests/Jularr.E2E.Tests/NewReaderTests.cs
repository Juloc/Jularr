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

        [TestMethod]
        [Timeout(600_000)]
        public async Task PinContentsReadAloudRightClickAndLook_DoWhatTheySay()
        {
            using var reader = await NewReader.StartAsync();
            var page = reader.Page;
            var book = reader.Reader;
            try
            {
                // A voice that only says what it was given to read.
                await page.AddInitScriptAsync("""
                    const synth = new EventTarget();
                    Object.assign(synth, { getVoices: () => [{ voiceURI: 'local:en', name: 'Fixture', lang: 'en-US', localService: true, default: true }], cancel() {}, pause() {}, resume() {},
                        speak(message) { (window.__said ??= []).push(message.text); setTimeout(() => message.onstart?.({}), 0); } });
                    Object.defineProperty(window, 'speechSynthesis', { value: synth, configurable: true });
                    Object.defineProperty(window, 'SpeechSynthesisUtterance', { value: class { constructor(text) { this.text = text; } }, configurable: true });
                    """);
                await reader.OpenAsync(reader.Book, "?s=1&f=0", "book", "ltr");

                // Pinned, the bars stay through a turn, a click in the middle and a reload.
                await page.Mouse.MoveAsync(700, 20);
                await page.Locator(".reader__tools [data-reader-pin]").ClickAsync();
                await page.Mouse.MoveAsync(700, 450);
                await page.Keyboard.PressAsync("ArrowRight");
                await Assertions.Expect(book).ToHaveAttributeAsync("data-page", "3");
                await page.Mouse.ClickAsync(720, 450);
                await page.WaitForTimeoutAsync(2500);
                await Assertions.Expect(book).ToHaveAttributeAsync("data-bars", "shown");
                await reader.OpenAsync(reader.Book, "?s=1&f=0", "book", "ltr");
                await Assertions.Expect(book).ToHaveAttributeAsync("data-bars", "shown");
                await Assertions.Expect(page.Locator(".reader__tools [data-reader-pin]")).ToHaveAttributeAsync("aria-pressed", "true");

                // Read aloud only opens the bar; the play key starts.
                await page.Locator(".reader__tools [data-speech-toggle]").ClickAsync();
                await Assertions.Expect(page.Locator("[data-speech-play]")).ToBeVisibleAsync();
                await page.WaitForTimeoutAsync(1500);
                Assert.AreEqual(0, await page.EvaluateAsync<int>("() => window.__said?.length ?? 0"), "Nothing speaks before play.");
                await page.Locator("[data-speech-play]").ClickAsync();
                await page.WaitForFunctionAsync("() => window.__said?.length > 0");
                await page.Locator("[data-speech-stop]").ClickAsync();
                await Assertions.Expect(page.Locator("[data-speech-transport]")).ToBeHiddenAsync();

                // A paragraph over many pages: the words one reads stay in sight when the contents make the book smaller, and the page is the same one when they go.
                foreach (var paging in new[] { "book", "flat" })
                {
                    await reader.OpenAsync(reader.Book, "?s=1&f=0", paging, "ltr");
                    await page.EvaluateAsync("""
                        () => { const all = [...document.querySelectorAll('.reader__content [data-b]')], long = all.find(one => one.matches('p'));
                            all.filter(one => one !== long).forEach(one => one.remove());
                            long.textContent = Array.from({ length: 4000 }, (_, at) => 'word' + at).join(' '); }
                        """);
                    await page.WaitForFunctionAsync("() => Number(document.querySelector('.reader').dataset.pageCount) > 12");
                    for (var turn = 1; turn <= 4; turn++)
                    {
                        await page.Keyboard.PressAsync("ArrowRight");
                        await Assertions.Expect(book).ToHaveAttributeAsync("data-page", N(turn * 2 + 1));
                    }

                    await page.WaitForTimeoutAsync(500);
                    var read = await FirstWordAsync(page);
                    Assert.IsTrue(read > 300, "Several pages into the one paragraph, not word " + read);
                    async Task ContentsAsync(bool open)
                    {
                        await page.Mouse.MoveAsync(700, 20);
                        await page.Locator(open ? ".reader__tools [popovertarget=reader-contents]" : "#reader-contents .over-head button").ClickAsync();
                        await Assertions.Expect(page.Locator("#reader-contents")).ToBeVisibleAsync(new() { Visible = open });
                        await page.WaitForTimeoutAsync(700);
                    }

                    await ContentsAsync(true);
                    var smaller = await FirstWordAsync(page);
                    await ContentsAsync(false);
                    Assert.AreEqual(read, await FirstWordAsync(page), paging + ": opening and closing the contents turns nothing.");
                    await ContentsAsync(true);
                    Assert.AreEqual(smaller, await FirstWordAsync(page), paging + ": opened again it is the same page.");
                    var at = await page.EvaluateAsync<int>("() => Number(document.querySelector('.reader').dataset.page)");
                    await page.Keyboard.PressAsync("ArrowRight");
                    await Assertions.Expect(book).ToHaveAttributeAsync("data-page", N(at + 2));
                    await page.WaitForTimeoutAsync(500);
                    var next = await FirstWordAsync(page);
                    Assert.IsTrue(smaller <= read && read < next, $"{paging}: word {read} stays in sight, the page runs from {smaller} to {next}.");

                    // Turned while the contents are open, that page is the place to keep.
                    await ContentsAsync(false);
                    var back = await FirstWordAsync(page);
                    Assert.IsTrue(back <= next && back >= read, $"{paging}: word {next} stays in sight, the page begins with {back}.");
                }

                // A page that begins with the second half of a word stays when the text is laid out again: the letter's box at the line before is not its place.
                await reader.OpenAsync(reader.Book, "?s=1&f=0", "flat", "ltr");
                await page.EvaluateAsync("""
                    () => { const all = [...document.querySelectorAll('.reader__content [data-b]')], long = all.find(one => one.matches('p'));
                        all.filter(one => one !== long).forEach(one => one.remove());
                        long.lang = 'en'; long.style.hyphens = 'auto';
                        long.textContent = 'incomprehensible extraordinarily unconventional responsibilities '.repeat(700); }
                    """);
                await page.WaitForFunctionAsync("() => Number(document.querySelector('.reader').dataset.pageCount) > 24");
                for (var turn = 1; turn <= 10; turn++)
                {
                    await page.Keyboard.PressAsync("ArrowRight");
                    await Assertions.Expect(book).ToHaveAttributeAsync("data-page", N(turn * 2 + 1));
                    await page.EvaluateAsync("async () => { document.querySelector('.reader__content').append(document.createTextNode('')); for (let at = 0; at < 4; at++) await new Promise(requestAnimationFrame); }");
                    Assert.AreEqual(N(turn * 2 + 1), await book.GetAttributeAsync("data-page"), "Laid out again, the page is the same.");
                }

                await reader.OpenAsync(reader.Book, "?s=1&f=0", "book", "ltr");

                // The contents stay beside the book while it is turned, and after a reload, until their X.
                var contents = page.Locator("#reader-contents");
                await page.Locator(".reader__tools [popovertarget=reader-contents]").ClickAsync();
                await Assertions.Expect(contents).ToBeVisibleAsync();
                var paper = (await page.Locator(".reader__paper").BoundingBoxAsync())!;
                var panel = (await contents.BoundingBoxAsync())!;
                Assert.IsTrue(paper.X >= panel.X + panel.Width, "The book lies beside the contents.");
                await page.Keyboard.PressAsync("ArrowRight");
                await Assertions.Expect(book).ToHaveAttributeAsync("data-page", "3");
                await Assertions.Expect(contents).ToBeVisibleAsync();
                await contents.Locator(".reader__chapter-line").Nth(2).ClickAsync();
                await ChapterAsync(page, "2");
                await Assertions.Expect(contents).ToBeVisibleAsync();
                await reader.OpenAsync(reader.Book, "?s=0&f=0", "book", "ltr");
                await Assertions.Expect(contents).ToBeVisibleAsync();
                await contents.Locator(".over-head button").ClickAsync();
                await Assertions.Expect(contents).ToBeHiddenAsync();

                // Right click on the page: read from that very place.
                await page.EvaluateAsync("() => { window.__said = []; }");
                var place = await page.EvaluateAsync<System.Text.Json.JsonElement>("""
                    () => { const line = [...document.querySelectorAll('.reader-book__print [data-print-block="3"]')][0].getBoundingClientRect(); return { x: line.x + 30, y: line.y + line.height / 2 }; }
                    """);
                var (x, y) = ((float)place.GetProperty("x").GetDouble(), (float)place.GetProperty("y").GetDouble());
                await page.Mouse.ClickAsync(x, y, new() { Button = MouseButton.Right });
                await page.Locator("button[name=reader-menu][value=read]").ClickAsync();
                await page.WaitForFunctionAsync("() => window.__said?.length > 0");
                var (said, block) = (await page.EvaluateAsync<string>("() => window.__said[0]"), await page.EvaluateAsync<string>("() => document.querySelector('.reader__content [data-b=\"3\"]').textContent"));
                StringAssert.Contains(block, said.Trim(), "Reading starts in the paragraph that was clicked.");
                await page.Locator("[data-speech-stop]").ClickAsync();

                // Marked words get their colour from the right click; the mark in the book view can be removed again.
                await page.Locator(".reader__tools [data-reader-select]").ClickAsync();
                await page.WaitForTimeoutAsync(800);
                var words = await page.EvaluateAsync<System.Text.Json.JsonElement>("""
                    () => { const text = document.querySelector('.reader__content [data-b="2"]').firstChild; const range = document.createRange(); range.setStart(text, 0); range.setEnd(text, 20);
                        getSelection().removeAllRanges(); getSelection().addRange(range); const box = range.getClientRects()[0]; return { x: box.x + 20, y: box.y + box.height / 2 }; }
                    """);
                await page.Mouse.ClickAsync((float)words.GetProperty("x").GetDouble(), (float)words.GetProperty("y").GetDouble(), new() { Button = MouseButton.Right });
                await page.Locator("button[name=reader-menu][value=colour2]").ClickAsync();
                await Assertions.Expect(page.Locator(".reader__content mark.reader__mark")).ToHaveAttributeAsync("data-color", "2");
                await page.Locator(".reader__tools [data-reader-select]").ClickAsync();
                await page.WaitForFunctionAsync("() => [...document.querySelectorAll('.reader-book__print [data-print-block=\"2\"]')].some(ink => ink.style.backgroundColor)");
                var ink = await page.EvaluateAsync<System.Text.Json.JsonElement>("""
                    () => { const line = [...document.querySelectorAll('.reader-book__print [data-print-block="2"]')].find(ink => ink.style.backgroundColor).getBoundingClientRect(); return { x: line.x + 10, y: line.y + line.height / 2 }; }
                    """);
                await page.Mouse.ClickAsync((float)ink.GetProperty("x").GetDouble(), (float)ink.GetProperty("y").GetDouble(), new() { Button = MouseButton.Right });
                await page.Locator("button[name=reader-menu][value=remove]").ClickAsync();
                await Assertions.Expect(page.Locator(".reader__content mark.reader__mark")).ToHaveCountAsync(0);

                // A bound book takes its cover colour and keeps it.
                await page.Locator(".reader__tools [popovertarget=reader-look]").ClickAsync();
                await page.Locator("label:has(> input[name=Binding][value=hard])").ClickAsync();
                await page.Locator("label:has(> input[name=Cover][value='#8c4f4a'])").ClickAsync();
                await page.WaitForFunctionAsync("() => getComputedStyle(document.querySelector('.reader-book')).getPropertyValue('--cover').trim() === '#8c4f4a'");
                await page.Locator("input[type=color][name=Colour]").FillAsync("#d8e8c8");
                await page.ReloadAsync();
                await Assertions.Expect(book).ToHaveAttributeAsync("data-paper-cover", "#8c4f4a");
                Assert.AreEqual("#d8e8c8", await book.EvaluateAsync<string>("r => r.style.getPropertyValue('--reader-paper')"));

                CollectionAssert.AreEqual(Array.Empty<string>(), reader.Problems);
            }
            catch
            {
                await Evidence.SaveAsync(page, "new-reader-keys-failed");
                throw;
            }
        }

        [TestMethod]
        [Timeout(600_000)]
        public async Task ATurn_IsNotLost_WhenThePageIsLaidOutAgainWhileTheLeafIsInTheAir()
        {
            using var reader = await NewReader.StartAsync();
            var page = reader.Page;
            var book = reader.Reader;
            try
            {
                // A font or a picture that arrives, a word that is translated: the text is laid out again at any moment after the press.
                await reader.OpenAsync(reader.Book, "?s=1&f=0", "book", "ltr");
                var expected = 1;
                foreach (var after in new[] { 0, 30, 80, 150 })
                {
                    await page.EvaluateAsync("after => document.addEventListener('keydown', () => setTimeout(() => document.querySelector('.reader__content').append(document.createTextNode('')), after), { once: true })", after);
                    await page.Keyboard.PressAsync("ArrowRight");
                    expected += 2;
                    await Assertions.Expect(book).ToHaveAttributeAsync("data-page", N(expected));
                    await page.WaitForTimeoutAsync(500);
                    Assert.AreEqual(N(expected), await book.GetAttributeAsync("data-page"), $"Laid out again {after} ms after the press, one spread on and no more.");
                }

                // A window that changes its size in the same moment, over pictures.
                await reader.OpenAsync(reader.Comic, "?p=0", "book", "ltr");
                await page.Keyboard.PressAsync("ArrowRight");
                await page.SetViewportSizeAsync(1438, 900);
                await ExpectPageAsync(page, "1", "manga, resized while turning");

                CollectionAssert.AreEqual(Array.Empty<string>(), reader.Problems);
            }
            catch
            {
                await Evidence.SaveAsync(page, "new-reader-relayout-failed");
                throw;
            }
        }

        // While another chapter comes in, two readers stand on the page for a moment.
        private static Task ChapterAsync(IPage page, string section) => page.WaitForFunctionAsync(
            "section => { const all = document.querySelectorAll('.reader'); return all.length === 1 && all[0].dataset.section === section && all[0].dataset.placed === 'true'; }", section, new() { Timeout = 20_000 });

        // The page arrived, stayed (the click after a drag would take it back) and the bars did not come.
        private static string N(int number) => number.ToString(System.Globalization.CultureInfo.InvariantCulture);

        // The first of the numbered words that begins on the page or spread one sees.
        private static Task<int> FirstWordAsync(IPage page) => page.EvaluateAsync<int>("""
            () => { const content = document.querySelector('.reader__content'), text = content.querySelector('[data-b]').firstChild, bounds = content.getBoundingClientRect(), range = document.createRange();
                for (const word of text.data.matchAll(/word(\d+)/g)) {
                    range.setStart(text, word.index); range.setEnd(text, word.index + 1);
                    if (range.getBoundingClientRect().left >= bounds.left - 1) return Number(word[1]);
                }
                return -1; }
            """);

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
