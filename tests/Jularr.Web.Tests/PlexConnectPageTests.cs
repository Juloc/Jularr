using System.Net;

namespace Jularr.Web.Tests;

public sealed class PlexConnectPageTests
{
    private const string Path = "/admin/integrations/servers/plex";

    [Fact]
    public async Task AdminSeesStepOneAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, Path, admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Plex verbinden", body);
        Assert.Contains("Bei plex.tv anmelden", body);
        Assert.Contains("name=\"token\"", body);
        Assert.Contains("aria-current=\"step\"", body);
        Assert.DoesNotContain("<style", body);

        // steps 2 and 3 belong to a connected server: here the first step shows again
        var (later, laterBody) = await DownloadsPageTests.GetAsync(app, Path + "?step=3", admin);
        Assert.Equal(HttpStatusCode.OK, later);
        Assert.Contains("name=\"token\"", laterBody);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, Path, member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("name=\"token\"", memberBody);
        var (memberPost, _, _) = await RequestRulesPageTests.PostAsync(app, Path, member, true, ("do", "save"), ("url", "http://192.0.2.1:32400"), ("token", "made-up-token-value"));
        Assert.NotEqual(HttpStatusCode.SeeOther, memberPost);
        await app.StopAsync();
    }

    [Fact]
    public async Task EveryPostNeedsTheFormToken()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        foreach (var action in new[] { "save", "pin", "complete", "libs", "final" })
        {
            var (status, body, location) = await RequestRulesPageTests.PostAsync(app, Path, admin, false, ("do", action), ("url", "http://192.0.2.1:32400"), ("token", "made-up-token-value"),
                ("challenge", Guid.NewGuid().ToString("D")));
            Assert.NotEqual(HttpStatusCode.SeeOther, status);
            Assert.NotEqual(HttpStatusCode.OK, status);
            Assert.Null(location);
            Assert.DoesNotContain("made-up-token-value", body);
        }

        Assert.Equal("0", (await db.ColumnAsync("""SELECT count(*)::text FROM "Providers" WHERE "Key" = 'plex' AND "ExternalId" IS NOT NULL""")).Single());
        await app.StopAsync();
    }

    [Fact]
    public async Task AStepOneSaveThatFailsKeepsTheAddressAndNeverEchoesTheToken()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body, location) = await RequestRulesPageTests.PostAsync(app, Path, admin, true, ("do", "save"), ("url", "http://192.0.2.1:32400"), ("token", "made-up-token-value"));
        Assert.NotEqual(HttpStatusCode.SeeOther, status);
        Assert.Null(location);
        Assert.Contains("http://192.0.2.1:32400", body);
        Assert.DoesNotContain("made-up-token-value", body);
        Assert.Equal("0", (await db.ColumnAsync("""SELECT count(*)::text FROM "Providers" WHERE "Key" = 'plex' AND "ExternalId" IS NOT NULL""")).Single());
        await app.StopAsync();
    }

    [Fact]
    public async Task AChangedAddressNeedsTheTokenTypedAgain()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync("""UPDATE "Providers" SET "BaseUrl" = 'http://plex.example.com:32400/', "ExternalId" = 'made-up-server', "ProtectedSecret" = decode('c0ffee', 'hex') WHERE "Key" = 'plex'""");
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, _, location) = await RequestRulesPageTests.PostAsync(app, Path, admin, true, ("do", "save"), ("url", "http://other.example.com:32400"), ("token", ""));
        Assert.NotEqual(HttpStatusCode.SeeOther, status);
        Assert.Null(location);
        Assert.Equal("http://plex.example.com:32400/", (await db.ColumnAsync("""SELECT "BaseUrl" FROM "Providers" WHERE "Key" = 'plex'""")).Single());
        Assert.Equal("c0ffee", (await db.ColumnAsync("""SELECT encode("ProtectedSecret", 'hex') FROM "Providers" WHERE "Key" = 'plex'""")).Single());
        await app.StopAsync();
    }
}
