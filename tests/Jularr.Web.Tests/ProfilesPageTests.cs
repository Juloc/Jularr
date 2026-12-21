using System.Net;

namespace Jularr.Web.Tests;

public sealed class ProfilesPageTests
{
    // one more profile for movies next to the default one of the schema (a copy of its definition)
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Requests', 'Acquisition');
        WITH created AS (
            INSERT INTO "AcquisitionProfiles" ("Name", "Definition")
            SELECT 'Made-up movie profile', profile."Definition" FROM "AcquisitionProfiles" AS profile
                JOIN "AcquisitionProfileDefaults" AS standard ON standard."AcquisitionProfileId" = profile."Id" AND standard."AcquisitionMediaKindId" = 1
            RETURNING "Id")
        INSERT INTO "AcquisitionProfileMediaKinds" SELECT "Id", 1 FROM created;
        """;

    [Fact]
    public async Task AdminSeesTheProfilesWithTheStarAtTheDefaultAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        var newId = (await db.ColumnAsync("""SELECT "Id"::text FROM "AcquisitionProfiles" WHERE "Name" = 'Made-up movie profile'""")).Single();
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/profiles", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Qualitätsprofile", body);
        Assert.Contains("Made-up movie profile", body);
        Assert.Contains("href=\"/Admin/Acquisition/Profiles/" + newId + "\"", body);
        Assert.Contains("href=\"/Admin/Acquisition/Profiles?new=profile\"", body);
        Assert.Contains("href=\"/admin/profiles/languages\"", body);
        Assert.Contains(" ★", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/profiles", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Made-up movie profile", memberBody);
        var (memberLanguages, _) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/languages", member);
        Assert.NotEqual(HttpStatusCode.OK, memberLanguages);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheLanguagesSaveNeedsTheTokenAndSavesWithIt()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (formStatus, form) = await DownloadsPageTests.GetAsync(app, "/admin/profiles/languages", admin);
        Assert.Equal(HttpStatusCode.OK, formStatus);
        Assert.Contains("name=\"mode\"", form);

        var fields = new[] { ("mode", "2"), ("first", "de"), ("second", "en"), ("original", "1") };
        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/languages", admin, false, fields);
        Assert.NotEqual(HttpStatusCode.OK, refused);
        Assert.NotEqual(HttpStatusCode.Found, refused);
        Assert.NotEqual("de", (await db.ColumnAsync("""SELECT coalesce("MonitoredFirstLanguage", '') FROM "InstanceSettings" WHERE "Id" = 1""")).Single());

        var (saved, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/languages", admin, true, fields);
        Assert.True(saved is HttpStatusCode.Found or HttpStatusCode.SeeOther, saved.ToString());
        Assert.Contains("/admin/profiles/languages", location);
        Assert.Equal("de|en|True|2", (await db.ColumnAsync("""SELECT "MonitoredFirstLanguage" || '|' || "MonitoredSecondLanguage" || '|' || "MonitoredUsesOriginal"::text || '|' || "MonitoredLanguageModeId"::text FROM "InstanceSettings" WHERE "Id" = 1""")).Single().Replace("true", "True"));

        // a fixed chain without a first language is refused and shows the choice again
        var (again, againBody, _) = await RequestRulesPageTests.PostAsync(app, "/admin/profiles/languages", admin, true, ("mode", "2"), ("first", ""), ("second", ""));
        Assert.NotEqual(HttpStatusCode.Found, again);
        Assert.Contains("name=\"mode\"", againBody);
        await app.StopAsync();
    }
}
