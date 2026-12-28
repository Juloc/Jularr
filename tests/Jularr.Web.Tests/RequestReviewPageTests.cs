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
        // the states in the filter bar with their counts; Open is the chosen one and can be taken off
        Assert.Contains("Offen (1)", body);
        Assert.Contains("Abgelehnt (0)", body);
        Assert.Contains("href=\"/admin/requests?state=all\"", body);
        // Approve and Reject stand in the row itself, no menu
        Assert.DoesNotContain("Weitere Aktionen für diese Zeile", body);
        Assert.Contains("action=\"/admin/requests/approve/1\"", body);
        Assert.Contains("name=\"version\" value=\"1\"", body);
        Assert.Contains("Genehmigen", body);
        Assert.Contains("/admin/requests/reject/1?version=1", body);
        Assert.DoesNotContain("<style", body);

        // another state matches nothing: the bar stays, with the way back
        var (_, rejected) = await DownloadsPageTests.GetAsync(app, "/admin/requests?state=rejected", admin);
        Assert.Contains("Keine Treffer", rejected);
        Assert.Contains("Filter zurücksetzen", rejected);
        Assert.Contains("name=\"state\"", rejected);
        Assert.DoesNotContain("/admin/requests/approve/1", rejected);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/requests", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("A Made-Up Film", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task AFailedRequestSaysWhyAndARejectedOneIsNoFailure()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, _) = await StartAsync(db);
        await using var owner = app;
        await db.ExecAsync("""
            UPDATE "AcquisitionRequests" SET "AcquisitionRequestStatusTypeId" = 8, "DecidedByAccountId" = "RequestedByAccountId", "DecidedAt" = now();
            """);

        // no stored outcome: the general words
        var (_, bare) = await DownloadsPageTests.GetAsync(app, "/admin/requests?state=running", admin);
        Assert.Contains("Fehlgeschlagen, kein Grund gespeichert", bare);

        // the outcome of the wanted target in words, never the key
        await db.ExecAsync("""
            INSERT INTO "WantedItems" ("WorkId", "LastOutcomeKey") SELECT "WorkId", 'no_candidates' FROM "AcquisitionRequests";
            INSERT INTO "RequestTargets" ("AcquisitionRequestId", "WantedItemId") SELECT request."Id", wanted."Id" FROM "AcquisitionRequests" request JOIN "WantedItems" wanted ON wanted."WorkId" = request."WorkId";
            """);
        var (_, failed) = await DownloadsPageTests.GetAsync(app, "/admin/requests?state=running", admin);
        Assert.Contains("Nichts gefunden", failed);
        Assert.DoesNotContain("no_candidates", failed);
        Assert.Contains("schip fail", failed);

        // a request still searching says what came of it last
        await db.ExecAsync("""UPDATE "AcquisitionRequests" SET "AcquisitionRequestStatusTypeId" = 3;""");
        var (_, stuck) = await DownloadsPageTests.GetAsync(app, "/admin/requests?state=running", admin);
        Assert.Contains("Zuletzt: Nichts gefunden", stuck);
        Assert.DoesNotContain("schip fail", stuck);

        await db.ExecAsync("""UPDATE "AcquisitionRequests" SET "AcquisitionRequestStatusTypeId" = 7;""");
        var (_, rejected) = await DownloadsPageTests.GetAsync(app, "/admin/requests?state=rejected", admin);
        Assert.Contains("schip paused", rejected);
        Assert.DoesNotContain("schip fail", rejected);
        Assert.DoesNotContain("Nichts gefunden", rejected);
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

    [Fact]
    public async Task TwoStatesListTheirUnionTheSearchNarrowsItAndNoChosenStateListsAll()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, _) = await StartAsync(db);
        await using var owner = app;
        // a second request, rejected
        await db.ExecAsync("""
            INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (1, 'Another Made-Up Story');
            INSERT INTO "AcquisitionRequests" ("WorkId", "RequestedByAccountId", "UiLocaleId", "AcquisitionRequestStatusTypeId", "DecidedByAccountId", "DecidedAt")
                SELECT work."Id", request."RequestedByAccountId", request."UiLocaleId", 7, request."RequestedByAccountId", now() FROM "Works" work, "AcquisitionRequests" request
                WHERE work."CanonicalTitle" = 'Another Made-Up Story' AND request."Id" = 1;
            """);

        var (_, open) = await DownloadsPageTests.GetAsync(app, "/admin/requests", admin);
        Assert.DoesNotContain("Another Made-Up Story", open);

        foreach (var address in new[] { "/admin/requests?state=all", "/admin/requests?state=open&state=rejected" })
        {
            var (_, both) = await DownloadsPageTests.GetAsync(app, address, admin);
            Assert.Contains("A Made-Up Film", both);
            Assert.Contains("Another Made-Up Story", both);
        }

        var (_, found) = await DownloadsPageTests.GetAsync(app, "/admin/requests?state=open&state=rejected&q=story", admin);
        Assert.Contains("Another Made-Up Story", found);
        Assert.DoesNotContain("A Made-Up Film", found);
        // the counts follow the search; the x of the state keeps the search and leaves no state chosen
        Assert.Contains("Offen (0)", found);
        Assert.Contains("href=\"/admin/requests?state=all&amp;q=story\"", found);
        await app.StopAsync();
    }
}
