using System.Net;

namespace Jularr.Web.Tests;

public sealed class BrowserPageTests
{
    // the Acquisition module on; one source that uses the browser (type 5), off
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Acquisition';
        INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl", "IsEnabled") VALUES (3, 'Made-up books', 5, 'https://books.example.com', FALSE);
        """;

    [Fact]
    public async Task AdminSeesTheStateCardTheSourcesAndTheTabAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/sources/browser", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Nicht installiert", body);
        Assert.Contains("Quellen, die den Browser nutzen", body);
        Assert.Contains("Made-up books", body);
        Assert.Contains("books.example.com", body);
        Assert.Contains("name=\"use-3\"", body);
        Assert.Contains("Ereignisse", body);
        Assert.Contains("href=\"/admin/sources/browser\"", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/sources/browser", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Made-up books", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheActionDoorNeedsTheTokenAndRefusesAnUnknownName()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (noToken, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/browser/stop", admin, false);
        Assert.NotEqual(HttpStatusCode.SeeOther, noToken);
        var (unknown, _, unknownTo) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/browser/format-disk", admin, true);
        Assert.NotEqual(HttpStatusCode.SeeOther, unknown);
        Assert.Null(unknownTo);
        var (read, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/browser/read", admin, true);
        Assert.NotEqual(HttpStatusCode.SeeOther, read);
        var (asMember, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/browser/stop", member, true);
        Assert.NotEqual(HttpStatusCode.SeeOther, asMember);

        var (ok, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/browser/stop", admin, true);
        Assert.Equal(HttpStatusCode.SeeOther, ok);
        Assert.Equal("/admin/sources/browser", location);
        await app.StopAsync();
    }

    [Fact]
    public async Task OneSaveSetsTheSwitchesAndNeedsTheToken()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/browser", admin, false, ("use-3", "1"));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("false", (await db.ColumnAsync("""SELECT "IsEnabled"::text FROM "AcquisitionConnections" WHERE "Id" = 3""")).Single());

        var (status, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/browser", admin, true, ("use-3", "1"));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/admin/sources/browser", location);
        Assert.Equal("true", (await db.ColumnAsync("""SELECT "IsEnabled"::text FROM "AcquisitionConnections" WHERE "Id" = 3""")).Single());

        // an unknown source cannot be tested
        var (unknown, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/browser", admin, true, ("test", "999"));
        Assert.NotEqual(HttpStatusCode.SeeOther, unknown);
        await app.StopAsync();
    }
}
