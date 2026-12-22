using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class RenamePageTests
{
    // one library with a kept plan of one rename (a made-up fingerprint of 64 hex digits: the plan of the files themselves is another one)
    private const string Seed = """
        INSERT INTO "LibraryRenamePlans" ("Id", "Fingerprint", "RenameCount", "BuiltAt") VALUES (1, 'abababababababababababababababababababababababababababababababab', 1, now());
        INSERT INTO "LibraryRenamePlanItems" ("Position", "StoredFileId", "MediaStoredFileId", "LibraryRootId", "LibraryRootName", "RelativePath", "TargetPath")
            VALUES (1, 1, 1, 1, 'Made-Up Films', 'Old Name (2001)/old-name.mkv', 'New Name (2001)/new-name.mkv');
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
    public async Task AdminSeesTheSeededPlanRowAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member) = await StartAsync(db);
        await using var owner = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/libraries/rename", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        // both names are there, the changed part of each marked (base's InlineChange)
        Assert.Contains("class=\"inline-change\"", body);
        Assert.Contains("<mark>Old Name (2001)/old</mark>-name.mkv", body);
        Assert.Contains("<mark>New Name (2001)/new</mark>-name.mkv", body);
        Assert.Contains("Made-Up Films", body);
        Assert.Contains("/admin/libraries/rename/plan", body);
        Assert.Contains("href=\"/Admin/Instance/Naming\"", body);
        // the row has a tick (on) and its id, inside the form that the dock's Apply sends to the question
        Assert.Contains("type=\"checkbox\"", body);
        Assert.Contains("name=\"pick\"", body);
        Assert.Contains("name=\"all\"", body);
        Assert.Contains("checked", body);
        Assert.Contains("action=\"/admin/libraries/rename/apply\"", body);
        // "Plan again" is a page action, before the list, and the text says "du"
        Assert.Contains("action=\"/admin/libraries/rename/plan\"", body);
        Assert.True(body.IndexOf("/admin/libraries/rename/plan", StringComparison.Ordinal) < body.IndexOf("class=\"inline-change\"", StringComparison.Ordinal));
        Assert.Contains("Entferne das", body);
        Assert.DoesNotContain("Entfernen Sie", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/libraries/rename", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("old-name.mkv", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task ApplyAsksFirstNeedsTheTokenAndTheAdminAndRefusesAChangedPlan()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member) = await StartAsync(db);
        await using var owner = app;

        // the question carries the plan's fingerprint and posts to the same address
        var (asked, question) = await DownloadsPageTests.GetAsync(app, "/admin/libraries/rename/apply?fingerprint=abababababababababababababababababababababababababababababababab&count=1", admin);
        Assert.Equal(HttpStatusCode.OK, asked);
        Assert.Contains("name=\"fingerprint\"", question);
        Assert.Contains("abababababababababababababababababababababababababababababababab", question);

        // a post without the form's token is not accepted
        using (var client = app.GetTestClient())
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/admin/libraries/rename/apply");
            request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + admin);
            request.Headers.Add("Origin", "http://localhost");
            request.Headers.Host = "localhost";
            request.Content = new FormUrlEncodedContent([new("fingerprint", "abababababababababababababababababababababababababababababababab")]);
            using var response = await client.SendAsync(request);
            Assert.NotEqual(HttpStatusCode.SeeOther, response.StatusCode);
        }

        var (denied, _, _) = await DownloadsPageTests.PostAsync(app, "/admin/libraries/rename/apply", member, ("fingerprint", "abababababababababababababababababababababababababababababababab"));
        Assert.Equal(HttpStatusCode.Forbidden, denied);

        // the kept plan is not the plan of the files: the service refuses it and nothing moves; the admin lands on the plan again
        var (done, _, back) = await DownloadsPageTests.PostAsync(app, "/admin/libraries/rename/apply", admin, ("fingerprint", "abababababababababababababababababababababababababababababababab"));
        Assert.Equal(HttpStatusCode.SeeOther, done);
        Assert.Equal("/admin/libraries/rename", back);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheQuestionNamesTheTickedCountAndPassesTheUntickedIdOn()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, _) = await StartAsync(db);
        await using var owner = app;
        const string fingerprint = "abababababababababababababababababababababababababababababababab";

        // the row stays ticked: one file moves, nothing is left out
        var (ticked, onBody, _) = await DownloadsPageTests.PostAsync(app, "/admin/libraries/rename/apply", admin, ("step", "ask"), ("fingerprint", fingerprint), ("count", "1"), ("all", "1"), ("pick", "1"));
        Assert.Equal(HttpStatusCode.OK, ticked);
        Assert.Contains("1 Dateien", onBody);
        Assert.DoesNotContain("name=\"skip\" value=\"1\"", onBody);

        // the row is unticked (a browser sends no value for it): no file moves and its id is posted on with the question
        var (unticked, offBody, _) = await DownloadsPageTests.PostAsync(app, "/admin/libraries/rename/apply", admin, ("step", "ask"), ("fingerprint", fingerprint), ("count", "1"), ("all", "1"));
        Assert.Equal(HttpStatusCode.OK, unticked);
        Assert.Contains("0 Dateien", offBody);
        Assert.Contains("name=\"skip\"", offBody);
        Assert.Contains("value=\"1\"", offBody);
        await app.StopAsync();
    }
}
