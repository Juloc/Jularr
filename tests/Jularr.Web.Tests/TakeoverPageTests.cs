using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class TakeoverPageTests
{
    private const string Seed = """UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Acquisition');""";

    private static async Task<(HttpStatusCode Status, string Body, string? Location)> PostAsync(WebApplication app, string session, bool token, params (string Name, string Value)[] fields)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/admin/sources/takeover");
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
    public async Task AdminSeesStepOneAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/sources/takeover", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Verbinden", body);
        Assert.Contains("name=\"url\"", body);
        Assert.Contains("type=\"password\"", body);
        Assert.DoesNotContain("<style", body);
        // the Takeover tab is the current one and Sources stays marked in the menu
        Assert.Matches("aria-current=\"page\"[^>]*>\\s*(?:<[^>]+>\\s*)*Übernahme", body.ReplaceLineEndings(" "));

        var (refused, other) = await DownloadsPageTests.GetAsync(app, "/admin/sources/takeover", member);
        Assert.NotEqual(HttpStatusCode.OK, refused);
        Assert.DoesNotContain("name=\"url\"", other);
    }

    [Fact]
    public async Task PostWithoutTheTokenIsRefusedAndAnUnreachableAddressShowsStepOneAgain()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        (string, string)[] fields = [("step", "connect"), ("source", "1"), ("url", "http://192.0.2.1:1"), ("key", "made-up-key-123")];

        var (refused, _, _) = await PostAsync(app, admin, false, fields);
        Assert.NotEqual(HttpStatusCode.OK, refused);
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);

        var (status, body, _) = await PostAsync(app, admin, true, fields);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Contains("Die Anwendung ist nicht erreichbar", body);
        Assert.Contains("http://192.0.2.1:1", body);
        Assert.DoesNotContain("made-up-key-123", body);
        Assert.Contains("name=\"step\" value=\"connect\"", body.Replace("\n", " "));
    }
}
