using Microsoft.Playwright;

namespace Jularr.E2E.Tests
{
    // A Jularr with the new pages and its Owner signed in, as an installation switches them on: set up with the pages that have that form, then started again.
    internal sealed class NewPagesSession : IAsyncDisposable
    {
        private readonly Folders _folders;
        private readonly BrowserSession _browser;

        private NewPagesSession(Folders folders, JularrInstance jularr, BrowserSession browser) => (_folders, Jularr, _browser) = (folders, jularr, browser);

        public JularrInstance Jularr { get; }
        public IPage Page => _browser.Page;

        public static async Task<NewPagesSession> StartAsync(string seed)
        {
            // no provider is reached
            var settings = new Dictionary<string, string> { ["Providers:AniList"] = "http://127.0.0.1:9/", ["Providers:OpenLibrary"] = "http://127.0.0.1:9/", ["Providers:MusicBrainz"] = "http://127.0.0.1:9/" };
            var folders = new Folders("Films");
            // the new pages take a backup before they make their tables
            var dump = Path.Combine(folders.Fixtures, "pg-dump.sh");
            await File.WriteAllTextAsync(dump, "#!/bin/sh\nfor a in \"$@\"; do case \"$a\" in --file=*) printf 'PGDMP' > \"${a#--file=}\";; esac; done\n");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(dump, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            settings["Backup:PgDumpPath"] = dump;
            var jularr = await JularrInstance.StartAsync(settings);
            var browser = await BrowserSession.StartAsync(jularr);
            var page = browser.Page;
            await Owner.SetUpAndSignInAsync(page);
            await jularr.RunSqlAsync(seed);
            settings["JULARR_NEW_PAGES"] = "all";
            await jularr.RestartAsync();
            await browser.Context.ClearCookiesAsync();
            await page.GotoAsync("/sign-in");
            await page.FillAsync("[name=user]", Owner.Username);
            await page.FillAsync("[name=password]", Owner.Password);
            await page.Locator("form button[type=submit]").First.ClickAsync();
            await page.WaitForURLAsync(url => !url.Contains("/sign-in", StringComparison.Ordinal));
            return new NewPagesSession(folders, jularr, browser);
        }

        public async ValueTask DisposeAsync()
        {
            await _browser.DisposeAsync();
            await Jularr.DisposeAsync();
            _folders.Dispose();
        }
    }
}
