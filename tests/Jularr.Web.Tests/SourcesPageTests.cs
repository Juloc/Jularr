using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class SourcesPageTests
{
    // one made-up Newznab indexer (type 1, role Search) with a limit, one subtitle provider (type 7, role Subtitles)
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Acquisition');
        INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl", "IsEnabled", "Priority", "QueryLimit") VALUES (11, 'Made-up indexer', 1, 'https://indexer.example.com', TRUE, 7, 100);
        INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl", "IsEnabled", "ProtectedApiKey") VALUES (12, 'Made-up subtitle provider', 7, 'https://subs.example.com', FALSE, '\x6d61'::bytea);
        """;

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    private static async Task<(HttpStatusCode Status, string? Location)> PostAsync(WebApplication app, string path, string session, bool token)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + session);
        request.Headers.Add("Origin", "http://localhost");
        request.Headers.Host = "localhost";
        if (token) request.Headers.Add(RequestChecks.Header, "1");
        request.Content = new FormUrlEncodedContent([]);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task AdminSeesTheSourcesInTheirGroupsAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/sources", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Made-up indexer", body);
        Assert.Contains("Made-up subtitle provider", body);
        Assert.True(body.IndexOf("Indexer", StringComparison.Ordinal) < body.IndexOf("Made-up indexer", StringComparison.Ordinal));
        Assert.Contains("Priorität 7", body);
        Assert.Contains("href=\"/admin/sources/add\"", body);
        Assert.Contains("href=\"/admin/sources/11\"", body);
        Assert.Contains("href=\"/Admin/Acquisition/Takeover\"", body);
        Assert.Contains("AcquisitionConnectionId=11", body);
        Assert.Contains("href=\"/admin/sources/takeover\"", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/sources", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Made-up indexer", memberBody);
        var (memberAdd, _) = await DownloadsPageTests.GetAsync(app, "/admin/sources/add", member);
        Assert.NotEqual(HttpStatusCode.OK, memberAdd);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheAddPickerListsTheCatalogueAndTheDoorNeedsTheTokenToSetUpSources()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync("""UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Acquisition');""");
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (empty, emptyBody) = await DownloadsPageTests.GetAsync(app, "/admin/sources", admin);
        Assert.Equal(HttpStatusCode.OK, empty);
        Assert.Contains("Noch keine Quelle eingerichtet", emptyBody);

        var (pickerStatus, picker) = await DownloadsPageTests.GetAsync(app, "/admin/sources/add", admin);
        Assert.Equal(HttpStatusCode.OK, pickerStatus);
        Assert.Contains("Project Gutenberg", picker);
        Assert.Contains("Aus Prowlarr übernehmen", picker);
        Assert.Contains("href=\"/Admin/Acquisition/Takeover\"", picker);
        Assert.Contains("href=\"/admin/sources/new?type=", picker);
        Assert.Contains("href=\"/admin/sources/takeover\"", picker);

        var (refused, _) = await PostAsync(app, "/admin/sources/add", admin, false);
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("0", await OneAsync(db, """SELECT count(*)::text FROM "AcquisitionConnections" WHERE "AcquisitionConnectionTypeId" = 3"""));

        var (status, location) = await PostAsync(app, "/admin/sources/add", admin, true);
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/admin/sources", location);
        Assert.Equal("1", await OneAsync(db, """SELECT count(*)::text FROM "AcquisitionConnections" WHERE "AcquisitionConnectionTypeId" = 3"""));

        var (_, listed) = await DownloadsPageTests.GetAsync(app, "/admin/sources", admin);
        Assert.Contains("Project Gutenberg", listed);
        await app.StopAsync();
    }
}
