using System.Net;

namespace Jularr.Web.Tests;

// "Belongs to it" on the tab of similar titles, and linking and unlinking with the right to curate.
public sealed class TitleRelatedTests
{
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'Franchises');
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (811, 1, 'First Part'), (812, 1, 'Second Part'), (813, 1, 'Third Part');
        INSERT INTO "WorkTitles" ("WorkId", "Title", "IsManual") SELECT "Id", "CanonicalTitle", TRUE FROM "Works";
        INSERT INTO "WorkRelations" ("Id", "WorkId", "RelatedWorkId", "WorkRelationTypeId", "SourceKey") VALUES (41, 811, 812, 1, 'manual');
        INSERT INTO "WorkEditions" ("WorkId") SELECT "Id" FROM "Works";
        INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT "WorkId", "WorkId", "Id" FROM "WorkEditions";
        INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") SELECT "Id", "Id", "Id", 1 FROM "Works";
        INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") VALUES ('Made-Up Mount', 3, '/srv/made-up', FALSE);
        INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") SELECT 1, 'Made-Up Films', 1, "Id", 'films' FROM "StorageMounts";
        INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") SELECT 1, "Id" || '.mkv', 100, now(), now(), "Id" FROM "MediaAssets";
        """;

    private static async Task<(Microsoft.AspNetCore.Builder.WebApplication App, string Admin, string Member)> StartAsync(TestDatabase db)
    {
        await JularrSchema.InstallAsync(db);
        var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        await db.ExecAsync(Seed);
        return (app, admin, member);
    }

    private static async Task<string> Page(Microsoft.AspNetCore.Builder.WebApplication app, string token, string path)
    {
        var (status, body) = await DownloadsPageTests.GetAsync(app, path, token);
        Assert.True(status == HttpStatusCode.OK, path + ": " + status);
        return WebUtility.HtmlDecode(body);
    }

    [Fact]
    public async Task AMemberSeesWhatBelongsToATitleAndCannotChangeIt()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, _, member) = await StartAsync(db);
        await using var owner = app;

        var page = await Page(app, member, "/title/811?tab=like");
        Assert.Contains("Gehört dazu", page);
        Assert.Contains("Fortsetzung", page);
        Assert.Contains("Second Part", page);
        Assert.DoesNotContain("/title-relation/811", page);
        // the other side of the relation reads the inverse; a title with none has no row
        Assert.Contains("Vorgänger", await Page(app, member, "/title/812?tab=like"));
        Assert.DoesNotContain("Gehört dazu", await Page(app, member, "/title/813?tab=like"));

        Assert.Equal(HttpStatusCode.Forbidden, (await DownloadsPageTests.GetAsync(app, "/title-relation/811", member)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await DownloadsPageTests.GetAsync(app, "/title-relation/811/41/delete", member)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await DownloadsPageTests.PostAsync(app, "/title-relation/811", member, ("work", "813"), ("kind", "Sequel"))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await DownloadsPageTests.PostAsync(app, "/title-relation/811/41/delete", member)).Status);
        Assert.Equal(["1"], await db.ColumnAsync("""SELECT count(*)::text FROM "WorkRelations" WHERE NOT "IsSuppressed" """));
        await app.StopAsync();
    }

    [Fact]
    public async Task TheOwnerLinksATitleFromTheLibraryAndTakesItOutAgain()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, _) = await StartAsync(db);
        await using var owner = app;

        var page = await Page(app, admin, "/title/811?tab=like");
        Assert.Contains("href=\"/title-relation/811\"", page);
        Assert.Contains("href=\"/title-relation/811/41/delete\"", page);
        Assert.Contains("Third Part", await Page(app, admin, "/title-relation/811?q=third"));
        Assert.Contains("Kein Titel gefunden", await Page(app, admin, "/title-relation/811?q=nowhere"));
        // never itself
        Assert.DoesNotContain("value=\"811\"", await Page(app, admin, "/title-relation/811?q=first"));

        Assert.Equal(HttpStatusCode.BadRequest, (await DownloadsPageTests.PostAsync(app, "/title-relation/811", admin, ("work", "813"), ("kind", "Nonsense"))).Status);
        Assert.Equal(HttpStatusCode.SeeOther, (await DownloadsPageTests.PostAsync(app, "/title-relation/811", admin, ("work", "813"), ("kind", "Adaptation"))).Status);
        Assert.Contains("Verfilmung", await Page(app, admin, "/title/811?tab=like"));

        Assert.Contains("Second Part", await Page(app, admin, "/title-relation/811/41/delete"));
        Assert.Equal(HttpStatusCode.SeeOther, (await DownloadsPageTests.PostAsync(app, "/title-relation/811/41/delete", admin)).Status);
        Assert.DoesNotContain("/title-relation/811/41/delete", await Page(app, admin, "/title/811?tab=like"));
        await app.StopAsync();
    }
}
