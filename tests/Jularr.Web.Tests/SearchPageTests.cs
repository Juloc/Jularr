using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class SearchPageTests
{
    private const string Seed = """UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Requests', 'Acquisition');""";
    private const string NoSources = "Noch keine Quelle kann durchsucht werden";
    private const string UnknownRelease = "0123456789abcdef0123456789abcdef";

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
    public async Task AdminSeesThePageWithoutAQueryAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        // no indexer is set up here, so the empty state says that; the place is in the menu
        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/search", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains(NoSources, body);
        Assert.Contains("href=\"/admin/search\"", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/search", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain(NoSources, memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task AQueryWithoutAnIndexerShowsTheEmptyResultNotAnError()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/search?q=Made-up+title&source=999&cat=5000&quality=x", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains(NoSources, body);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheGrabDoorNeedsTheTokenAndTakesOnlyReleaseIdsTheBackendKnows()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (refused, _, _) = await PostAsync(app, "/admin/search", admin, false, ("do", "grab"), ("id", UnknownRelease));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);

        var (memberStatus, _, _) = await PostAsync(app, "/admin/search", member, true, ("do", "grab"), ("id", UnknownRelease));
        Assert.NotEqual(HttpStatusCode.SeeOther, memberStatus);

        // nothing chosen, an id of the wrong shape, an unknown action: no redirect
        var (none, _, _) = await PostAsync(app, "/admin/search", admin, true, ("do", "grab"), ("id", "not-a-release-id"));
        Assert.NotEqual(HttpStatusCode.SeeOther, none);
        var (wrongAction, _, _) = await PostAsync(app, "/admin/search", admin, true, ("do", "other"), ("id", UnknownRelease));
        Assert.NotEqual(HttpStatusCode.SeeOther, wrongAction);

        // a release the backend does not know (an old search) is not sent; the page comes back with a hint
        var (status, _, location) = await PostAsync(app, "/admin/search", admin, true, ("do", "grab"), ("id", UnknownRelease), ("next", "/admin/search?q=Made-up"));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.StartsWith("/admin/search?q=Made-up", location);
        await app.StopAsync();
    }
}
