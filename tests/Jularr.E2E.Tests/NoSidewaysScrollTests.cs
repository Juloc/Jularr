using Microsoft.Playwright;

namespace Jularr.E2E.Tests
{
    // On a phone no page is wider than the screen: the page does not scroll sideways, and nothing reaches past the screen's edge except inside a wrapper
    // that scrolls or clips it (a wide table). The shell's own clip (.app-main) does not count, so what it would hide still fails here.
    [TestClass]
    public sealed class NoSidewaysScrollTests
    {
        private const string LongName = "Hello.I.am.a.Witch.and.my.Crush.Wants.me.to.Make.a.Love.Potion.S01E06.1080p.CR.WEB-DL.JPN.AAC2.0.H.264.MSubs-ToonsHub";

        private static readonly string[] Pages =
        [
            "/", "/Discover/Feed", "/Library", "/Calendar", "/Collections", "/Favorites", "/Requests", "/Settings", "/Statistics", "/Notifications",
            "/Details/9801", "/Details/9802",
            "/Admin/Dashboard", "/Admin/Works", "/Admin/Works?view=Table", "/Admin/Works?view=Overview", "/Admin/Works/9801", "/Admin/Works/9802",
            "/Admin/Works/Matches", "/Admin/Wanted", "/Admin/Queue", "/Admin/Queue/History", "/Admin/Queue/Blocked", "/Admin/Import", "/Admin/Downloads",
            "/Admin/Downloads/Speed", "/Admin/DownloadStorage", "/Admin/Search", "/Admin/Storage", "/Admin/Library", "/Admin/Acquisition",
            "/Admin/Acquisition/Profiles", "/Admin/Acquisition/Sources", "/Admin/Acquisition/Takeover", "/Admin/Providers", "/Admin/Catalog",
            "/Admin/Requests", "/Admin/Requests/Users", "/Admin/Accounts", "/Admin/Instance", "/Admin/Instance/Modules", "/Admin/Instance/MediaTypes",
            "/Admin/Instance/Naming", "/Admin/Instance/Languages", "/Admin/Instance/Speech", "/Admin/Transcoding", "/Admin/Rules", "/Admin/Ai",
            "/Admin/Backup", "/Admin/Jobs", "/Admin/Jobs/Tasks", "/Admin/Logs", "/Admin/Performance", "/Admin/Localization", "/Admin/System"
        ];

        // The page's width (first), then the outermost elements that reach past the screen's edge without a wrapper inside the shell that scrolls or clips them.
        private const string Wide = """
            () => {
                const limit = document.documentElement.clientWidth + 1, found = [];
                const held = element => {
                    for (let parent = element.parentElement; parent && !parent.matches('.app-main, body'); parent = parent.parentElement) {
                        const box = parent.getBoundingClientRect();
                        if (getComputedStyle(parent).overflowX !== 'visible' && box.left >= -1 && box.right <= limit) return true;
                    }
                    return false;
                };
                for (const element of document.body.querySelectorAll('*')) {
                    const box = element.getBoundingClientRect();
                    if (box.width === 0 || box.height === 0 || (box.right <= limit && box.left >= -1)) continue;
                    if (element.closest('dialog:not([open]), [hidden], .app-sidebar') || found.some(outer => outer.contains(element)) || held(element)) continue;
                    found.push(element);
                }
                const names = found.slice(0, 4).map(element => `${element.tagName.toLowerCase()}.${[...element.classList].join('.')} (${Math.round(element.getBoundingClientRect().left)}..${Math.round(element.getBoundingClientRect().right)})`);
                return [String(document.documentElement.scrollWidth), ...names];
            }
            """;

        [TestMethod]
        [Timeout(600_000)]
        public async Task Pages_OnAPhone_AreNoWiderThanTheScreen()
        {
            await using var jularr = await JularrInstance.StartAsync();
            await jularr.RunSqlAsync("""UPDATE "Providers" SET "IsEnabled" = FALSE WHERE "ProtectedSecret" IS NULL;""");
            await using var browser = await BrowserSession.StartAsync(jularr);
            var page = browser.Page;
            try
            {
                await Owner.SetUpAndSignInAsync(page);
                // What makes a page wide: a title, a release and a file name of one long word, in a film and a series.
                await jularr.RunSqlAsync($$"""
                    UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Acquisition', 'Requests');
                    INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear", "Overview") VALUES
                        (9801, 1, '{{LongName}}', 2020, '{{LongName}}'), (9802, 2, 'A Series With A Rather Long Name', 2021, 'An ordinary overview.');
                    INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (9801, 9801);
                    INSERT INTO "AcquisitionReleases" ("Id", "WantedItemId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId")
                    VALUES (9801, 9801, 'long-release', '{{LongName}}', 4);
                    """);
                await jularr.SeedLibraryFilesAsync();
                await jularr.RunSqlAsync($$"""UPDATE "StoredFiles" SET "RelativePath" = '{{LongName}}/{{LongName}}.mkv' WHERE "MediaAssetId" = 9801;""");

                var problems = new List<string>();
                foreach (var (width, height) in new[] { (375, 812), (820, 1180) })
                {
                    await page.SetViewportSizeAsync(width, height);
                    // Every column of the works list shown: the widest the table gets.
                    await page.EvaluateAsync("() => localStorage.setItem('jularr.work.columns.works', JSON.stringify({ hidden: [] }))");
                    foreach (var path in Pages)
                    {
                        var response = await page.GotoAsync(path);
                        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
                        if (response is not { Ok: true })
                        {
                            problems.Add($"{width} {path}: answered {response?.Status}");
                            continue;
                        }

                        var result = await page.EvaluateAsync<string[]>(Wide);
                        if (int.Parse(result[0], System.Globalization.CultureInfo.InvariantCulture) > width || result.Length > 1)
                        {
                            problems.Add($"{width} {path}: {result[0]}px, {string.Join(", ", result.Skip(1))}");
                            await Evidence.SaveAsync(page, $"wide-{width}{path.Replace('/', '-').Replace('?', '-').Replace('=', '-')}");
                        }
                    }
                }

                CollectionAssert.AreEqual(Array.Empty<string>(), problems.ToArray(), "Wider than the screen:\n" + string.Join("\n", problems));
            }
            catch (Exception exception) when (exception is not AssertInconclusiveException)
            {
                await Evidence.SaveAsync(page, "failure-no-sideways-scroll");
                throw;
            }
        }
    }
}
