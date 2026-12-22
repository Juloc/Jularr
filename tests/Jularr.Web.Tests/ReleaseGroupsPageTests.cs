using System.Net;

namespace Jularr.Web.Tests;

public sealed class ReleaseGroupsPageTests
{
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Requests', 'Acquisition');
        INSERT INTO "ReleaseGroups" ("Name", "SeenCount", "LastSeenAt") VALUES ('MadeUpGroup', 3, now());
        """;

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    [Fact]
    public async Task AdminSeesTheGroupAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/groups", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("MadeUpGroup", body);
        Assert.Contains("3-mal gesehen", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/groups", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("MadeUpGroup", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task OneSaveRatesAGroupAndAddsAnother()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var id = await OneAsync(db, """SELECT "Id"::text FROM "ReleaseGroups" WHERE "Name" = 'MadeUpGroup'""");
        var fields = new[] { ("new", "MadeUpOther"), ("ids", id), ("was" + id, ""), ("r" + id, "1") };

        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/groups", admin, false, fields);
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("0", await OneAsync(db, """SELECT count(*)::text FROM "ReleaseGroups" WHERE "Name" = 'MadeUpOther'"""));

        var (status, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/groups", admin, true, fields);
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/admin/profiles/groups", location);
        Assert.Equal("1", await OneAsync(db, $"""SELECT "ReleaseGroupRatingId"::text FROM "ReleaseGroups" WHERE "Id" = {id}"""));
        Assert.Equal("1", await OneAsync(db, """SELECT count(*)::text FROM "ReleaseGroups" WHERE "Name" = 'MadeUpOther'"""));
        await app.StopAsync();
    }
}
