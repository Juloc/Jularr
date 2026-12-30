using System.Net;
using Microsoft.AspNetCore.TestHost;
using Base.Accounts;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

/// <summary>With both sides in one program: one owner per address, the old pages' headers stay theirs, one list of trusted proxies, and an area that is off is not reachable.</summary>
public sealed class OneProgramAddressTests
{
    private static readonly string[] Volatile = ["Date", "Set-Cookie", "Content-Length", "Server-Timing", "Transfer-Encoding", "RequestVerificationToken"];

    private static async Task<List<string>> HeadersAsync(Running program, string path, params (string Name, string Value)[] headers)
    {
        using var response = await program.Browser().SendAsync(HttpMethod.Get, path, null, [("Accept", "text/html"), ("Accept-Encoding", "br"), .. headers]);
        return [.. response.Headers.Concat(response.Content.Headers).Where(header => !Volatile.Contains(header.Key))
            .Select(header => header.Key + ": " + string.Join(", ", header.Value)).Order(StringComparer.Ordinal), "status " + (int)response.StatusCode];
    }

    [Fact]
    public async Task TheOldPagesAndFilesAnswerWithTheSameHeadersOnAndOff()
    {
        await using var install = await Install.ExistingAsync();
        string[] paths = ["/Account/Error", "/Error/404", "/manifest.webmanifest", "/service-worker.js", "/health/ready", "/health/live", "/no-such-page", "/api/v1/auth", "/pwa/version"];
        var off = new Dictionary<string, List<string>>();
        await using (var program = await install.StartAsync(null))
        {
            foreach (var path in paths) off[path] = await HeadersAsync(program, path);
        }

        await using var on = await install.StartAsync("all");
        foreach (var path in paths)
        {
            var now = await HeadersAsync(on, path);
            Assert.True(off[path].SequenceEqual(now), $"{path}\n  off: {string.Join(" | ", off[path])}\n  on:  {string.Join(" | ", now)}");
        }

        Assert.DoesNotContain(off["/Error/404"], header => header.StartsWith("Content-Security-Policy", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EverySharedAddressHasOneOwner()
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync("all");
        var browser = program.Browser();

        var manifest = await browser.GetAsync("/manifest.webmanifest");
        Assert.Contains("\"start_url\":\"/\"", manifest.Body.Replace(" ", ""));
        Assert.Contains("maskable", manifest.Body);
        Assert.DoesNotContain("base_symbol", manifest.Body);
        foreach (var path in new[] { "/service-worker.js", "/sw.js", "/health/live", "/health/ready", "/api/health", "/api/about", "/icon.svg", "/apple-touch-icon.png", "/game-frame", "/game-frame.js" })
        {
            Assert.True((await browser.GetAsync(path)).Status == HttpStatusCode.OK, path);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/robots.txt")).Status);
        // the covers are the old host's, which takes base's sign-in
        var signedIn = await program.SignedInAsync("olivia", Install.OwnerPassword);
        using (var cover = await signedIn.SendAsync(HttpMethod.Get, "/api/v1/covers/999999/none")) Assert.Equal(HttpStatusCode.NotFound, cover.StatusCode);

        // the emulator's files are the old host's static files, readable by the frame without an origin
        var emulator = Path.Combine(Install.Frontend(), "wwwroot", "emulator", "data", "loader.js");
        if (File.Exists(emulator))
        {
            using var file = await browser.SendAsync(HttpMethod.Get, "/emulator/data/loader.js");
            Assert.Equal(HttpStatusCode.OK, file.StatusCode);
            Assert.Equal("*", file.Headers.GetValues("Access-Control-Allow-Origin").Single());
            Assert.Equal("cross-origin", file.Headers.GetValues("Cross-Origin-Resource-Policy").Single());
            Assert.False(file.Headers.Contains("Content-Security-Policy"), "a static file, not one of base's answers");
        }
    }

    [Fact]
    public async Task BasesPagesHaveBasesHeadersAndAreNotCompressedOverHttps()
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync("all");
        var browser = await program.SignedInAsync("olivia", Install.OwnerPassword);

        async Task<HttpResponseMessage> HttpsAsync(string path)
        {
            var client = program.App.GetTestServer().CreateClient();
            client.BaseAddress = new Uri("https://localhost");
            var session = await program.App.Services.GetRequiredService<SessionStore>().CreateAsync(await install.PersonAsync(install.Owner), "192.0.2.7", "test");
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("Cookie", Base.Service.Cookies.SessionName(new Base.Service.AppId(JularrWebHost.AppIdValue), true) + "=" + session);
            request.Headers.Add("Accept-Encoding", "br, gzip");
            request.Headers.Add("Accept", "text/html");
            return await client.SendAsync(request);
        }

        using (var page = await HttpsAsync("/account"))
        {
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.Empty(page.Content.Headers.ContentEncoding);
            Assert.True(page.Headers.Contains("Content-Security-Policy"));
        }

        using (var old = await HttpsAsync("/manifest.webmanifest")) Assert.NotEmpty(old.Content.Headers.ContentEncoding);
        using var plain = await browser.SendAsync(HttpMethod.Get, "/account", null, ("Accept", "text/html"));
        Assert.True(plain.Headers.Contains("Content-Security-Policy"));
    }

    // base on its own believes this machine; in the one program it believes only what Jularr's list allows, which is empty here
    [Fact]
    public async Task ForwardedHeadersFromAnAddressJularrDoesNotTrustReachNeitherSide()
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync("all", settings: new Dictionary<string, string> { ["BASE_PROXY_TRUSTED"] = "192.0.2.7" });
        var forwarded = new (string, string)[] { ("X-Forwarded-Proto", "https"), ("X-Forwarded-For", "198.51.100.9"), ("X-Forwarded-Host", "example.com") };

        using var response = await program.Browser().SendAsync(HttpMethod.Get, "/sign-in", null, [("Accept", "text/html"), .. forwarded]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Strict-Transport-Security"), "base took the request for https");
    }

    [Fact]
    public async Task WithTheNewAdministrationOffTheUserPagesAreThereAndTheMenuLeadsToTheOldAdministration()
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync("calendar");
        var browser = await program.SignedInAsync("olivia", Install.OwnerPassword);

        var calendar = await browser.GetAsync("/calendar");
        Assert.Equal(HttpStatusCode.OK, calendar.Status);
        Assert.Contains("href=\"/favorites", calendar.Body);
        Assert.DoesNotContain("href=\"/Favorites", calendar.Body);
        // the administration is a menu of its own, on base's own page of the people too
        var people = await browser.GetAsync("/people");
        Assert.Contains("href=\"/Admin/Works\"", people.Body);
        Assert.DoesNotContain("href=\"/works\"", people.Body);

        foreach (var path in new[] { "/discover", "/library", "/favorites", "/requests", "/statistics", "/account", "/settings/appearance" })
        {
            Assert.True((await browser.GetAsync(path)).Status == HttpStatusCode.OK, path);
        }

        foreach (var path in new[] { "/works", "/works/matches", "/downloads", "/activity", "/admin/setup/start" })
        {
            Assert.True((await browser.GetAsync(path)).Status == HttpStatusCode.NotFound, path);
        }

        using var led = await browser.SendAsync(HttpMethod.Get, "/works/1");
        Assert.Equal((HttpStatusCode.Found, "/Admin/Works/1"), (led.StatusCode, led.Headers.Location?.ToString()));
    }

    // an old address answers with a redirect a browser asks again; what a handler reads stays on the old page
    [Fact]
    public async Task OldAddressesOfTheUserPagesLeadOnForAReadAlone()
    {
        await using var install = await Install.ExistingAsync();
        await install.Db.ExecAsync("""
            insert into "Works" ("Id", "MediaTypeId", "CanonicalTitle") values (501, 1, 'Made-up Film');
            insert into "WorkEditions" ("Id", "WorkId") values (501, 501);
            insert into "WorkVersions" ("Id", "WorkId", "WorkEditionId") values (501, 501, 501);
            insert into "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") values (501, 501, 501, 1);
            update "InstanceModules" set "IsEnabled" = true where "Key" in ('Devices', 'Library', 'Requests', 'Calendar', 'Statistics', 'Notifications', 'Playback', 'Emulation');
            """);
        await using var program = await install.StartAsync(null);
        var visitor = program.Browser();
        using (var led = await visitor.SendAsync(HttpMethod.Get, "/Library?type=anime"))
        {
            Assert.Equal((HttpStatusCode.MovedPermanently, "/library/anime"), (led.StatusCode, led.Headers.Location?.ToString()));
            Assert.True(led.Headers.CacheControl?.NoCache);
        }

        var browser = await program.SignedInAsync("olivia", Install.OwnerPassword);
        Assert.Equal("/watch/501", (await browser.GetAsync("/Player/501")).Location);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/Player/999999")).Status);
        // a visitor signs in on the way and comes back: to the address asked for, which then leads to the new one, in any spelling
        foreach (var asked in new[] { "/Player/501", "/player/501" })
        {
            var turned = await program.Browser().GetAsync(asked);
            Assert.StartsWith("/sign-in?next=", turned.Location);
            var next = Uri.UnescapeDataString(turned.Location!["/sign-in?next=".Length..]);
            Assert.Equal(asked, next);
            var coming = program.Browser();
            using var signedIn = await coming.PostBaseAsync("/sign-in", ("user", "olivia"), ("password", Install.OwnerPassword), ("next", next));
            Assert.Equal(asked, signedIn.Headers.Location?.OriginalString);
            Assert.Equal("/watch/501", (await coming.GetAsync(asked)).Location);
        }
        // what the new player reads while casting, and a file of the big player: an audiobook or a film stays on its address
        var (queued, _, queue) = await browser.GetAsync("/watch/501/queue?count=1");
        Assert.Equal(HttpStatusCode.OK, queued);
        Assert.Contains("\"assetId\":501", queue);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/listen?file=501")).Status);
        Assert.NotEqual(HttpStatusCode.OK, (await visitor.GetAsync("/watch/501/queue")).Status);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/Devices/Link")).Status);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/Account/Sessions")).Status);
        // no redirect goes round in circles: every new address of the table answers itself
        foreach (var old in new[] { "/", "/Library", "/Requests", "/Favorites", "/Calendar", "/Statistics", "/Settings", "/Notifications", "/Companion", "/Devices/Pair", "/Account/Logout", "/Games/Files" })
        {
            var led = (await browser.GetAsync(old)).Location!;
            var there = await browser.GetAsync(led);
            Assert.True(there.Status == HttpStatusCode.OK, $"{old} -> {led}: {(int)there.Status} {there.Location}");
        }
    }

    [Fact]
    public async Task TheOldAdminMenuLeadsTheOwnerAloneToTheNewAdministration()
    {
        await using var install = await Install.ExistingAsync();
        await install.Db.ExecAsync($"update \"Accounts\" set \"AccountRoleTypeId\" = 3 where \"Id\" = {install.Member}");
        const string link = "href=\"/admin\"";
        await using (var program = await install.StartAsync("admin"))
        {
            var owner = await program.SignedInAsync("olivia", Install.OwnerPassword);
            Assert.Contains(link, (await owner.GetAsync("/Admin/Works")).Body);
            var manager = await program.SignedInAsync("ulrich", Install.MemberPassword);
            var works = await manager.GetAsync("/Admin/Works");
            Assert.Equal(HttpStatusCode.OK, works.Status);
            Assert.DoesNotContain(link, works.Body);
            Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/admin")).Status);
        }

        // without the new administration there is no way to it
        await using var other = await install.StartAsync("calendar");
        var again = await other.SignedInAsync("olivia", Install.OwnerPassword);
        Assert.DoesNotContain(link, (await again.GetAsync("/Admin/Works")).Body);
    }
}
