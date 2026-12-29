using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Builder;

namespace Jularr.Web.Tests;

public sealed class CatalogPageTests
{
    // the schema brings tmdb_movie, tvdb and anilist; one more catalogue (musicbrainz, which has no name text of its own), with a window
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'DiscoverCache');
        INSERT INTO "ExternalWorkSyncs" ("Namespace", "RequestsPerMinute", "PausesWhileUsed") VALUES ('musicbrainz', 30, TRUE);
        """;

    private const string Path = "/admin/integrations/catalog";

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    private static (string, string)[] Fields(string rate, string mode = "lists", string from = "", string to = "") =>
    [
        ("mode", mode), ("rate-musicbrainz", rate), ("pause-musicbrainz", "1"), ("from-musicbrainz-0", from), ("to-musicbrainz-0", to),
        ("rate-tmdb_movie", "120"), ("rate-tvdb", "120"), ("rate-anilist", "20"), ("pause-anilist", "1"),
        ("cover-days", "30"), ("cover-mb", "500"), ("cover-format", "Jxl"),
    ];

    [Fact]
    public async Task AdminSeesTheCataloguesAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, Path, admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Entdecken-Katalog", body);
        Assert.Contains("musicbrainz", body);
        Assert.Contains("TMDB Filme", body);
        Assert.Contains("name=\"rate-musicbrainz\"", body);
        Assert.Contains("name=\"mode\"", body);
        Assert.Contains("href=\"/admin/integrations/catalog\"", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, Path, member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("musicbrainz", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task ASaveNeedsTheTokenAndChangesTheRateWindowAndMode()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, Path, admin, false, Fields("45", "whole", "02:00", "06:00"));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("30", await OneAsync(db, """SELECT "RequestsPerMinute"::text FROM "ExternalWorkSyncs" WHERE "Namespace" = 'musicbrainz'"""));

        var (status, _, location) = await RequestRulesPageTests.PostAsync(app, Path, admin, true, Fields("45", "whole", "02:00", "06:00"));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal(Path, location);
        Assert.Equal("45", await OneAsync(db, """SELECT "RequestsPerMinute"::text FROM "ExternalWorkSyncs" WHERE "Namespace" = 'musicbrainz'"""));
        Assert.Equal("1", await OneAsync(db, """SELECT count(*)::text FROM "ExternalWorkSyncWindows" WHERE "Namespace" = 'musicbrainz'"""));
        Assert.Equal("true", await OneAsync(db, """SELECT "IsEnabled"::text FROM "InstanceModules" WHERE "Key" = 'LocalDiscovery'"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task AWrongValueShowsTheTypedValuesAgainAndChangesNothing()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body, _) = await RequestRulesPageTests.PostAsync(app, Path, admin, true, Fields("0", "whole", "03:00", "03:00"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Contains("value=\"03:00\"", body);
        Assert.Contains("Außerhalb des erlaubten Bereichs", body);
        Assert.Contains("dieselbe Zeit", body);
        Assert.Equal("30", await OneAsync(db, """SELECT "RequestsPerMinute"::text FROM "ExternalWorkSyncs" WHERE "Namespace" = 'musicbrainz'"""));
        Assert.Equal("false", await OneAsync(db, """SELECT "IsEnabled"::text FROM "InstanceModules" WHERE "Key" = 'LocalDiscovery'"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task ADateIsWrittenForAGermanPersonOnAnEnglishServer()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await db.ExecAsync("""UPDATE "ExternalWorkSyncs" SET "ListedOn" = '2020-03-05' WHERE "Namespace" = 'musicbrainz'""");
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var server = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var (_, body) = await DownloadsPageTests.GetAsync(app, Path, admin);       // asked in German
            Assert.Contains("März 2020", body);
            Assert.DoesNotContain("3/5/2020", body);
        }
        finally { CultureInfo.CurrentCulture = server; }
        await app.StopAsync();
    }
}
