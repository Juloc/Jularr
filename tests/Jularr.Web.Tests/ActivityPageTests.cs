using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class ActivityPageTests
{
    // two failed backups (ids 1 and 2), a running benchmark (3) and a queued media import (4): a task for each group
    private const string Seed = """
        INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId", "FinishedAt") VALUES (3, 4, now()), (3, 4, now());
        INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId", "ProgressPercent", "StartedAt") VALUES (5, 2, 40, now());
        INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId") VALUES (7, 1);
        """;

    [Fact]
    public async Task AdminSeesTheThreeGroupsWithAFailedTaskAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/activity", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Braucht Hilfe", body);
        Assert.Contains("Läuft", body);
        Assert.Contains("Wartet", body);
        Assert.Contains("/activity/retry/1", body);
        Assert.Contains("/activity/dismiss/1", body);
        Assert.Contains("href=\"/admin/system/schedule\"", body);
        // only the failed tasks have buttons; the page needs no style of its own
        Assert.DoesNotContain("/activity/retry/3", body);
        Assert.DoesNotContain("/activity/retry/4", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/activity", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Braucht Hilfe", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task RetryAndDismissNeedTheTokenAndWorkForTheAdminOnly()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        // a post without the form's token changes nothing
        using (var client = app.GetTestClient())
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/activity/dismiss/1");
            request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + admin);
            request.Headers.Add("Origin", "http://localhost");
            request.Headers.Host = "localhost";
            request.Content = new FormUrlEncodedContent([]);
            using var response = await client.SendAsync(request);
            Assert.NotEqual(HttpStatusCode.SeeOther, response.StatusCode);
        }
        Assert.Equal(["1"], await db.ColumnAsync("SELECT count(*)::text FROM \"Operations\" WHERE \"Id\" = 1 AND \"DismissedAt\" IS NULL"));

        // a member cannot post either
        var (denied, _, _) = await DownloadsPageTests.PostAsync(app, "/activity/dismiss/1", member);
        Assert.Equal(HttpStatusCode.Forbidden, denied);
        Assert.Equal(["1"], await db.ColumnAsync("SELECT count(*)::text FROM \"Operations\" WHERE \"Id\" = 1 AND \"DismissedAt\" IS NULL"));

        // with the token: Retry queues the failed backup as a new task, Dismiss puts a failure aside; both lead back to the page
        var (retried, _, back) = await DownloadsPageTests.PostAsync(app, "/activity/retry/1", admin);
        Assert.Equal(HttpStatusCode.SeeOther, retried);
        Assert.Equal("/activity", back);
        Assert.Equal(["1"], await db.ColumnAsync("SELECT count(*)::text FROM \"Operations\" WHERE \"OperationTypeId\" = 3 AND \"OperationStatusTypeId\" = 1"));
        var (dismissed, _, backAgain) = await DownloadsPageTests.PostAsync(app, "/activity/dismiss/2", admin);
        Assert.Equal(HttpStatusCode.SeeOther, dismissed);
        Assert.Equal("/activity", backAgain);
        Assert.Equal(["1"], await db.ColumnAsync("SELECT count(*)::text FROM \"Operations\" WHERE \"Id\" = 2 AND \"DismissedAt\" IS NOT NULL"));
        await app.StopAsync();
    }
}
