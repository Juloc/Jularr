using System.Net;

namespace Jularr.Web.Tests;

public sealed class CustomFormatsPageTests
{
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Requests', 'Acquisition');
        INSERT INTO "CustomFormats" ("Name", "IncludeWhenRenaming", "Conditions") VALUES ('Made-up format', FALSE, '[{"Name":"tag","Kind":"ReleaseTitle","Negate":false,"Required":false,"Value":"MadeUpTag"}]');
        """;

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    [Fact]
    public async Task AdminSeesTheFormatAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/formats", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Made-up format", body);
        Assert.Contains("MadeUpTag", body);
        Assert.Contains("href=\"/admin/profiles/formats/new\"", body);
        Assert.DoesNotContain("<style", body);
        var (importStatus, import) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/formats/import", admin);
        Assert.Equal(HttpStatusCode.OK, importStatus);
        Assert.Contains("name=\"json\"", import);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/formats", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Made-up format", memberBody);
        var (memberEdit, _) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/formats/new", member);
        Assert.NotEqual(HttpStatusCode.OK, memberEdit);
        await app.StopAsync();
    }

    [Fact]
    public async Task ASaveNeedsTheTokenAKeptFormShowsTypedValuesAndAValidSaveChangesTheRow()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var fields = new[] { ("name", "Made-up new format"), ("c0-kind", "3"), ("c0-name", "group"), ("c0-value", "MadeUpGroup"), ("c1-kind", ""), ("c2-kind", "") };
        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/formats/new", admin, false, fields);
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("0", await OneAsync(db, """SELECT count(*)::text FROM "CustomFormats" WHERE "Name" = 'Made-up new format'"""));

        // no condition: the typed name comes back and nothing is saved
        var (none, noneBody, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/formats/new", admin, true, ("name", "Typed format name"), ("c0-kind", ""));
        Assert.NotEqual(HttpStatusCode.SeeOther, none);
        Assert.Contains("value=\"Typed format name\"", noneBody);
        Assert.Equal("0", await OneAsync(db, """SELECT count(*)::text FROM "CustomFormats" WHERE "Name" = 'Typed format name'"""));

        var (status, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/formats/new", admin, true, fields);
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/admin/profiles/formats", location);
        Assert.Equal("1", await OneAsync(db, """SELECT count(*)::text FROM "CustomFormats" WHERE "Name" = 'Made-up new format' AND "Conditions"::text LIKE '%MadeUpGroup%'"""));

        // an existing format shows its condition and is changed by a save with its version
        var id = await OneAsync(db, """SELECT "Id"::text FROM "CustomFormats" WHERE "Name" = 'Made-up format'""");
        var version = await OneAsync(db, """SELECT "Version"::text FROM "CustomFormats" WHERE "Name" = 'Made-up format'""");
        var (_, editor) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/formats/" + id, admin);
        Assert.Contains("value=\"MadeUpTag\"", editor);
        var (saved, savedBody, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/formats/" + id, admin, true,
            ("version", version), ("name", "Made-up renamed"), ("renaming", "1"), ("c0-kind", "0"), ("c0-value", "MadeUpTag"));
        Assert.True(saved == HttpStatusCode.SeeOther, System.Text.RegularExpressions.Regex.Replace(savedBody, "<[^>]+>", " ")[..Math.Min(1500, savedBody.Length)]);
        Assert.Equal("1", await OneAsync(db, $"""SELECT count(*)::text FROM "CustomFormats" WHERE "Id" = {id} AND "Name" = 'Made-up renamed' AND "IncludeWhenRenaming" """));
        await app.StopAsync();
    }

    [Fact]
    public async Task DeleteAsksFirstAndOnlyTheConfirmedPostDeletes()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var id = await OneAsync(db, """SELECT "Id"::text FROM "CustomFormats" WHERE "Name" = 'Made-up format'""");
        var version = await OneAsync(db, """SELECT "Version"::text FROM "CustomFormats" WHERE "Name" = 'Made-up format'""");

        var (_, editor) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/formats/" + id, admin);
        Assert.Contains("href=\"/admin/profiles/formats/" + id + "/delete\"", editor);
        var (askStatus, ask) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/formats/" + id + "/delete", admin);
        Assert.Equal(HttpStatusCode.OK, askStatus);
        Assert.Contains("Made-up format", ask);
        Assert.Equal("1", await OneAsync(db, $"""SELECT count(*)::text FROM "CustomFormats" WHERE "Id" = {id}"""));

        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/formats/" + id + "/delete", admin, false, ("version", version));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("1", await OneAsync(db, $"""SELECT count(*)::text FROM "CustomFormats" WHERE "Id" = {id}"""));

        var (status, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/formats/" + id + "/delete", admin, true, ("version", version));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/admin/profiles/formats", location);
        Assert.Equal("0", await OneAsync(db, $"""SELECT count(*)::text FROM "CustomFormats" WHERE "Id" = {id}"""));
        await app.StopAsync();
    }
}
