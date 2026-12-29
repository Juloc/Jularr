using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class SchedulePageTests
{
    private const string Path = "/admin/system/schedule";

    private static async Task<int> PausedAsync(TestDatabase db) => int.Parse((await db.ColumnAsync("""SELECT count(*)::text FROM "WorkerJobs" WHERE "IsPaused" """)).Single());

    // a post as the person without the form's token
    private static async Task<HttpStatusCode> PostWithoutTokenAsync(WebApplication app, string session, params (string Name, string Value)[] fields)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, Path);
        request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + session);
        request.Headers.Add("Origin", "http://localhost");
        request.Headers.Host = "localhost";
        request.Content = new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)));
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    [Fact]
    public async Task AdminSeesTheJobsWithTheirIntervalLinksAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, Path, admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Automatisches Backup", body);
        Assert.Contains("Alle pausieren", body);
        Assert.Contains("Jetzt ausführen", body);
        // the tab row of Maintenance, and the backup's interval leads to Backup
        Assert.Contains("href=\"/admin/system/schedule\"", body);
        Assert.Contains("href=\"/admin/system/backup\"", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, Path, member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Automatisches Backup", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task APostNeedsTheTokenAndTheAdminAndPausesOnlyThatJob()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        // no token: nothing changes
        Assert.NotEqual(HttpStatusCode.SeeOther, await PostWithoutTokenAsync(app, admin, ("do", "pause"), ("key", "backup")));
        Assert.Equal(0, await PausedAsync(db));
        // a member cannot pause, run or pause all
        foreach (var fields in new[] { new[] { ("do", "pause"), ("key", "backup") }, new[] { ("do", "run"), ("key", "backup") }, new[] { ("do", "pause_all"), ("key", "") } })
        {
            var (denied, _, _) = await DownloadsPageTests.PostAsync(app, Path, member, fields);
            Assert.Equal(HttpStatusCode.Forbidden, denied);
        }
        Assert.Equal(0, await PausedAsync(db));

        // an unknown job and an unknown action change nothing
        var (unknown, _, _) = await DownloadsPageTests.PostAsync(app, Path, admin, ("do", "pause"), ("key", "noSuchJob"));
        Assert.NotEqual(HttpStatusCode.SeeOther, unknown);
        var (badAction, _, _) = await DownloadsPageTests.PostAsync(app, Path, admin, ("do", "explode"), ("key", "backup"));
        Assert.NotEqual(HttpStatusCode.SeeOther, badAction);
        Assert.Equal(0, await PausedAsync(db));

        // pausing one job pauses only that job; the page then offers Resume and no Run now for it
        var (paused, _, back) = await DownloadsPageTests.PostAsync(app, Path, admin, ("do", "pause"), ("key", "backup"));
        Assert.Equal(HttpStatusCode.SeeOther, paused);
        Assert.Equal(Path, back);
        Assert.Equal(["backup"], await db.ColumnAsync("""SELECT "Key" FROM "WorkerJobs" WHERE "IsPaused" """));
        var (_, page) = await DownloadsPageTests.GetAsync(app, Path, admin);
        Assert.Contains("value=\"resume\"", page);

        // a second post resumes it
        var (resumed, _, _) = await DownloadsPageTests.PostAsync(app, Path, admin, ("do", "resume"), ("key", "backup"));
        Assert.Equal(HttpStatusCode.SeeOther, resumed);
        Assert.Equal(0, await PausedAsync(db));

        // pause all and resume all
        var (all, _, _) = await DownloadsPageTests.PostAsync(app, Path, admin, ("do", "pause_all"));
        Assert.Equal(HttpStatusCode.SeeOther, all);
        Assert.True(await PausedAsync(db) > 10);
        var (_, allPage) = await DownloadsPageTests.GetAsync(app, Path, admin);
        Assert.Contains("Alle fortsetzen", allPage);
        var (back2, _, _) = await DownloadsPageTests.PostAsync(app, Path, admin, ("do", "resume_all"));
        Assert.Equal(HttpStatusCode.SeeOther, back2);
        Assert.Equal(0, await PausedAsync(db));
        await app.StopAsync();
    }

    [Fact]
    public async Task RunNowQueuesAJobThatMayRunAndRefusesOneThatMayNot()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (queued, _, back) = await DownloadsPageTests.PostAsync(app, Path, admin, ("do", "run"), ("key", "health"));
        Assert.Equal(HttpStatusCode.SeeOther, queued);
        Assert.Equal(Path, back);
        // a job of a media server is run by its parent, never alone; a paused job does not run
        var (child, _, _) = await DownloadsPageTests.PostAsync(app, Path, admin, ("do", "run"), ("key", "providerSyncPlex"));
        Assert.NotEqual(HttpStatusCode.SeeOther, child);
        await DownloadsPageTests.PostAsync(app, Path, admin, ("do", "pause"), ("key", "health"));
        var (whilePaused, _, _) = await DownloadsPageTests.PostAsync(app, Path, admin, ("do", "run"), ("key", "health"));
        Assert.NotEqual(HttpStatusCode.SeeOther, whilePaused);
        await app.StopAsync();
    }

    [Fact]
    public async Task AFailedJobSaysWhyInWords()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ColumnAsync("""INSERT INTO "WorkerJobs" ("Key", "LastFinishedAt", "LastResultTypeId", "LastErrorKey") VALUES ('backup', NOW(), 2, 'storage_unavailable') RETURNING "Key" """);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (_, body) = await DownloadsPageTests.GetAsync(app, Path, admin);
        Assert.Contains("Der Speicher ist nicht erreichbar.", body);
        await app.StopAsync();
    }
}
