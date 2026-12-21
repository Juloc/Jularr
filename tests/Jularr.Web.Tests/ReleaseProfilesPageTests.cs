using System.Net;

namespace Jularr.Web.Tests;

public sealed class ReleaseProfilesPageTests
{
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Acquisition';
        INSERT INTO "Tags" ("Label") VALUES ('made-up-tag');
        INSERT INTO "ReleaseProfiles" ("Name", "Required", "Ignored", "TagIds") VALUES ('Made-up release profile', '{made-up-word}', '{made-up-bad}', (SELECT ARRAY[min("Id")] FROM "Tags" WHERE "Label" = 'made-up-tag'));
        """;

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    [Fact]
    public async Task AdminSeesTheProfileAndTheTabsPointHereAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/releases", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Made-up release profile", body);
        Assert.Contains("made-up-word", body);
        Assert.Contains("made-up-tag", body);
        Assert.Contains("href=\"/admin/profiles/releases/new\"", body);
        Assert.Contains("href=\"/admin/profiles/tags\"", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/releases", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Made-up release profile", memberBody);
        var (memberForm, _) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/releases/new", member);
        Assert.NotEqual(HttpStatusCode.OK, memberForm);
        await app.StopAsync();
    }

    [Fact]
    public async Task ASaveNeedsTheTokenAFailedSaveKeepsWhatWasTypedAndAValidSaveChangesTheRow()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var id = await OneAsync(db, """SELECT "Id"::text FROM "ReleaseProfiles" WHERE "Name" = 'Made-up release profile'""");
        var version = await OneAsync(db, """SELECT "Version"::text FROM "ReleaseProfiles" WHERE "Name" = 'Made-up release profile'""");

        var (formStatus, form) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/releases/" + id, admin);
        Assert.Equal(HttpStatusCode.OK, formStatus);
        Assert.Contains("made-up-word", form);

        var fields = new[] { ("name", "Made-up new profile"), ("type", ""), ("required", "made-up-new-word"), ("ignored", ""), ("indexer", ""), ("enabled", "1") };
        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/releases/new", admin, false, fields);
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("0", await OneAsync(db, """SELECT count(*)::text FROM "ReleaseProfiles" WHERE "Name" = 'Made-up new profile'"""));

        var (created, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/releases/new", admin, true, fields);
        Assert.Equal(HttpStatusCode.SeeOther, created);
        Assert.Equal("/admin/profiles/releases", location);
        Assert.Equal("1", await OneAsync(db, """SELECT count(*)::text FROM "ReleaseProfiles" WHERE "Name" = 'Made-up new profile' AND "Required" = '{made-up-new-word}' AND "IsEnabled" """));

        // no words at all: shown again with what was typed, nothing changes
        var (status, body, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/releases/" + id, admin, true,
            ("version", version), ("name", "Typed profile name"), ("type", ""), ("required", ""), ("ignored", ""), ("indexer", ""));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Contains("value=\"Typed profile name\"", body);
        Assert.Equal("Made-up release profile", await OneAsync(db, $"""SELECT "Name" FROM "ReleaseProfiles" WHERE "Id" = {id}"""));

        var (saved, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/releases/" + id, admin, true,
            ("version", version), ("name", "Made-up release renamed"), ("type", "1"), ("required", "made-up-word\nmade-up-other"), ("ignored", ""), ("indexer", ""));
        Assert.Equal(HttpStatusCode.SeeOther, saved);
        Assert.Equal("Made-up release renamed", await OneAsync(db, $"""SELECT "Name" FROM "ReleaseProfiles" WHERE "Id" = {id}"""));
        Assert.Equal("2", await OneAsync(db, $"""SELECT cardinality("Required")::text FROM "ReleaseProfiles" WHERE "Id" = {id}"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task DeleteAsksFirstAndTheConfirmedPostDeletes()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var id = await OneAsync(db, """SELECT "Id"::text FROM "ReleaseProfiles" WHERE "Name" = 'Made-up release profile'""");
        var version = await OneAsync(db, """SELECT "Version"::text FROM "ReleaseProfiles" WHERE "Name" = 'Made-up release profile'""");

        var (_, editor) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/releases/" + id, admin);
        Assert.Contains("href=\"/admin/profiles/releases/" + id + "/delete\"", editor);
        var (askStatus, ask) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/releases/" + id + "/delete", admin);
        Assert.Equal(HttpStatusCode.OK, askStatus);
        Assert.Contains("Made-up release profile löschen?", ask);
        Assert.Equal("1", await OneAsync(db, $"""SELECT count(*)::text FROM "ReleaseProfiles" WHERE "Id" = {id}"""));

        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/releases/" + id + "/delete", admin, false, ("version", version));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("1", await OneAsync(db, $"""SELECT count(*)::text FROM "ReleaseProfiles" WHERE "Id" = {id}"""));

        var (status, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/releases/" + id + "/delete", admin, true, ("version", version));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/admin/profiles/releases", location);
        Assert.Equal("0", await OneAsync(db, $"""SELECT count(*)::text FROM "ReleaseProfiles" WHERE "Id" = {id}"""));
        await app.StopAsync();
    }
}
