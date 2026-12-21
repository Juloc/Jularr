using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class WantedPageTests
{
    // a made-up film that is wanted and has no file (Missing), and a made-up series (id 502) with a file that could be better
    private const string Seed = """
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (701, 1, 'A Made-Up Wanted Film');
        INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (801, 701);
        """;

    [Fact]
    public async Task AdminSeesTheMissingTitleInItsViewNotInUpgradeAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/wanted", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("A Made-Up Wanted Film", body);
        Assert.Contains("href=\"/works/701\"", body);
        Assert.Contains("Fehlt", body);
        Assert.Contains("Besser möglich", body);
        Assert.Contains("/admin/wanted/search/801", body);
        Assert.Contains("/admin/wanted/search-all", body);
        Assert.Contains("/Admin/Wanted/801/Search", body);
        Assert.DoesNotContain("<style", body);

        var (upgradeStatus, upgrade) = await DownloadsPageTests.GetAsync(app, "/admin/wanted?view=upgrade", admin);
        Assert.Equal(HttpStatusCode.OK, upgradeStatus);
        Assert.DoesNotContain("A Made-Up Wanted Film", upgrade);
        Assert.Contains("Nichts muss besser werden", upgrade);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/wanted", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("A Made-Up Wanted Film", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheSearchDoorsNeedTheTokenAndQueueForTheAdminOnly()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        // a post without the form's token is not accepted
        using (var client = app.GetTestClient())
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/admin/wanted/search-all");
            request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + admin);
            request.Headers.Add("Origin", "http://localhost");
            request.Headers.Host = "localhost";
            request.Content = new FormUrlEncodedContent([]);
            using var response = await client.SendAsync(request);
            Assert.NotEqual(HttpStatusCode.SeeOther, response.StatusCode);
        }

        // a member cannot post
        var (denied, _, _) = await DownloadsPageTests.PostAsync(app, "/admin/wanted/search/801", member, ("work", "701"));
        Assert.NotEqual(HttpStatusCode.SeeOther, denied);

        // the admin's search of one title leads back to the view; the title is queued as a search run
        var (searched, _, back) = await DownloadsPageTests.PostAsync(app, "/admin/wanted/search/801", admin, ("work", "701"), ("next", "/admin/wanted?view=upgrade&page=2"));
        Assert.Equal(HttpStatusCode.SeeOther, searched);
        Assert.Equal("/admin/wanted?view=upgrade&page=2", back);

        // "Search all" makes every target that is not paused due now
        await db.ExecAsync("""UPDATE "WantedItems" SET "NextSearchAt" = now() + interval '1 day' WHERE "Id" = 801""");
        var (all, _, allBack) = await DownloadsPageTests.PostAsync(app, "/admin/wanted/search-all", admin, ("next", "/admin/wanted"));
        Assert.Equal(HttpStatusCode.SeeOther, all);
        Assert.Equal("/admin/wanted", allBack);
        Assert.Equal(["true"], await db.ColumnAsync("""SELECT ("NextSearchAt" IS NULL)::text FROM "WantedItems" WHERE "Id" = 801"""));
        await app.StopAsync();
    }
}
