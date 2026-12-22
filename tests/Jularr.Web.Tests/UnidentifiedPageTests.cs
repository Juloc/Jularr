using System.Net;

namespace Jularr.Web.Tests;

public sealed class UnidentifiedPageTests
{
    // one library with one file that belongs to no work (a made-up name the path parser reads as a film)
    private const string Seed = """
        INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") VALUES ('Made-Up Mount', 3, '/media', FALSE);
        INSERT INTO "LibraryRoots" ("Name", "MediaTypeId", "StorageMountId", "RelativePath") SELECT 'Made-Up Films', 1, "Id", 'films' FROM "StorageMounts";
        INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt")
            SELECT "Id", 'Made Up Folder/Some Made-Up Film (2001).mkv', 1500000000, now(), now() FROM "LibraryRoots";
        """;

    private static async Task<(Microsoft.AspNetCore.Builder.WebApplication App, string Admin, string Member)> StartAsync(TestDatabase db, bool seed)
    {
        await JularrSchema.InstallAsync(db);
        if (seed) await db.ExecAsync(Seed);
        var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        return (app, admin, member);
    }

    [Fact]
    public async Task AdminSeesTheFileWithAssignAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member) = await StartAsync(db, true);
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/works/unidentified", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Nicht erkannt", body);
        Assert.Contains("Some Made-Up Film (2001).mkv", body);
        Assert.Contains("Made Up Folder", body);
        Assert.Contains("Made-Up Films", body);
        Assert.Contains("Vorhanden", body);
        Assert.Contains("href=\"/Admin/Library/Unmatched?find=1\"", body);
        Assert.Contains("Zuordnen", body);
        // Assign stands in the row itself, no menu
        Assert.DoesNotContain("Weitere Aktionen für diese Zeile", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/works/unidentified", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Some Made-Up Film", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task WithNoFileWithoutAWorkTheEmptyStateShows()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, _) = await StartAsync(db, false);
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/works/unidentified", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Jede Datei gehört zu einem Titel", body);
        Assert.DoesNotContain("Zuordnen", body);
        await app.StopAsync();
    }
}
