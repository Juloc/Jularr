using System.Net;

namespace Jularr.Web.Tests;

public sealed class TagsPageTests
{
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Acquisition';
        INSERT INTO "Tags" ("Label") VALUES ('made-up-tag'), ('made-up-free');
        INSERT INTO "ReleaseProfiles" ("Name", "Required", "TagIds") VALUES ('Made-up release profile', '{made-up-word}', (SELECT ARRAY[min("Id")] FROM "Tags" WHERE "Label" = 'made-up-tag'));
        """;

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    [Fact]
    public async Task AdminSeesTheTagsWithTheirUseAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/tags", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("made-up-tag", body);
        Assert.Contains("made-up-free", body);
        Assert.Contains("In 1 Release-Profil genutzt", body);
        Assert.Contains("href=\"/admin/profiles/tags/new\"", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/tags", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("made-up-tag", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task ASaveNeedsTheTokenAndABadNameShowsTheTypedValueAgain()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/tags/new", admin, false, ("label", "made-up-new"));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("0", await OneAsync(db, """SELECT count(*)::text FROM "Tags" WHERE "Label" = 'made-up-new'"""));

        var (bad, body, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/tags/new", admin, true, ("label", "Made Up!"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bad);
        Assert.Contains("value=\"Made Up!\"", body);

        var (status, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/tags/new", admin, true, ("label", "made-up-new"));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/admin/profiles/tags", location);
        Assert.Equal("1", await OneAsync(db, """SELECT count(*)::text FROM "Tags" WHERE "Label" = 'made-up-new'"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task DeleteAsksFirstSaysWhatUsesTheTagAndTheBackendRefusesAUsedTag()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var used = await OneAsync(db, """SELECT "Id"::text FROM "Tags" WHERE "Label" = 'made-up-tag'""");
        var free = await OneAsync(db, """SELECT "Id"::text FROM "Tags" WHERE "Label" = 'made-up-free'""");
        var usedVersion = await OneAsync(db, $"""SELECT "Version"::text FROM "Tags" WHERE "Id" = {used}""");
        var freeVersion = await OneAsync(db, $"""SELECT "Version"::text FROM "Tags" WHERE "Id" = {free}""");

        var (askStatus, ask) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/tags/" + used + "/delete", admin);
        Assert.Equal(HttpStatusCode.OK, askStatus);
        Assert.Contains("von 1 Release-Profilen verlangt", ask);
        Assert.Equal("1", await OneAsync(db, $"""SELECT count(*)::text FROM "Tags" WHERE "Id" = {used}"""));

        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/tags/" + used + "/delete", admin, true, ("version", usedVersion));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("1", await OneAsync(db, $"""SELECT count(*)::text FROM "Tags" WHERE "Id" = {used}"""));

        var (noToken, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/tags/" + free + "/delete", admin, false, ("version", freeVersion));
        Assert.NotEqual(HttpStatusCode.SeeOther, noToken);
        var (status, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/tags/" + free + "/delete", admin, true, ("version", freeVersion));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/admin/profiles/tags", location);
        Assert.Equal("0", await OneAsync(db, $"""SELECT count(*)::text FROM "Tags" WHERE "Id" = {free}"""));
        await app.StopAsync();
    }
}
