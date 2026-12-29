using System.Net;
using Base.Accounts;
using Base.Service;
using Jularr.Web.Pages;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class ImportListPageTests
{
    [Theory]
    [InlineData("The Matrix", "The Matrix", null)]
    [InlineData("  The Matrix  ", "The Matrix", null)]
    [InlineData("The Matrix (1999)", "The Matrix", 1999)]
    [InlineData("The Matrix(1999)", "The Matrix", 1999)]
    [InlineData("The Matrix 1999", "The Matrix", 1999)]
    [InlineData("Blade Runner 2049", "Blade Runner 2049", null)]
    [InlineData("Blade Runner 2049 (2017)", "Blade Runner 2049", 2017)]
    [InlineData("2001", "2001", null)]
    [InlineData("Apollo 99", "Apollo 99", null)]
    [InlineData("Heat 1234", "Heat 1234", null)]
    public void ALineIsATitleWithAnOptionalYear(string line, string title, int? year)
    {
        var (t, y) = ImportListText.Line(line);
        Assert.Equal(title, t);
        Assert.Equal(year, y);
    }

    [Fact]
    public async Task WithRequestsOffThePageSaysSoInsteadOfAFormThatCannotWork()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync("""UPDATE "InstanceModules" SET "IsEnabled" = FALSE WHERE "Key" = 'Requests'""");
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, ImportListPage.Path, admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Der Import ist gerade aus", body);
        Assert.DoesNotContain("name=\"list\"", body);
        await app.StopAsync();
    }

    [Fact]
    public void BlankLinesAreIgnoredAndTheOrderStays()
    {
        var lines = ImportListText.Lines("Alien\r\n\r\n   \nAliens (1986)\n\t\nAlien 3 1992\n");
        Assert.Equal([("Alien", (int?)null), ("Aliens", 1986), ("Alien 3", 1992)], lines);
        Assert.Empty(ImportListText.Lines(" \n\n"));
    }

    [Fact]
    public void ATextListBecomesTheBackendsJsonAndJsonPassesAsItIs()
    {
        var json = ImportListText.ToJson("Alien (1979)\nHeat", "movie")!;
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32());
        var items = doc.RootElement.GetProperty("items");
        Assert.Equal(2, items.GetArrayLength());
        Assert.Equal("movie", items[0].GetProperty("type").GetString());
        Assert.Equal("Alien", items[0].GetProperty("title").GetString());
        Assert.Equal(1979, items[0].GetProperty("year").GetInt32());
        Assert.False(items[1].TryGetProperty("year", out _));

        const string own = "{ \"version\": 1, \"items\": [ { \"type\": \"anime\", \"title\": \"Berserk\" } ] }";
        Assert.Equal(own, ImportListText.ToJson(own, "movie"));
        // text that only starts like JSON is a text list
        Assert.Equal("{ not json", System.Text.Json.JsonDocument.Parse(ImportListText.ToJson("{ not json", "game")!).RootElement.GetProperty("items")[0].GetProperty("title").GetString());
        Assert.Null(ImportListText.ToJson(" \n ", "movie"));
    }

    private static System.Text.Json.JsonElement Items(string? json) => System.Text.Json.JsonDocument.Parse(json!).RootElement.GetProperty("items");

    [Fact]
    public void TraktJsonGivesMoviesAndSeriesWithTheIdsTheBackendReads()
    {
        const string trakt = """
            [ { "plays": 2, "movie": { "title": "Heat", "year": 1995, "ids": { "trakt": 1, "slug": "heat-1995", "imdb": "tt0113277", "tmdb": 949 } } },
              { "rank": 1, "type": "show", "show": { "title": "Severance", "year": 2022, "ids": { "trakt": 2, "tvdb": 371980, "imdb": "tt11280740", "tmdb": 95396 } } },
              { "type": "episode", "episode": { "season": 1, "number": 1 } } ]
            """;
        var (format, json) = ImportListText.Detect(trakt, "game");
        Assert.Equal(ImportListText.Trakt, format);
        var items = Items(json);
        Assert.Equal(2, items.GetArrayLength());
        Assert.Equal("movie", items[0].GetProperty("type").GetString());
        Assert.Equal("tt0113277", items[0].GetProperty("ids").GetProperty("imdb").GetString());
        Assert.Equal("949", items[0].GetProperty("ids").GetProperty("tmdb").GetString());
        Assert.False(items[0].GetProperty("ids").TryGetProperty("trakt", out _));
        Assert.Equal("series", items[1].GetProperty("type").GetString());
        Assert.Equal("371980", items[1].GetProperty("ids").GetProperty("tvdb").GetString());
        Assert.Equal(2022, items[1].GetProperty("year").GetInt32());
    }

    [Fact]
    public void LetterboxdCsvIsMovies()
    {
        var (format, json) = ImportListText.Detect("Date,Name,Year,Letterboxd URI\r\n2021-03-01,\"Crouching Tiger, Hidden Dragon\",2000,https://boxd.it/abc\r\n2021-03-02,Alien,1979,https://boxd.it/def\r\n", "series");
        Assert.Equal(ImportListText.Letterboxd, format);
        var items = Items(json);
        Assert.Equal(2, items.GetArrayLength());
        Assert.Equal("Crouching Tiger, Hidden Dragon", items[0].GetProperty("title").GetString());
        Assert.Equal("movie", items[1].GetProperty("type").GetString());
        Assert.Equal(1979, items[1].GetProperty("year").GetInt32());
    }

    [Fact]
    public void ImdbCsvMapsTheTitleTypeAndKeepsTheConst()
    {
        const string csv = "Const,Your Rating,Date Rated,Title,URL,Title Type,IMDb Rating,Runtime (mins),Year,Genres\n"
            + "tt0133093,9,2020-01-01,The Matrix,https://www.imdb.com/title/tt0133093/,Movie,8.7,136,1999,Action\n"
            + "tt0903747,10,2020-01-02,Breaking Bad,https://www.imdb.com/title/tt0903747/,TV Series,9.5,49,2008,Crime\n"
            + "tt2301452,8,2020-01-03,Pilot,https://www.imdb.com/title/tt2301452/,TV Episode,8.0,45,2008,Crime\n"
            + "tt0000001,,2020-01-04,Some Game,https://www.imdb.com/title/tt0000001/,Video Game,,,2015,\n";
        var (format, json) = ImportListText.Detect(csv, "movie");
        Assert.Equal(ImportListText.Imdb, format);
        var items = Items(json);
        Assert.Equal(3, items.GetArrayLength());
        Assert.Equal("tt0133093", items[0].GetProperty("ids").GetProperty("imdb").GetString());
        Assert.Equal("series", items[1].GetProperty("type").GetString());
        Assert.Equal("game", items[2].GetProperty("type").GetString());
        Assert.False(items[2].TryGetProperty("ids", out _));
    }

    [Fact]
    public void MyAnimeListXmlGivesAnimeAndMangaAndRefusesADtd()
    {
        const string xml = """
            <?xml version="1.0" encoding="UTF-8" ?>
            <myanimelist>
              <myinfo><user_export_type>1</user_export_type></myinfo>
              <anime><series_animedb_id>1</series_animedb_id><series_title><![CDATA[Cowboy Bebop]]></series_title><series_type>TV</series_type></anime>
              <manga><manga_mangadb_id>2</manga_mangadb_id><manga_title><![CDATA[Berserk]]></manga_title></manga>
            </myanimelist>
            """;
        var (format, json) = ImportListText.Detect(xml, "movie");
        Assert.Equal(ImportListText.Mal, format);
        var items = Items(json);
        Assert.Equal(2, items.GetArrayLength());
        Assert.Equal("anime", items[0].GetProperty("type").GetString());
        Assert.Equal("Cowboy Bebop", items[0].GetProperty("title").GetString());
        Assert.Equal("manga", items[1].GetProperty("type").GetString());
        Assert.False(items[1].TryGetProperty("ids", out _));
        // a DTD is not read: the text then is a plain list
        Assert.Equal(ImportListText.Text, ImportListText.Detect("<!DOCTYPE x [<!ENTITY a \"b\">]><myanimelist><anime><series_title>&a;</series_title></anime></myanimelist>", "movie").Format);
    }

    [Fact]
    public void ACsvWithATitleColumnTakesYearAndType()
    {
        var (format, json) = ImportListText.Detect("title,year,type\n\"Line 1\n\"\"two\"\"\",,\nBerserk,1989,Manga\nDune,2021,\nHeat,abc,tv show\n", "movie");
        Assert.Equal(ImportListText.Csv, format);
        var items = Items(json);
        Assert.Equal(4, items.GetArrayLength());
        Assert.Equal("Line 1\n\"two\"", items[0].GetProperty("title").GetString());
        Assert.Equal("manga", items[1].GetProperty("type").GetString());
        Assert.Equal(1989, items[1].GetProperty("year").GetInt32());
        Assert.Equal("movie", items[2].GetProperty("type").GetString());
        Assert.False(items[3].TryGetProperty("year", out _));
        Assert.Equal("series", items[3].GetProperty("type").GetString());
        Assert.Equal(ImportListText.Text, ImportListText.Detect("Alien, Aliens\nHeat", "movie").Format);
        Assert.Equal(ImportListText.Json, ImportListText.Detect("{\"version\":1,\"items\":[]}", "movie").Format);
        Assert.Null(ImportListText.Detect("Date,Name,Year,Letterboxd URI\n", "movie").Json);
    }

    private static async Task<(WebApplication App, string Admin, string Member)> StartAsync(TestDatabase db)
    {
        await JularrSchema.InstallAsync(db);
        var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        return (app, admin, member);
    }

    [Fact]
    public async Task AdminSeesTheInputAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member) = await StartAsync(db);
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/works/import", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Liste importieren", body);
        Assert.Contains("name=\"list\"", body);
        Assert.Contains("name=\"file\"", body);
        Assert.Contains("value=\"preview\"", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/works/import", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("name=\"list\"", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task APostNeedsTheTokenAndAMemberCannotPost()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member) = await StartAsync(db);
        await using var owner = app;

        using (var client = app.GetTestClient())
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/works/import");
            request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + admin);
            request.Headers.Add("Origin", "http://localhost");
            request.Headers.Host = "localhost";
            request.Content = new FormUrlEncodedContent([new("step", "preview"), new("list", "Alien")]);
            using var response = await client.SendAsync(request);
            Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.DoesNotContain("Alien", await response.Content.ReadAsStringAsync());
        }

        var (denied, _, _) = await DownloadsPageTests.PostAsync(app, "/works/import", member, ("step", "preview"), ("list", "Alien"));
        Assert.Equal(HttpStatusCode.Forbidden, denied);

        // with the token an empty list is shown again with its error, and nothing is asked of a provider
        var (empty, page, _) = await DownloadsPageTests.PostAsync(app, "/works/import", admin, ("step", "preview"), ("list", " \n "));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, empty);
        Assert.Contains("name=\"list\"", page);
        await app.StopAsync();
    }

    [Fact]
    public async Task ThePreviewSaysWhyARowCannotBeImported()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, _) = await StartAsync(db);
        await using var owner = app;

        const string list = """
            { "version": 1, "items": [ { "type": "movie", "ids": { "tmdb": "603" }, "title": "Made-Up One" },
              { "type": "movie", "ids": { "tmdb": "603" }, "title": "Made-Up Two" },
              { "type": "painting", "title": "Made-Up Three" } ] }
            """;
        var (status, body, _) = await DownloadsPageTests.PostAsync(app, "/works/import", admin, ("step", "preview"), ("list", list));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Wie Zeile 1: Made-Up One", body);
        Assert.Contains("Unbekannte Art (painting)", body);
        Assert.DoesNotContain("unknown_type", body);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheReportSaysWhyARowAndTheJobFailed()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, _) = await StartAsync(db);
        await using var owner = app;

        await db.ExecAsync("""
            INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId", "ErrorKey", "FinishedAt") VALUES (7, 4, 'authentication_required', now());
            INSERT INTO "MediaImportJobs" ("OperationId", "PublicId", "RequestedByAccountId", "Payload", "TotalCount")
                SELECT max("Id"), '11111111-2222-3333-4444-555555555555', (SELECT "AccountId" FROM "AccountBaseUsers" ORDER BY "AccountId" LIMIT 1), '{}', 4 FROM "Operations";
            INSERT INTO "MediaImportJobRows" ("OperationId", "RowIndex", "Stage", "OutcomeTypeId", "Title", "Detail", "CandidateCount")
                SELECT "OperationId", v.i, v.stage, v.outcome, v.title, v.detail, v.candidates FROM "MediaImportJobs",
                (VALUES (0, 'Done', 11, 'Made-Up One', 'needs_review', 3), (1, 'Done', 6, 'Made-Up Two', 'isbn_no_match', NULL),
                        (2, 'Done', 10, 'Made-Up Three', 'importing', NULL), (3, 'Searching', NULL, 'Made-Up Four', 'made_up_detail', NULL)) AS v(i, stage, outcome, title, detail, candidates);
            """);
        var (status, body) = await DownloadsPageTests.GetAsync(app, "/works/import?job=11111111-2222-3333-4444-555555555555", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("3 mögliche Treffer, keiner sicher genug", body);
        Assert.Contains("Die ISBN konnte nicht sicher zugeordnet werden", body);
        Assert.Contains("Der Titel konnte nicht hinzugefügt werden", body);
        Assert.Contains("Wird bearbeitet", body);
        Assert.Contains("darf nicht mehr importieren", body);
        Assert.DoesNotContain("needs_review", body);
        Assert.DoesNotContain("isbn_no_match", body);
        Assert.DoesNotContain("made_up_detail", body);
        Assert.DoesNotContain("authentication_required", body);
        await app.StopAsync();
    }
}
