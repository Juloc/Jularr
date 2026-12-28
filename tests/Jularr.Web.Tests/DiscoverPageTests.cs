using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;

namespace Jularr.Web.Tests;

public sealed class DiscoverPageTests
{
    // the film catalog kept whole with three made-up trending films, the first two with a backdrop
    private const string Trending = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('DiscoverCache', 'LocalDiscovery');
        UPDATE "ExternalWorkSyncs" SET "CompletedAt" = now() WHERE "Namespace" = 'tmdb_movie';
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "CatalogNamespace", "TrendingRank", "ImageUrl", "BackdropUrl") VALUES
            (901, 1, 'A Trending Film', 'tmdb_movie', 1, 'https://images.example.com/901.jpg', 'https://images.example.com/901-wide.jpg'),
            (902, 1, 'Another Trending Film', 'tmdb_movie', 2, 'https://images.example.com/902.jpg', 'https://images.example.com/902-wide.jpg'),
            (903, 1, 'A Plain Trending Film', 'tmdb_movie', 3, 'https://images.example.com/903.jpg', NULL);
        UPDATE "Works" SET "Overview" = 'A film about a trend. (Source: Made Up)' WHERE "Id" = 901;
        INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (901, 'tmdb_movie', '901'), (902, 'tmdb_movie', '902'), (903, 'tmdb_movie', '903');
        """;

    private static async Task<(WebApplication App, string Member)> StartAsync(TestDatabase db, params string[] seeds)
    {
        await JularrSchema.InstallAsync(db);
        var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        foreach (var seed in seeds) await db.ExecAsync(seed);
        return (app, member);
    }

    [Fact]
    public async Task StoredTrendingTitlesShowAsBannerTopTenAndTrendRow()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db, Trending);
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/discover", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("hero-carousel", body);
        Assert.Contains("Top 10 heute", body);
        Assert.Contains("class=\"media-rank\"", body);
        Assert.Contains("Im Trend", body);
        Assert.Contains("A Plain Trending Film", body);
        Assert.Contains("/api/v1/covers/external?", body);
        Assert.DoesNotContain("src=\"https://images.example.com", body);

        // the banner tells the story and has the key that fits: these films are not here, so they can be requested
        var banner = body[body.IndexOf("hero-carousel", StringComparison.Ordinal)..body.IndexOf("Top 10 heute", StringComparison.Ordinal)];
        Assert.Contains("A film about a trend.", banner);
        Assert.Contains("Anfragen", banner);
        Assert.Contains("Details", banner);

        var (listStatus, list) = await DownloadsPageTests.GetAsync(app, "/discover?view=liste", member);
        Assert.Equal(HttpStatusCode.OK, listStatus);
        Assert.Contains("class=\"media-items\"", list);
        Assert.DoesNotContain("class=\"media-list\"", list);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheFirstBannerIsNamedInTheHeadOfTheAnswerSoTheBrowserFetchesItFirst()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db, Trending);
        await using var owner = app;

        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/discover");
        request.Headers.Add("Cookie", Base.Service.Cookies.SessionName(new Base.Service.AppId(JularrWebHost.AppIdValue), false) + "=" + member);
        using var response = await client.SendAsync(request);
        // the address in the head is the one of the first picture of the banner (which title leads changes): another one would be fetched twice
        var link = Assert.Single(response.Headers.GetValues("Link"));
        Assert.EndsWith("-wide.jpg&w=1280>; rel=preload; as=image; fetchpriority=high", link);
        var body = await response.Content.ReadAsStringAsync();
        var banner = body[body.IndexOf("class=\"media-bg\"", StringComparison.Ordinal)..];
        Assert.StartsWith(link[1..link.IndexOf('>')], WebUtility.HtmlDecode(banner[(banner.IndexOf("src=\"", StringComparison.Ordinal) + 5)..]));
        await app.StopAsync();
    }

    // the catalog of the books answers with two titles, one of them stored already; no other machine is reached
    private sealed class MadeUpBooks : IHttpMessageHandlerBuilderFilter
    {
        public bool Answers = true;

        public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => builder => { next(builder); builder.PrimaryHandler = new Handler(this); };

        private sealed class Handler(MadeUpBooks books) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                books.Answers && request.RequestUri!.Host == "openlibrary.org"
                    ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"docs":[{"key":"/works/OL921W","title":"Harbour Stored"},{"key":"/works/OL922W","title":"Harbour From Afar"}]}""", System.Text.Encoding.UTF8, "application/json"),
                    })
                    : throw new HttpRequestException("no other machine");
        }
    }

    [Fact]
    public async Task ASearchShowsTheOwnTitlesFirstAndTheNetsAnswersInAPartOfTheirOwn()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        var net = new MadeUpBooks();
        await using var app = await DownloadsPageTests.StartAsync(db, b => b.Services.AddSingleton<IHttpMessageHandlerBuilderFilter>(net));
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        await db.ExecAsync("""
            UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('DiscoverCache', 'LocalDiscovery');
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "CatalogNamespace", "ImageUrl", "Popularity") VALUES
                (920, 3, 'Harbour Of My Own', 'openlibrary', 'https://images.example.com/920.jpg', 1), (921, 3, 'Harbour Stored', 'openlibrary', 'https://images.example.com/921.jpg', 9);
            INSERT INTO "ExternalWorkFeeds" ("Id", "Key", "Namespace", "MediaTypeId", "DiscoverFeedTypeId", "Page", "RefreshedAt") VALUES (1, 'books', 'openlibrary', 3, 1, 1, now());
            INSERT INTO "ExternalWorkFeedItems" ("FeedId", "Position", "WorkId") VALUES (1, 1, 921);
            INSERT INTO "WorkTitles" ("WorkId", "Title", "IsManual") VALUES (920, 'Harbour Of My Own', TRUE);
            INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (920, 'openlibrary', 'OL920W'), (921, 'openlibrary', 'OL921W');
            INSERT INTO "WorkEditions" ("WorkId") VALUES (920);
            INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT 920, 920, "Id" FROM "WorkEditions";
            INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (920, 920, 920, 1);
            INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") VALUES ('Made-Up Mount', 3, '/srv/made-up', FALSE);
            INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") SELECT 1, 'Made-Up Books', 3, "Id", 'books' FROM "StorageMounts";
            INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") VALUES (1, '920.epub', 100, now(), now(), 920);
            """);

        // the page asks no other machine and says where to go on
        var (status, page) = await DownloadsPageTests.GetAsync(app, "/discover/buecher?q=harbour", member);
        Assert.Equal(HttpStatusCode.OK, status);
        int At(string text) => page.IndexOf(text, StringComparison.Ordinal);
        int[] places = [At("In deiner Bibliothek"), At("Harbour Of My Own"), At("Aus dem Netz"), At("Harbour Stored")];
        Assert.DoesNotContain(-1, places);
        Assert.Equal(places.Order(), places);
        Assert.Contains("data-part=\"/discover-online?kind=buecher&amp;q=harbour\"", page);
        Assert.DoesNotContain("Harbour From Afar", page);

        // the part brings only what the page does not show; without script it is written with the page
        var (_, part) = await DownloadsPageTests.GetAsync(app, "/discover-online?kind=buecher&q=harbour", member);
        Assert.Contains("Harbour From Afar", part);
        Assert.DoesNotContain("Harbour Stored", part);
        Assert.DoesNotContain("Harbour Of My Own", part);
        Assert.Contains("Harbour From Afar", (await DownloadsPageTests.GetAsync(app, "/discover/buecher?q=harbour&net=1", member)).Body);

        // no answer is told as such, never as "no matches"
        net.Answers = false;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await DownloadsPageTests.GetAsync(app, "/discover-online?kind=buecher&q=other", member)).Status);
        await app.StopAsync();
    }

    [Fact]
    public async Task AFinishedTitleBringsARowOfWhatGoesWithIt()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db, Trending, """
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "CatalogNamespace", "ImageUrl") SELECT id, 1, 'Goes With It ' || id, 'tmdb_movie', 'https://images.example.com/a.jpg' FROM generate_series(931, 934) AS id;
            INSERT INTO "ProfileTasteSeeds" ("ProfileId", "Place", "ScopeSlug", "WorkId", "WorkIds") SELECT "Id", 1, 'movies', 901, ARRAY[932, 931, 933, 934] FROM "Profiles";
            """);
        await using var owner = app;

        foreach (var path in (string[])["/discover", "/discover/filme"])
        {
            var (_, body) = await DownloadsPageTests.GetAsync(app, path, member);
            var text = WebUtility.HtmlDecode(body);
            var at = text.IndexOf("Weil du „A Trending Film“ gesehen hast", StringComparison.Ordinal);
            Assert.True(at > 0, path);
            Assert.Contains("href=\"/title/901?tab=", text[at..]);
            Assert.True(text.IndexOf("Goes With It 932", at, StringComparison.Ordinal) < text.IndexOf("Goes With It 931", at, StringComparison.Ordinal));
        }
        Assert.DoesNotContain("Weil du", WebUtility.HtmlDecode((await DownloadsPageTests.GetAsync(app, "/discover/serien", member)).Body));
        await app.StopAsync();
    }

    [Fact]
    public async Task AMediumShowsOnlyItsTitles()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db, LibraryPageTests.Seed, Trending);
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/discover/filme", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("A Made-Up Film", body);
        Assert.Contains("A Trending Film", body);
        Assert.DoesNotContain("A Made-Up Series", body);
        var (unknown, _) = await DownloadsPageTests.GetAsync(app, "/discover/nothing", member);
        Assert.Equal(HttpStatusCode.NotFound, unknown);
        await app.StopAsync();
    }

    [Fact]
    public async Task WithNothingStoredThePageSaysTheListsAreBeingFetched()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/discover", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Noch nichts zu zeigen", body);
        Assert.DoesNotContain("hero-carousel", body);
        await app.StopAsync();
    }

    [Fact]
    public async Task AnimeShowsItsTopTenFromTheKeptTrendingList()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db, """
            INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "CatalogNamespace") VALUES (951, 2, 1, 'A Kept Anime', 'anilist');
            INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (951, 'anilist', '951');
            INSERT INTO "ExternalWorkFeeds" ("Key", "Namespace", "MediaTypeId", "MediaSubtypeId", "DiscoverFeedTypeId", "Page", "RefreshedAt") VALUES ('kept-anime', 'anilist', 2, 1, 1, 1, now() - interval '30 days');
            INSERT INTO "ExternalWorkFeedItems" ("FeedId", "Position", "WorkId") SELECT "Id", 1, 951 FROM "ExternalWorkFeeds" WHERE "Key" = 'kept-anime';
            """);
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/discover/anime", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Top 10 heute", body);
        Assert.Contains("A Kept Anime", body);
        await app.StopAsync();
    }

    [Fact]
    public async Task AListShowsItsStoredTitlesAsAGrid()
    {
        await using var db = await TestDatabase.CreateAsync();
        // one of the trending films is new
        var (app, member) = await StartAsync(db, Trending, "UPDATE \"Works\" SET \"ReleasedOn\" = current_date - 7 WHERE \"Id\" = 902");
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/discover/filme?list=neu", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("class=\"media-wrap\"", body);
        Assert.Contains("Another Trending Film", body);
        Assert.DoesNotContain("A Plain Trending Film", body);
        Assert.DoesNotContain("hero-carousel", body);

        var (_, trend) = await DownloadsPageTests.GetAsync(app, "/discover?list=trend&view=liste", member);
        Assert.Contains("class=\"media-items\"", trend);
        Assert.Contains("A Plain Trending Film", trend);

        var (_, top) = await DownloadsPageTests.GetAsync(app, "/discover/musik?list=top", member);
        Assert.Contains("Diese Liste ist leer", top);
        await app.StopAsync();
    }

    [Fact]
    public async Task ASearchShowsItsStoredHitsAndTheViewKeepsTheList()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db, Trending);
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/discover?q=another", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Another Trending Film", body);
        Assert.DoesNotContain("A Plain Trending Film", body);
        Assert.DoesNotContain("hero-carousel", body);

        var (_, none) = await DownloadsPageTests.GetAsync(app, "/discover?q=zzzz", member);
        Assert.DoesNotContain("In deiner Bibliothek", none);
        Assert.Contains("data-part=\"/discover-online?q=zzzz\"", none);

        // a filter only the library's titles can match asks no other machine
        var (_, own) = await DownloadsPageTests.GetAsync(app, "/discover?q=zzzz&have=da", member);
        Assert.Contains("Filter zurücksetzen", own);
        Assert.DoesNotContain("discover-online", own);

        // one letter is no search yet
        var (_, start) = await DownloadsPageTests.GetAsync(app, "/discover?q=a", member);
        Assert.Contains("hero-carousel", start);

        var (_, list) = await DownloadsPageTests.GetAsync(app, "/discover/filme?list=trend&view=liste&zoom=53", member);
        Assert.Contains("class=\"media-items\"", list);
        Assert.Contains("href=\"/discover/filme?list=trend\"", list);      // the size is in the cookie, no address carries it
        Assert.Contains("sized pt-5 po-3", list);
        Assert.Contains("name=\"list\" value=\"trend\"", list);
        Assert.Contains("name=\"view\" value=\"liste\"", list);
        await app.StopAsync();
    }

    // 130 more films kept whole, every one well rated: the first two are comedies with a description
    private const string Many = """
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "CatalogNamespace", "ImageUrl", "Rating", "Votes", "GenreIds", "Overview")
            SELECT 1000 + n, 1, 'Ranked ' || n, 'tmdb_movie', 'https://images.example.com/' || n || '.jpg', 9.0 - n * 0.01, 1000,
                CASE WHEN n <= 2 THEN '{3}'::smallint[] ELSE '{1}'::smallint[] END, CASE WHEN n <= 2 THEN 'A made-up description.' END
            FROM generate_series(1, 130) AS n;
        INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") SELECT "Id", 'tmdb_movie', "Id"::text FROM "Works" WHERE "Id" > 1000;
        """;

    [Fact]
    public async Task AFilterOrderOrListIsOnePagedGridAndTopEndsAtAHundred()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db, Trending, Many);
        await using var owner = app;

        var (_, comedies) = await DownloadsPageTests.GetAsync(app, "/discover/filme?genre=Comedy&view=liste", member);
        Assert.Contains("Ranked 1<", comedies);
        Assert.DoesNotContain("Ranked 3<", comedies);
        Assert.Contains("A made-up description.", comedies);
        // shown in the person's language; the address keeps the stored word
        Assert.Contains("Komödie", comedies);
        Assert.Contains("genre=Comedy", comedies);
        Assert.DoesNotContain("hero-carousel", comedies);

        var (_, top) = await DownloadsPageTests.GetAsync(app, "/discover/filme?list=top", member);
        Assert.Contains("Ranked 50<", top);
        Assert.DoesNotContain("Ranked 51<", top);
        Assert.Contains("/discover-rows?kind=filme&amp;list=top&amp;p=2", top);

        // the second page holds the hundredth title and no pager after it
        var (status, last) = await DownloadsPageTests.GetAsync(app, "/discover-rows?kind=filme&list=top&p=2", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Ranked 100<", last);
        Assert.DoesNotContain("Ranked 101<", last);
        Assert.DoesNotContain("p=3", last);

        var (_, byName) = await DownloadsPageTests.GetAsync(app, "/discover/filme?sort=name", member);
        Assert.Contains("A Plain Trending Film", byName);
        Assert.Contains("class=\"media-wrap\"", byName);
        await app.StopAsync();
    }

    [Fact]
    public async Task AGenreForAdultsIsNeitherOfferedNorShown()
    {
        await using var db = await TestDatabase.CreateAsync();
        // Hentai is the genre with the id 7
        var (app, member) = await StartAsync(db, Trending, "UPDATE \"Works\" SET \"GenreIds\" = '{7,1}' WHERE \"Id\" = 901");
        await using var owner = app;

        var (_, list) = await DownloadsPageTests.GetAsync(app, "/discover/filme?list=trend&view=liste&genre=Hentai", member);
        Assert.Contains("A Trending Film", list);
        Assert.DoesNotContain("Hentai", list);
        await app.StopAsync();
    }

    [Fact]
    public async Task AnAnonymousPersonSeesNoTitle()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, _) = await StartAsync(db, Trending);
        await using var owner = app;

        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/discover");
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("Trending Film", await response.Content.ReadAsStringAsync());
        await app.StopAsync();
    }
}
