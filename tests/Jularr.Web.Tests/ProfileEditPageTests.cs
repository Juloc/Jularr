using System.Net;

namespace Jularr.Web.Tests;

public sealed class ProfileEditPageTests
{
    // one more profile for movies next to the default one of the schema (a copy of its definition), used by nothing
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Requests', 'Acquisition');
        WITH created AS (
            INSERT INTO "AcquisitionProfiles" ("Name", "Definition")
            SELECT 'Made-up edit profile', profile."Definition" FROM "AcquisitionProfiles" AS profile
                JOIN "AcquisitionProfileDefaults" AS standard ON standard."AcquisitionProfileId" = profile."Id" AND standard."AcquisitionMediaKindId" = 1
            RETURNING "Id")
        INSERT INTO "AcquisitionProfileMediaKinds" SELECT "Id", 1 FROM created;
        """;

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    private static (string, string)[] Fields(string version, string name, params (string, string)[] more) =>
        [("version", version), ("name", name), ("kinds", "Movie"), ("qshown", "Bluray-1080p"), ("qshown", "WEBDL-1080p"), ("upgrade", "1"), ("cutoff", "WEBDL-1080p"), ("minscore", "0"), .. more];

    [Fact]
    public async Task AdminSeesTheFormAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        var id = await OneAsync(db, """SELECT "Id"::text FROM "AcquisitionProfiles" WHERE "Name" = 'Made-up edit profile'""");

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/" + id, admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("value=\"Made-up edit profile\"", body);
        Assert.Contains("name=\"qshown\"", body);
        Assert.Contains("name=\"qmove\"", body);
        Assert.Contains("Upgrade bis", body);
        Assert.Contains("href=\"/admin/profiles/" + id + "/delete\"", body);
        Assert.DoesNotContain("<style", body);

        // a new profile asks for the media type first, then shows the form
        var (_, kinds) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/new", admin);
        Assert.Contains("href=\"/admin/profiles/new?kind=Movie\"", kinds);
        var (newStatus, newForm) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/new?kind=Movie", admin);
        Assert.Equal(HttpStatusCode.OK, newStatus);
        Assert.Contains("name=\"name\"", newForm);

        foreach (var path in new[] { "/admin/profiles/" + id, "/admin/profiles/new?kind=Movie", "/admin/profiles/" + id + "/delete" })
        {
            var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, path, member);
            Assert.NotEqual(HttpStatusCode.OK, memberStatus);
            Assert.DoesNotContain("Made-up edit profile", memberBody);
        }

        // the Languages page still has its own address
        var (languages, _) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/languages", admin);
        Assert.Equal(HttpStatusCode.OK, languages);
        await app.StopAsync();
    }

    [Fact]
    public async Task ASaveNeedsTheTokenAndChangesTheNameWithIt()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        var id = await OneAsync(db, """SELECT "Id"::text FROM "AcquisitionProfiles" WHERE "Name" = 'Made-up edit profile'""");
        var version = await OneAsync(db, $"""SELECT "Version"::text FROM "AcquisitionProfiles" WHERE "Id" = {id}""");
        var fields = Fields(version, "Made-up renamed profile");

        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/" + id, admin, false, fields);
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        var (memberStatus, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/" + id, member, true, fields);
        Assert.NotEqual(HttpStatusCode.SeeOther, memberStatus);
        Assert.Equal("Made-up edit profile", await OneAsync(db, $"""SELECT "Name" FROM "AcquisitionProfiles" WHERE "Id" = {id}"""));

        var (saved, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/" + id, admin, true, fields);
        Assert.Equal(HttpStatusCode.SeeOther, saved);
        Assert.Equal("/admin/profiles", location);
        Assert.Equal("Made-up renamed profile", await OneAsync(db, $"""SELECT "Name" FROM "AcquisitionProfiles" WHERE "Id" = {id}"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task AnEmptyNameShowsEveryTypedValueAgainAndChangesNothing()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var id = await OneAsync(db, """SELECT "Id"::text FROM "AcquisitionProfiles" WHERE "Name" = 'Made-up edit profile'""");
        var version = await OneAsync(db, $"""SELECT "Version"::text FROM "AcquisitionProfiles" WHERE "Id" = {id}""");

        var (status, body, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/" + id, admin, true, Fields(version, "", ("minscore", "-7")).Where(f => f.Item1 != "minscore").Append(("minscore", "-7")).ToArray());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Contains("value=\"-7\"", body);
        Assert.Contains("value=\"Bluray-1080p\" checked", body);
        Assert.Contains("name=\"name\"", body);
        Assert.Equal("Made-up edit profile", await OneAsync(db, $"""SELECT "Name" FROM "AcquisitionProfiles" WHERE "Id" = {id}"""));

        // a pressed move shows the form again with the typed name and saves nothing
        var (moved, movedBody, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/" + id, admin, true, Fields(version, "Made-up typed name", ("qmove", "Bluray-1080p:down")));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, moved);
        Assert.Contains("value=\"Made-up typed name\"", movedBody);
        Assert.Equal("Made-up edit profile", await OneAsync(db, $"""SELECT "Name" FROM "AcquisitionProfiles" WHERE "Id" = {id}"""));

        // upgrades without a quality to stop at are refused the same way
        var (noCutoff, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/" + id, admin, true, Fields(version, "Made-up kept name").Where(f => f.Item1 != "cutoff").Append(("cutoff", "")).ToArray());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noCutoff);
        await app.StopAsync();
    }

    [Fact]
    public async Task ACreateNeedsTheTokenAndMakesTheProfile()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var fields = Fields("", "Made-up new profile").Where(f => f.Item1 != "version").ToArray();

        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/new?kind=Movie", admin, false, fields);
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("0", await OneAsync(db, """SELECT count(*)::text FROM "AcquisitionProfiles" WHERE "Name" = 'Made-up new profile'"""));
        var (saved, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/new?kind=Movie", admin, true, fields);
        Assert.Equal(HttpStatusCode.SeeOther, saved);
        Assert.Equal("1", await OneAsync(db, """SELECT count(*)::text FROM "AcquisitionProfiles" WHERE "Name" = 'Made-up new profile'"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task DeleteAsksFirstAndDeletesAnUnusedProfileWithTheToken()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var id = await OneAsync(db, """SELECT "Id"::text FROM "AcquisitionProfiles" WHERE "Name" = 'Made-up edit profile'""");
        var version = await OneAsync(db, $"""SELECT "Version"::text FROM "AcquisitionProfiles" WHERE "Id" = {id}""");
        var defaultId = await OneAsync(db, """SELECT "AcquisitionProfileId"::text FROM "AcquisitionProfileDefaults" WHERE "AcquisitionMediaKindId" = 1""");

        // the question deletes nothing
        var (askStatus, ask) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/" + id + "/delete", admin);
        Assert.Equal(HttpStatusCode.OK, askStatus);
        Assert.Contains("Made-up edit profile löschen?", ask);
        Assert.Contains("confirm-form", ask);
        Assert.Equal("1", await OneAsync(db, $"""SELECT count(*)::text FROM "AcquisitionProfiles" WHERE "Id" = {id}"""));

        // a default profile has no question to confirm
        var (_, defaultAsk) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/" + defaultId + "/delete", admin);
        Assert.DoesNotContain("confirm-form", defaultAsk);

        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/" + id + "/delete", admin, false, ("version", version));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("1", await OneAsync(db, $"""SELECT count(*)::text FROM "AcquisitionProfiles" WHERE "Id" = {id}"""));

        var (status, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/" + id + "/delete", admin, true, ("version", version));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/admin/profiles", location);
        Assert.Equal("0", await OneAsync(db, $"""SELECT count(*)::text FROM "AcquisitionProfiles" WHERE "Id" = {id}"""));
        await app.StopAsync();
    }
}
