using System.Net;

namespace Jularr.Web.Tests;

public sealed class StoragePageTests
{
    // two made-up connections: one with a library on it, one nobody uses (both local paths, id by name)
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'Acquisition');
        INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") VALUES ('Made-up Disk', 3, '/srv/made-up', FALSE), ('Made-up Spare', 3, '/srv/spare', FALSE);
        INSERT INTO "LibraryRoots" ("Name", "MediaTypeId", "StorageMountId", "RelativePath") SELECT 'Made-up Films', 1, "Id", 'films' FROM "StorageMounts" WHERE "Name" = 'Made-up Disk';
        """;

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    [Fact]
    public async Task AdminSeesTheConnectionWithWhatLivesOnItAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        var id = await OneAsync(db, """SELECT "Id"::text FROM "StorageMounts" WHERE "Name" = 'Made-up Disk'""");

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/storage", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Made-up Disk", body);
        Assert.Contains("Made-up Spare", body);
        Assert.Contains("Bibliotheken: Made-up Films", body);
        Assert.Contains("href=\"/admin/libraries\"", body);
        Assert.Contains("Nichts nutzt diese Verbindung", body);
        Assert.Contains("href=\"/Admin/Storage?storageMountId=" + id + "\"", body);
        Assert.Contains("href=\"/Admin/Storage?protocol=Smb\"", body);
        Assert.Contains("/admin/storage/" + id + "/check", body);
        Assert.DoesNotContain("/admin/storage/" + id + "/wake", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/storage", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Made-up Disk", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheCheckDoorRefusesWithoutTheTokenAndChecksWithIt()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        var id = await OneAsync(db, """SELECT "Id"::text FROM "StorageMounts" WHERE "Name" = 'Made-up Spare'""");

        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/storage/" + id + "/check", admin, false);
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        var (memberPost, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/storage/" + id + "/check", member, true);
        Assert.NotEqual(HttpStatusCode.SeeOther, memberPost);

        var (status, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/storage/" + id + "/check", admin, true);
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.StartsWith("/admin/storage", location);
        await app.StopAsync();
    }

    [Fact]
    public async Task DeleteAsksFirstAndNamesWhatUsesAConnection()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        var used = await OneAsync(db, """SELECT "Id"::text FROM "StorageMounts" WHERE "Name" = 'Made-up Disk'""");
        var spare = await OneAsync(db, """SELECT "Id"::text FROM "StorageMounts" WHERE "Name" = 'Made-up Spare'""");
        var spareVersion = await OneAsync(db, """SELECT "Version"::text FROM "StorageMounts" WHERE "Name" = 'Made-up Spare'""");
        var usedVersion = await OneAsync(db, """SELECT "Version"::text FROM "StorageMounts" WHERE "Name" = 'Made-up Disk'""");

        // a used connection: the page names the library and has no button; a post is refused and nothing is deleted
        var (_, usedAsk) = await DownloadsPageTests.GetAsync(app, "/admin/storage/" + used + "/delete", admin);
        Assert.Contains("wird noch genutzt", usedAsk);
        Assert.Contains("Made-up Films", usedAsk);
        Assert.DoesNotContain("confirm-form", usedAsk);
        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/storage/" + used + "/delete", admin, true, ("version", usedVersion));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("1", await OneAsync(db, $"""SELECT count(*)::text FROM "StorageMounts" WHERE "Id" = {used}"""));

        // an unused one: the question is shown and deletes nothing; the post needs the token and a member is refused
        var (askStatus, ask) = await DownloadsPageTests.GetAsync(app, "/admin/storage/" + spare + "/delete", admin);
        Assert.Equal(HttpStatusCode.OK, askStatus);
        Assert.Contains("confirm-form", ask);
        Assert.Contains("Made-up Spare", ask);
        Assert.Equal("1", await OneAsync(db, $"""SELECT count(*)::text FROM "StorageMounts" WHERE "Id" = {spare}"""));
        var (noToken, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/storage/" + spare + "/delete", admin, false, ("version", spareVersion));
        Assert.NotEqual(HttpStatusCode.SeeOther, noToken);
        var (memberPost, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/storage/" + spare + "/delete", member, true, ("version", spareVersion));
        Assert.NotEqual(HttpStatusCode.SeeOther, memberPost);
        Assert.Equal("1", await OneAsync(db, $"""SELECT count(*)::text FROM "StorageMounts" WHERE "Id" = {spare}"""));

        var (status, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/storage/" + spare + "/delete", admin, true, ("version", spareVersion));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.StartsWith("/admin/storage", location);
        Assert.Equal("0", await OneAsync(db, $"""SELECT count(*)::text FROM "StorageMounts" WHERE "Id" = {spare}"""));
        await app.StopAsync();
    }
}
