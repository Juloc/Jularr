using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;

namespace Jularr.Web.Tests;

public sealed class AddTitlePageTests
{
    private const string Search = "/works/add?kind=book&q=harbour";
    private const string Part = "/works/add/hits?kind=book&q=harbour";

    // a title of the library that the catalog names too
    private const string Seed = """
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "DetailedAt") VALUES (961, 3, 'Harbour Already Here', now());
        INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (961, 'openlibrary', 'OL961W');
        """;

    // the catalog of the books answers a search with two titles and knows one of them in detail; no other machine is reached
    private sealed class MadeUpBooks : IHttpMessageHandlerBuilderFilter
    {
        private int _details;

        public int Details => _details;
        public volatile bool Answers = true;

        public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => builder => { next(builder); builder.PrimaryHandler = new Handler(this); };

        private sealed class Handler(MadeUpBooks books) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                if (!books.Answers || request.RequestUri!.Host != "openlibrary.org") throw new HttpRequestException("no other machine");
                var path = request.RequestUri.AbsolutePath;
                if (path == "/works/OL962W.json") Interlocked.Increment(ref books._details);
                var json = path switch
                {
                    "/search.json" => """{"docs":[{"key":"/works/OL961W","title":"Harbour Already Here"},{"key":"/works/OL962W","title":"Harbour From Afar"}]}""",
                    "/works/OL962W.json" => """{"key":"/works/OL962W","title":"Harbour From Afar"}""",
                    "/works/OL962W/editions.json" => """{"entries":[]}""",
                    _ => null,
                };
                return Task.FromResult(json is null ? new HttpResponseMessage(HttpStatusCode.NotFound)
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
            }
        }
    }

    private static async Task<(WebApplication App, string Admin, string Member)> StartAsync(TestDatabase db, MadeUpBooks net)
    {
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        var app = await DownloadsPageTests.StartAsync(db, b => b.Services.AddSingleton<IHttpMessageHandlerBuilderFilter>(net));
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        return (app, admin, member);
    }

    private static async Task<(HttpStatusCode Status, string Body, string? Location)> PostAsync(WebApplication app, string path, string session, bool token, bool window, params (string Name, string Value)[] fields)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + session);
        request.Headers.Add("Origin", "http://localhost");
        request.Headers.Host = "localhost";
        request.Headers.Add("Accept-Language", "de");
        if (token) request.Headers.Add(RequestChecks.Header, "1");
        if (window) request.Headers.Add("X-Base-Dialog", "1");
        request.Content = new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)));
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(), response.Headers.Location?.ToString());
    }

    // the catalog is asked without a request waiting for it: the piece of the window is read until it has answered
    private static async Task<string> FoundAsync(WebApplication app, string admin)
    {
        await DownloadsPageTests.GetAsync(app, Search, admin);
        for (var i = 0; i < 100; i++)
        {
            var (_, body) = await DownloadsPageTests.GetAsync(app, Part, admin);
            if (body.Contains("Harbour From Afar", StringComparison.Ordinal)) return body;
            await Task.Delay(100);
        }

        throw new InvalidOperationException("The catalog did not answer.");
    }

    private const string AddForm = "action=\"([^\"]*&amp;hit=[0-9]+)\"";

    private static string AddDoor(string body) => WebUtility.HtmlDecode(Regex.Match(body, AddForm).Groups[1].Value);

    private static string[] Switches(string page) => [.. Regex.Matches(page, "role=\"switch\" name=\"(\\w+)\" value=\"1\"( checked)?").Select(match => match.Groups[1].Value + (match.Groups[2].Success ? " on" : " off"))];

    [Fact]
    public async Task AMemberIsRefusedAndAPostNeedsTheToken()
    {
        await using var db = await TestDatabase.CreateAsync();
        var net = new MadeUpBooks();
        var (app, admin, member) = await StartAsync(db, net);
        await using var owner = app;
        var door = AddDoor(await FoundAsync(app, admin));

        foreach (var path in (string[])["/works/add", Search, Part])
        {
            var (status, body) = await DownloadsPageTests.GetAsync(app, path, member);
            Assert.NotEqual(HttpStatusCode.OK, status);
            Assert.DoesNotContain("Harbour", body);
        }

        foreach (var (path, session, token) in new[] { (door, member, true), (door, admin, false), (Search + "&toggle=monitor", member, true), (Search + "&toggle=monitor", admin, false) })
        {
            var (status, _, _) = await PostAsync(app, path, session, token, window: false, ("do", "add"), ("active", "0"));
            Assert.NotEqual(HttpStatusCode.OK, status);
            Assert.NotEqual(HttpStatusCode.SeeOther, status);
        }

        Assert.Equal(0, net.Details);
        await app.StopAsync();
    }

    [Fact]
    public async Task ATitleIsAddedOnceAndItsRowLeadsToItAndATitleThatIsHereHasNoAddKey()
    {
        await using var db = await TestDatabase.CreateAsync();
        var net = new MadeUpBooks();
        var (app, admin, _) = await StartAsync(db, net);
        await using var owner = app;

        var found = await FoundAsync(app, admin);
        Assert.Contains("href=\"/works/961\"", found);
        Assert.Contains("Schon da", found);
        // one add key: the title that is here has none
        Assert.Single(Regex.Matches(found, AddForm));
        var door = AddDoor(found);

        var (status, body, _) = await PostAsync(app, door, admin, true, window: true, ("do", "add"));
        Assert.Equal(HttpStatusCode.OK, status);
        var id = Assert.Single(await db.ColumnAsync("SELECT \"WorkId\"::text FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'openlibrary' AND \"Value\" = 'OL962W'"));
        Assert.Contains("href=\"/works/" + id + "\"", body);
        Assert.Contains("Hinzugefügt", body);
        Assert.DoesNotMatch(AddForm, body);

        // a second press adds nothing
        var (again, _, _) = await PostAsync(app, door, admin, true, window: false, ("do", "add"));
        Assert.Equal(HttpStatusCode.SeeOther, again);
        Assert.Equal(1, net.Details);
        Assert.Equal(["1"], await db.ColumnAsync("SELECT count(*)::text FROM \"WantedItems\""));
        await app.StopAsync();
    }

    [Fact]
    public async Task TheSwitchesAreOnUntilTheyAreChangedAreKeptForTheAccountAndCountForAnAdd()
    {
        await using var db = await TestDatabase.CreateAsync();
        var net = new MadeUpBooks();
        var (app, admin, _) = await StartAsync(db, net);
        await using var owner = app;

        var (_, first) = await DownloadsPageTests.GetAsync(app, "/works/add", admin);
        Assert.Equal(["monitor on", "search on"], Switches(first));

        // the switch that is off is not in the form
        var (status, _, _) = await PostAsync(app, "/works/add?kind=book&toggle=1", admin, true, window: false, ("search", "1"));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        var (_, page) = await DownloadsPageTests.GetAsync(app, "/works/add", admin);
        Assert.Equal(["monitor off", "search on"], Switches(page));

        await PostAsync(app, AddDoor(await FoundAsync(app, admin)), admin, true, window: true, ("do", "add"));
        Assert.Equal(1, net.Details);
        Assert.Equal(["0"], await db.ColumnAsync("SELECT count(*)::text FROM \"WantedItems\""));
        await app.StopAsync();
    }

    [Fact]
    public async Task ACatalogThatDidNotAnswerIsAskedAgainByItsPress()
    {
        await using var db = await TestDatabase.CreateAsync();
        var net = new MadeUpBooks { Answers = false };
        var (app, admin, _) = await StartAsync(db, net);
        await using var owner = app;

        var again = "";
        for (var i = 0; i < 100 && again.Length == 0; i++)
        {
            var (_, body) = await DownloadsPageTests.GetAsync(app, Search, admin);
            again = WebUtility.HtmlDecode(Regex.Match(body, "href=\"([^\"]*&amp;retry=openlibrary)\"").Groups[1].Value);
            await Task.Delay(100);
        }

        net.Answers = true;
        await DownloadsPageTests.GetAsync(app, again, admin);
        Assert.Contains("Harbour From Afar", await FoundAsync(app, admin));
        await app.StopAsync();
    }

    [Fact]
    public async Task ACatalogWithoutAKeySaysSoAndLeadsToTheProviders()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, _) = await StartAsync(db, new MadeUpBooks());
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/works/add?kind=movie&q=harbour", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Matches("<a class=\"chip danger\" href=\"/admin/integrations\"", body);
        Assert.Contains("TMDB · nicht eingerichtet", WebUtility.HtmlDecode(body));
        await app.StopAsync();
    }
}
