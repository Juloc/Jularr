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
        // the sign of the installed app has the colour the person chose, also on an iPhone, which asks for base's address
        var plainSign = (await browser.GetAsync("/apple-touch-icon.png")).Body;
        using (var named = await signedIn.PostBaseAsync("/settings/name", ("name", "Olivia"), ("accent", "#2e7d32"), ("accent_custom", "#888888"), ("accent_custom_was", "#888888")))
            Assert.True(named.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.SeeOther, named.StatusCode + " " + await named.Content.ReadAsStringAsync());
        Assert.Contains("/pwa/icons/192/2e7d32.png", (await signedIn.GetAsync("/manifest.webmanifest")).Body);
        Assert.NotEqual(plainSign, (await signedIn.GetAsync("/apple-touch-icon.png")).Body);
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
    public async Task AnAreaThatIsOffIsNotReachableAndItsMenuPlaceLeadsToTheOldPage()
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync("calendar");
        var browser = await program.SignedInAsync("olivia", Install.OwnerPassword);

        var calendar = await browser.GetAsync("/calendar");
        Assert.Equal(HttpStatusCode.OK, calendar.Status);
        Assert.Contains("href=\"/account\"", calendar.Body);
        Assert.Contains("href=\"/Favorites\"", calendar.Body);
        Assert.DoesNotContain("href=\"/favorites\"", calendar.Body);
        // the administration is a menu of its own, on base's own page of the people too
        var people = await browser.GetAsync("/people");
        Assert.Contains("href=\"/Admin/Works\"", people.Body);
        Assert.DoesNotContain("href=\"/works\"", people.Body);

        // the old page where one has the address, nothing otherwise
        foreach (var (path, old) in new[] { ("/favorites", "/build/assets/"), ("/library", "/build/assets/"), ("/admin/ai", "/build/assets/"), ("/requests", "/build/assets/") })
        {
            var page = await browser.GetAsync(path);
            Assert.True(page.Status == HttpStatusCode.OK && page.Body.Contains(old, StringComparison.Ordinal), $"{path}: {(int)page.Status}");
        }

        foreach (var path in new[] { "/works", "/works/matches", "/downloads", "/activity", "/admin/setup/start", "/play/1" })
        {
            Assert.True((await browser.GetAsync(path)).Status == HttpStatusCode.NotFound, path);
        }

        // a link to a title or a work leads on to the old page of the same thing
        foreach (var (path, old) in new[] { ("/title/1", "/Details/1"), ("/works/1", "/Admin/Works/1") })
        {
            using var led = await browser.SendAsync(HttpMethod.Get, path);
            Assert.Equal((HttpStatusCode.Found, old), (led.StatusCode, led.Headers.Location?.ToString()));
        }

        using var post = await browser.PostBaseAsync("/favorites/heart/1", ("liked", "true"));
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        // base's own pages are there whatever the areas
        foreach (var path in new[] { "/account", "/people", "/settings/appearance" }) Assert.True((await browser.GetAsync(path)).Status == HttpStatusCode.OK, path);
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
