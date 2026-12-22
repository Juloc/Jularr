using System.Net;
using Base.Core;
using Base.Service;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class MatchesPageTests
{
    // one title with two candidates waiting (status 2), one title already decided (status 1)
    private const string Seed = """
        INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "ReleaseYear", "DetailedAt") VALUES (9101, 2, 1, 'Made-Up Show', 2019, now()), (9102, 2, 1, 'Decided Made-Up Show', 2018, now());
        INSERT INTO "WorkIdentityMatches" ("WorkId", "Namespace", "IdentityMatchStatusTypeId", "Candidates") VALUES
            (9101, 'anilist', 2, '[{"Id": 4001, "Title": "Made-Up Show", "Year": "2019", "Format": "TV", "Cover": "/api/v1/covers/external?u=https%3A%2F%2Fs4.anilist.co%2Fa.jpg&w=250"}, {"Id": 4002, "Title": "Made-Up Show Movie", "Year": "2020", "Format": "MOVIE"}]'),
            (9102, 'anilist', 1, '[]');
        INSERT INTO "WorkMetadataFacts" ("WorkId", "FactKey", "Value", "IsManual") VALUES (9101, 'Poster', '/api/v1/covers/9101/poster-250.jpg', TRUE);
        """;

    private const string Waiting = """SELECT count(*)::text FROM "WorkIdentityMatches" WHERE "WorkId" = 9101 AND "IdentityMatchStatusTypeId" = 2""";

    private static async Task<(Microsoft.AspNetCore.Builder.WebApplication App, string Admin, string Member)> StartAsync(TestDatabase db, bool seed)
    {
        await JularrSchema.InstallAsync(db);
        if (seed) await db.ExecAsync(Seed);
        var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        return (app, admin, member);
    }

    [Fact]
    public async Task AdminSeesTheOpenMatchWithItsCandidatesAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member) = await StartAsync(db, true);
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/works/matches", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("AniList-Treffer", body);
        Assert.Contains("href=\"/works/9101\"", body);
        Assert.Contains("Made-Up Show Movie", body);
        // the title's cover and a candidate's picture come from this host's cover paths, the year and format stand as their own parts
        Assert.Contains("/api/v1/covers/9101/poster-250.jpg", body);
        Assert.Contains("/api/v1/covers/external?u=https%3A%2F%2Fs4.anilist.co%2Fa.jpg", body);
        Assert.DoesNotContain("https://s4.anilist.co", body);
        Assert.Contains("2020 · MOVIE", body);
        Assert.Contains("AniList 4001", body);
        Assert.Contains("AniList 4002", body);
        Assert.Contains("action=\"/works/matches/use/9101\"", body);
        Assert.Contains("Diesen Eintrag nehmen", body);
        Assert.Contains("Andere AniList-Nummer", body);
        Assert.Contains("/works/matches/none/9101", body);
        // "Use this entry" stands in each candidate's row with its number; only the title has a ⋮, the other number is in a small dialog
        Assert.Contains("name=\"anilist\" value=\"4001\"", body);
        Assert.Contains("name=\"anilist\" value=\"4002\"", body);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(body, "aria-label=\"Weitere Aktionen für diese Zeile\""));
        Assert.Contains("/works/matches/other/9101", body);
        Assert.DoesNotContain("Decided Made-Up Show", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/works/matches", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Made-Up Show", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task WithNoOpenMatchTheEmptyStateShows()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, _) = await StartAsync(db, false);
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/works/matches", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Keine Zuordnung wartet auf eine Entscheidung", body);
        await app.StopAsync();
    }

    [Fact]
    public async Task UseThisEntryNeedsTheTokenAndTheAdmin()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member) = await StartAsync(db, true);
        await using var owner = app;

        // a post without the form's token changes nothing
        using (var client = app.GetTestClient())
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/works/matches/use/9101");
            request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + admin);
            request.Headers.Add("Origin", "http://localhost");
            request.Headers.Host = "localhost";
            request.Content = new FormUrlEncodedContent([new KeyValuePair<string, string>("anilist", "4001")]);
            using var response = await client.SendAsync(request);
            Assert.NotEqual(HttpStatusCode.SeeOther, response.StatusCode);
        }
        Assert.Equal(["1"], await db.ColumnAsync(Waiting));

        var (denied, _, _) = await DownloadsPageTests.PostAsync(app, "/works/matches/use/9101", member, ("anilist", "4001"));
        Assert.Equal(HttpStatusCode.Forbidden, denied);
        Assert.Equal(["1"], await db.ColumnAsync(Waiting));

        // a number that is no number is refused before the service is called
        var (bad, _, badBack) = await DownloadsPageTests.PostAsync(app, "/works/matches/use/9101", admin, ("anilist", "abc"));
        Assert.NotEqual(HttpStatusCode.SeeOther, bad);
        Assert.Null(badBack);
        Assert.Equal(["1"], await db.ColumnAsync(Waiting));
        await app.StopAsync();
    }

    [Fact]
    public async Task OtherNumberIsASmallDialogThatPostsToTheUseDoor()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member) = await StartAsync(db, true);
        await using var owner = app;

        var (status, dialog) = await DownloadsPageTests.GetAsync(app, "/works/matches/other/9101", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Andere AniList-Nummer", dialog);
        Assert.Contains("action=\"/works/matches/use/9101\"", dialog);
        var (memberStatus, _) = await DownloadsPageTests.GetAsync(app, "/works/matches/other/9101", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        await app.StopAsync();
    }

    [Fact]
    public async Task NoAniListEntryAsksAtAGetAndResolvesAtAPost()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member) = await StartAsync(db, true);
        await using var owner = app;

        var (status, dialog) = await DownloadsPageTests.GetAsync(app, "/works/matches/none/9101", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Kein AniList-Eintrag?", dialog);
        Assert.Equal(["1"], await db.ColumnAsync(Waiting));

        var (denied, _, _) = await DownloadsPageTests.PostAsync(app, "/works/matches/none/9101", member);
        Assert.Equal(HttpStatusCode.Forbidden, denied);
        Assert.Equal(["1"], await db.ColumnAsync(Waiting));

        var (done, _, back) = await DownloadsPageTests.PostAsync(app, "/works/matches/none/9101", admin);
        Assert.Equal(HttpStatusCode.SeeOther, done);
        Assert.Equal("/works/matches", back);
        Assert.Equal(["0"], await db.ColumnAsync(Waiting));
        var (_, after) = await DownloadsPageTests.GetAsync(app, "/works/matches", admin);
        Assert.Contains("Keine Zuordnung wartet auf eine Entscheidung", after);
        await app.StopAsync();
    }
}
