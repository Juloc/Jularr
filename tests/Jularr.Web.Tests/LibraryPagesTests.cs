using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class LibraryPagesTests
{
    // one library (id 1) with two files: one present, one missing
    private const string Seed = """
        INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") VALUES ('Made-Up Mount', 3, '/srv/made-up', FALSE);
        INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") SELECT 1, 'Made-Up Films', 1, "Id", 'films' FROM "StorageMounts";
        INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MissingSince") VALUES
            (1, 'Present Film (2001)/present.mkv', 1048576, now(), now(), NULL),
            (1, 'Gone Film (1999)/gone.mkv', 2097152, now(), now(), now());
        """;

    private static async Task<(WebApplication App, string Admin, string Member)> StartAsync(TestDatabase db)
    {
        await JularrSchema.InstallAsync(db);
        var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await db.ExecAsync(Seed);
        return (app, admin, member);
    }

    [Fact]
    public async Task AdminSeesTheLibraryWithItsFiguresAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member) = await StartAsync(db);
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/libraries", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Made-Up Films", body);
        Assert.Contains("Made-Up Mount / films", body);
        Assert.Contains("href=\"/admin/libraries/files?root=1\"", body);
        // Scan is a button of the row, not an entry of a menu
        Assert.Contains("action=\"/admin/libraries/scan/1\"", body);
        Assert.DoesNotContain("Weitere Aktionen für diese Zeile", body);
        Assert.Contains("href=\"/Admin/Library\"", body);
        Assert.Contains("Bibliotheken", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/libraries", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Made-Up Films", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task ScanNeedsTheTokenAndTheAdminAndQueuesOneScan()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member) = await StartAsync(db);
        await using var owner = app;
        const string Count = "SELECT count(*)::text FROM \"Operations\"";
        var before = await db.ColumnAsync(Count);

        // a post without the form's token changes nothing
        using (var client = app.GetTestClient())
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/admin/libraries/scan/1");
            request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + admin);
            request.Headers.Add("Origin", "http://localhost");
            request.Headers.Host = "localhost";
            request.Content = new FormUrlEncodedContent([]);
            using var response = await client.SendAsync(request);
            Assert.NotEqual(HttpStatusCode.SeeOther, response.StatusCode);
        }
        Assert.Equal(before, await db.ColumnAsync(Count));

        var (denied, _, _) = await DownloadsPageTests.PostAsync(app, "/admin/libraries/scan/1", member);
        Assert.Equal(HttpStatusCode.Forbidden, denied);
        Assert.Equal(before, await db.ColumnAsync(Count));

        var (started, _, back) = await DownloadsPageTests.PostAsync(app, "/admin/libraries/scan/1", admin);
        Assert.Equal(HttpStatusCode.SeeOther, started);
        Assert.Equal("/admin/libraries", back);
        Assert.NotEqual(before, await db.ColumnAsync(Count));
        await app.StopAsync();
    }

    [Fact]
    public async Task FilesFilterMissingShowsTheOneMissingFileAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member) = await StartAsync(db);
        await using var owner = app;

        var (_, all) = await DownloadsPageTests.GetAsync(app, "/admin/libraries/files", admin);
        Assert.Contains("present.mkv", all);
        Assert.Contains("gone.mkv", all);

        var (status, missing) = await DownloadsPageTests.GetAsync(app, "/admin/libraries/files?state=missing", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("gone.mkv", missing);
        Assert.DoesNotContain("present.mkv", missing);

        var (_, found) = await DownloadsPageTests.GetAsync(app, "/admin/libraries/files?q=present&root=1", admin);
        Assert.Contains("present.mkv", found);
        Assert.DoesNotContain("gone.mkv", found);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/libraries/files", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("gone.mkv", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task FilesStatesAreAUnionTheFiltersAnIntersectionAndACrossDropsOnlyItsOwn()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, _) = await StartAsync(db);
        await using var owner = app;
        await db.ExecAsync("""
            INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") SELECT 2, 'Made-Up Series', 2, "Id", 'series' FROM "StorageMounts";
            INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MissingSince") VALUES (2, 'Other Show/other.mkv', 1, now(), now(), now());
            """);

        var (_, both) = await DownloadsPageTests.GetAsync(app, "/admin/libraries/files?state=present&state=missing", admin);
        Assert.Contains("present.mkv", both);
        Assert.Contains("gone.mkv", both);
        Assert.Contains("other.mkv", both);

        var (_, one) = await DownloadsPageTests.GetAsync(app, "/admin/libraries/files?root=1&state=missing", admin);
        Assert.Contains("gone.mkv", one);
        Assert.DoesNotContain("present.mkv", one);
        Assert.DoesNotContain("other.mkv", one);
        // the x of the library keeps the state, the x of the state keeps the library
        Assert.Contains("href=\"/admin/libraries/files?state=missing\"", one);
        Assert.Contains("href=\"/admin/libraries/files?root=1\"", one);

        var (_, two) = await DownloadsPageTests.GetAsync(app, "/admin/libraries/files?root=1&root=2&state=missing", admin);
        Assert.Contains("gone.mkv", two);
        Assert.Contains("other.mkv", two);
        Assert.DoesNotContain("present.mkv", two);

        var (_, unknown) = await DownloadsPageTests.GetAsync(app, "/admin/libraries/files?state=all&root=999", admin);
        Assert.Contains("present.mkv", unknown);
        Assert.Contains("gone.mkv", unknown);

        var (_, none) = await DownloadsPageTests.GetAsync(app, "/admin/libraries/files?q=nothing-like-it&state=missing", admin);
        Assert.Contains("name=\"state\"", none);
        Assert.Contains("Keine Treffer", none);
        Assert.Contains("Filter zurücksetzen", none);
        await app.StopAsync();
    }
}
