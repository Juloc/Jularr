using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class RequestReviewPageTests
{
    // one open request (id 1, version 1) of the plain account "ulrich" for a made-up film; the accounts come from PeopleAsync, so this runs after it
    private const string Seed = """
        INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (1, 'A Made-Up Film');
        INSERT INTO "AcquisitionRequests" ("WorkId", "RequestedByAccountId", "UiLocaleId")
            SELECT work."Id", account."Id", locale."Id" FROM "Works" work, "Accounts" account, "UiLocales" locale WHERE account."Username" = 'ulrich' AND locale."Locale" = 'en';
        """;

    private const string StatusOfTheRequest = "SELECT \"AcquisitionRequestStatusTypeId\"::text FROM \"AcquisitionRequests\" WHERE \"Id\" = 1";

    private static async Task<(WebApplication App, string Admin, string Member)> StartAsync(TestDatabase db)
    {
        await JularrSchema.InstallAsync(db);
        var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await db.ExecAsync(Seed);
        return (app, admin, member);
    }

    [Fact]
    public async Task AdminSeesTheOpenRequestWithApproveAndRejectAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member) = await StartAsync(db);
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/requests", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("A Made-Up Film", body);
        Assert.Contains("href=\"/works/1\"", body);
        Assert.Contains("ulrich", body);
        // the filters with their counts, Open first and on
        Assert.Contains("Offen", body);
        Assert.Contains("Abgelehnt", body);
        // one ⋮ on the row holds Approve and Reject
        Assert.Contains("Weitere Aktionen für diese Zeile", body);
        Assert.Contains("/admin/requests/approve/1", body);
        Assert.Contains("/admin/requests/reject/1?version=1", body);
        Assert.DoesNotContain("<style", body);

        // another filter has its own empty state, and no buttons
        var (_, rejected) = await DownloadsPageTests.GetAsync(app, "/admin/requests?state=rejected", admin);
        Assert.Contains("Keine abgelehnten Anfragen", rejected);
        Assert.DoesNotContain("/admin/requests/approve/1", rejected);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/requests", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("A Made-Up Film", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task ApproveNeedsTheTokenAndWorksForTheAdminOnly()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member) = await StartAsync(db);
        await using var owner = app;

        // a post without the form's token changes nothing
        using (var client = app.GetTestClient())
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/admin/requests/approve/1");
            request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + admin);
            request.Headers.Add("Origin", "http://localhost");
            request.Headers.Host = "localhost";
            request.Content = new FormUrlEncodedContent([new KeyValuePair<string, string>("version", "1")]);
            using var response = await client.SendAsync(request);
            Assert.NotEqual(HttpStatusCode.SeeOther, response.StatusCode);
        }
        Assert.Equal(["1"], await db.ColumnAsync(StatusOfTheRequest));

        // a member cannot post either
        var (denied, _, _) = await DownloadsPageTests.PostAsync(app, "/admin/requests/approve/1", member, ("version", "1"));
        Assert.Equal(HttpStatusCode.Forbidden, denied);
        Assert.Equal(["1"], await db.ColumnAsync(StatusOfTheRequest));

        // with the token the request is approved and the page leads back to the list
        var (approved, _, back) = await DownloadsPageTests.PostAsync(app, "/admin/requests/approve/1", admin, ("version", "1"));
        Assert.Equal(HttpStatusCode.SeeOther, approved);
        Assert.Equal("/admin/requests", back);
        Assert.Equal(["2"], await db.ColumnAsync(StatusOfTheRequest));
        await app.StopAsync();
    }

    [Fact]
    public async Task RejectAsksAtAGetAndRejectsAtAPost()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, _) = await StartAsync(db);
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/requests/reject/1?version=1", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Anfrage ablehnen", body);
        Assert.Contains("/admin/requests/reject/1", body);
        Assert.Equal(["1"], await db.ColumnAsync(StatusOfTheRequest));

        var (rejected, _, back) = await DownloadsPageTests.PostAsync(app, "/admin/requests/reject/1", admin, ("version", "1"));
        Assert.Equal(HttpStatusCode.SeeOther, rejected);
        Assert.Equal("/admin/requests", back);
        Assert.Equal(["7"], await db.ColumnAsync(StatusOfTheRequest));
        await app.StopAsync();
    }
}
