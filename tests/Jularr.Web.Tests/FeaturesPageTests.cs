using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class FeaturesPageTests
{
    private const string Path = "/admin/settings/features";

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    // a post with or without the form's token (the session's, sent as the header)
    private static async Task<(HttpStatusCode Status, string Body, string? Location)> PostAsync(WebApplication app, string session, bool token, IEnumerable<(string Name, string Value)> fields)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, Path);
        request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + session);
        request.Headers.Add("Origin", "http://localhost");
        request.Headers.Host = "localhost";
        request.Headers.Add("Accept-Language", "de");
        if (token) request.Headers.Add(RequestChecks.Header, "1");
        request.Content = new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)));
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(), response.Headers.Location?.ToString());
    }

    // the whole form as the page shows it now (every switch as it is, with its version), with the named switches changed ("m.Key" or "t.Key")
    private static async Task<List<(string Name, string Value)>> FormAsync(TestDatabase db, params (string Name, bool On)[] change)
    {
        var fields = new List<(string, string)>();
        foreach (var row in await db.ColumnAsync("""SELECT "Key" || '|' || "Version" || '|' || "IsEnabled" FROM "InstanceModules" ORDER BY "Id" """)) Add(fields, "m.", "mv.", row);
        foreach (var row in await db.ColumnAsync("""SELECT "Key" || '|' || "Version" || '|' || "IsEnabled" FROM "MediaCategories" ORDER BY "Position" """)) Add(fields, "t.", "tv.", row);
        foreach (var (name, on) in change)
        {
            fields.RemoveAll(f => f.Item1 == name);
            if (on) fields.Add((name, "1"));
        }

        return fields;

        static void Add(List<(string, string)> fields, string switchName, string versionName, string row)
        {
            var part = row.Split('|');
            fields.Add((versionName + part[0], part[1]));
            if (part[2] == "true") fields.Add((switchName + part[0], "1"));
        }
    }

    [Fact]
    public async Task AdminSeesTheMediaTypesAndTheModulesByAreaWithNeedsAsLinksAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, Path, admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Medienarten", body);
        Assert.Contains("name=\"t.Movie\"", body);
        Assert.Contains("name=\"m.Playback\"", body);
        Assert.Contains("Wiedergabe", body);
        // Playback needs the Library: a link to the Library's switch, which has that address
        Assert.Contains("href=\"#m_Library\"", body);
        Assert.Contains("id=\"m_Library\"", body);
        // the tab row of Settings, with this page current
        Assert.Contains("href=\"/admin/settings\"", body);
        Assert.Contains("href=\"/admin/settings/features\"", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, Path, member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("name=\"m.Playback\"", memberBody);
        var (memberPost, _, _) = await PostAsync(app, member, true, await FormAsync(db, ("m.Playback", false)));
        Assert.NotEqual(HttpStatusCode.SeeOther, memberPost);
        Assert.Equal("true", await OneAsync(db, """SELECT "IsEnabled"::text FROM "InstanceModules" WHERE "Key" = 'Playback'"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task APostWithoutTheTokenChangesNothing()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, _, _) = await PostAsync(app, admin, false, await FormAsync(db, ("m.Playback", false), ("t.Game", false)));
        Assert.NotEqual(HttpStatusCode.SeeOther, status);
        Assert.Equal("true", await OneAsync(db, """SELECT "IsEnabled"::text FROM "InstanceModules" WHERE "Key" = 'Playback'"""));
        Assert.Equal("true", await OneAsync(db, """SELECT "IsEnabled"::text FROM "MediaCategories" WHERE "Key" = 'Game'"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task OneSaveChangesAMediaTypeAndAModuleTogether()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, _, location) = await PostAsync(app, admin, true, await FormAsync(db, ("t.Game", false), ("m.Statistics", false)));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal(Path, location);
        Assert.Equal("false", await OneAsync(db, """SELECT "IsEnabled"::text FROM "MediaCategories" WHERE "Key" = 'Game'"""));
        Assert.Equal("false", await OneAsync(db, """SELECT "IsEnabled"::text FROM "InstanceModules" WHERE "Key" = 'Statistics'"""));
        // what was not touched stays
        Assert.Equal("true", await OneAsync(db, """SELECT "IsEnabled"::text FROM "InstanceModules" WHERE "Key" = 'Playback'"""));
        Assert.Equal("true", await OneAsync(db, """SELECT "IsEnabled"::text FROM "MediaCategories" WHERE "Key" = 'Movie'"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task ARefusedCombinationChangesNothingAndShowsTheFormAgainWithTheTypedState()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        // the Library off while Playback (which needs it) stays on, and a media type off beside it
        var (status, body, _) = await PostAsync(app, admin, true, await FormAsync(db, ("m.Library", false), ("t.Game", false)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Contains("Es wurde nichts gespeichert", body);
        // the typed state is shown again: Library and Game off, Playback on
        Assert.Matches("name=\"m.Playback\"[^>]*checked", body);
        Assert.DoesNotMatch("name=\"m.Library\"[^>]*checked", body);
        Assert.DoesNotMatch("name=\"t.Game\"[^>]*checked", body);
        Assert.Equal("true", await OneAsync(db, """SELECT "IsEnabled"::text FROM "InstanceModules" WHERE "Key" = 'Library'"""));
        Assert.Equal("true", await OneAsync(db, """SELECT "IsEnabled"::text FROM "MediaCategories" WHERE "Key" = 'Game'"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task SignUpHasNoSwitchHereALinkToTheInstallationAndTheModuleStaysAsItIs()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        await db.ColumnAsync("""UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Registration' RETURNING "Key" """);

        var (_, body) = await DownloadsPageTests.GetAsync(app, Path, admin);
        Assert.DoesNotContain("m.Registration", body);
        Assert.Contains("href=\"/settings/installation\"", body);

        var (status, _, _) = await PostAsync(app, admin, true, await FormAsync(db, ("m.Registration", false), ("m.Statistics", false)));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("true", await OneAsync(db, """SELECT "IsEnabled"::text FROM "InstanceModules" WHERE "Key" = 'Registration'"""));
        await app.StopAsync();
    }
}
