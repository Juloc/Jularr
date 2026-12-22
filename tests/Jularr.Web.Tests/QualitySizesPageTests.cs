using System.Net;
using Microsoft.AspNetCore.Builder;

namespace Jularr.Web.Tests;

public sealed class QualitySizesPageTests
{
    private const string Seed = """UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Requests', 'Acquisition');""";

    // the posted fields of a movie row: the hidden quality and version, then the typed values
    private static async Task<(string Quality, string Version, string Min, string Max)> FirstMovieAsync(TestDatabase db)
    {
        var row = (await db.ColumnAsync("""SELECT "Quality" || '|' || "Version"::text || '|' || round("MinimumMbPerMinute")::text || '|' || coalesce(round("MaximumMbPerMinute")::text, '') FROM "QualityDefinitions" WHERE "MediaTypeId" = 1 ORDER BY "Quality" LIMIT 1""")).Single().Split('|');
        return (row[0], row[1], row[2], row[3]);
    }

    // every movie, series and book row posted unchanged, except the given fields of the first movie row in the page's order
    private static async Task<List<(string, string)>> AllAsync(TestDatabase db, string session, WebApplication app, string? min = null, string? max = null)
    {
        var (_, page) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/sizes", session);
        var fields = new List<(string, string)>();
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(page, "<input[^>]*>"))
        {
            var tag = m.Value;
            string Attr(string name) => System.Text.RegularExpressions.Regex.Match(tag, name + "=\"([^\"]*)\"").Groups[1].Value;
            var n = Attr("name");
            // the hidden form token stays out: the post "without the token" must carry none, neither as header nor as field
            if (n.Length > 0 && n != "_token") fields.Add((n, System.Net.WebUtility.HtmlDecode(Attr("value"))));
        }

        if (min is not null) fields[fields.FindIndex(f => f.Item1 == "movie-0-min")] = ("movie-0-min", min);
        if (max is not null) fields[fields.FindIndex(f => f.Item1 == "movie-0-max")] = ("movie-0-max", max);
        return fields;
    }

    [Fact]
    public async Task AdminSeesTheSeededQualitiesAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        var first = await FirstMovieAsync(db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/sizes", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Qualitätsprofile", body);
        Assert.Contains("name=\"movie-0-min\"", body);
        Assert.Contains("name=\"series-0-max\"", body);
        Assert.Contains("name=\"book-0-min\"", body);
        Assert.Contains(">" + first.Quality + "<", body);
        Assert.Contains("href=\"/admin/profiles/sizes\"", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/sizes", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain(">" + first.Quality + "<", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheSaveNeedsTheTokenAndSavesAChangedMaxWithIt()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var fields = await AllAsync(db, admin, app, max: "777");
        var name = fields.Single(f => f.Item1 == "movie-0-q").Item2;
        var read = $"""SELECT coalesce("MaximumMbPerMinute"::text, '') FROM "QualityDefinitions" WHERE "MediaTypeId" = 1 AND "Quality" = '{name}'""";

        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/sizes", admin, false, [.. fields]);
        Assert.NotEqual(HttpStatusCode.OK, refused);
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.NotEqual("777.00", (await db.ColumnAsync(read)).Single());

        var (saved, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/sizes", admin, true, [.. fields]);
        Assert.Equal(HttpStatusCode.SeeOther, saved);
        Assert.Contains("/admin/profiles/sizes", location);
        Assert.Equal("777.00", (await db.ColumnAsync(read)).Single());
        await app.StopAsync();
    }

    [Fact]
    public async Task AMinimumAboveTheMaximumShowsTheTypedValuesAgainAndSavesNothing()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var fields = await AllAsync(db, admin, app, min: "555", max: "111");
        var stored = (await db.ColumnAsync("""SELECT string_agg("MediaTypeId"::text || "Quality" || "MinimumMbPerMinute"::text || coalesce("MaximumMbPerMinute"::text, ''), ',' ORDER BY "MediaTypeId", "Quality") FROM "QualityDefinitions" """)).Single();

        var (status, body, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/sizes", admin, true, [.. fields]);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Contains("value=\"555\"", body);
        Assert.Contains("value=\"111\"", body);
        Assert.Contains("darf nicht über der größten liegen", body);
        Assert.Equal(stored, (await db.ColumnAsync("""SELECT string_agg("MediaTypeId"::text || "Quality" || "MinimumMbPerMinute"::text || coalesce("MaximumMbPerMinute"::text, ''), ',' ORDER BY "MediaTypeId", "Quality") FROM "QualityDefinitions" """)).Single());
        await app.StopAsync();
    }
}
