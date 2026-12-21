using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class ManualSearchPageTests
{
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Requests', 'Acquisition');
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (711, 1, 'A Made-Up Manual Film');
        INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (811, 711);
        """;

    private static async Task<(HttpStatusCode Status, string Body, string? Location)> PostAsync(WebApplication app, string path, string session, bool token, params (string Name, string Value)[] fields)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + session);
        request.Headers.Add("Origin", "http://localhost");
        request.Headers.Host = "localhost";
        request.Headers.Add("Accept-Language", "de");
        if (token) request.Headers.Add(RequestChecks.Header, "1");
        request.Content = new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)));
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(), response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task AdminSeesTheTitleWithoutSourcesAMemberIsRefusedAnUnknownIdIsNotFound()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/wanted/811/search", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("A Made-Up Manual Film", body);
        Assert.Contains("href=\"/works/711\"", body);
        Assert.Contains("Keine Quelle bedient diesen Titel", body);
        Assert.DoesNotContain("<style", body);

        var (scoped, _) = await DownloadsPageTests.GetAsync(app, "/admin/wanted/811/search?parentUnitNumber=1&unitNumber=2&source=999&quality=x", admin);
        Assert.Equal(HttpStatusCode.OK, scoped);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/wanted/811/search", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("A Made-Up Manual Film", memberBody);

        var (unknown, _) = await DownloadsPageTests.GetAsync(app, "/admin/wanted/99999/search", admin);
        Assert.Equal(HttpStatusCode.NotFound, unknown);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheGrabDoorNeedsTheTokenAndTheBackendRefusesAReleaseItDoesNotKnow()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        const string release = "0123456789abcdef0123456789abcdef";

        var (refused, _, _) = await PostAsync(app, "/admin/wanted/811/search", admin, false, ("do", "grab"), ("id", release));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        var (memberStatus, _, _) = await PostAsync(app, "/admin/wanted/811/search", member, true, ("do", "grab"), ("id", release));
        Assert.NotEqual(HttpStatusCode.SeeOther, memberStatus);
        var (none, _, _) = await PostAsync(app, "/admin/wanted/811/search", admin, true, ("do", "grab"), ("id", "no good!"));
        Assert.NotEqual(HttpStatusCode.SeeOther, none);

        // an old search: nothing is sent, the page comes back with a hint
        var (status, _, location) = await PostAsync(app, "/admin/wanted/811/search", admin, true, ("do", "grab"), ("id", release), ("next", "/admin/wanted/811/search?source=1"));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.StartsWith("/admin/wanted/811/search?source=1", location);
        await app.StopAsync();
    }
}
