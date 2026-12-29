using System.Net;
using Base.Accounts;
using Base.Service;
using Jularr.Backend.Data.Enums.Library;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class NamingPageTests
{
    private const string Seed = """UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Library';""";
    private const string Path = "/admin/settings/naming";

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    private static async Task<(HttpStatusCode Status, string Body, string? Location, string Cookies)> PostAsync(WebApplication app, string session, bool token, params (string Name, string Value)[] fields)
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
        return (response.StatusCode, await response.Content.ReadAsStringAsync(), response.Headers.Location?.ToString(), string.Join("; ", response.Headers.TryGetValues("Set-Cookie", out var set) ? set : []));
    }

    // the movie pattern (type 1) and the music pattern (type 6), each with the version the page would post
    private static async Task<(string MovieVersion, string MusicVersion, string MovieFile, string MusicFile)> CurrentAsync(TestDatabase db) =>
        (await OneAsync(db, """SELECT "Version"::text FROM "NamingPatterns" WHERE "MediaTypeId" = 1 AND "MediaSubtypeId" IS NULL"""),
         await OneAsync(db, """SELECT "Version"::text FROM "NamingPatterns" WHERE "MediaTypeId" = 6 AND "MediaSubtypeId" IS NULL"""),
         await OneAsync(db, """SELECT "Pattern" FROM "NamingPatterns" WHERE "MediaTypeId" = 1 AND "MediaSubtypeId" IS NULL"""),
         await OneAsync(db, """SELECT "Pattern" FROM "NamingPatterns" WHERE "MediaTypeId" = 6 AND "MediaSubtypeId" IS NULL"""));

    [Fact]
    public async Task AdminSeesTheFormWithChipsAndExampleAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, Path, admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("name=\"p1-file\"", body);
        Assert.Contains("name=\"p2-season\"", body);
        Assert.Contains("name=\"s1-colon\"", body);
        Assert.Contains("{Release Group}", body);
        Assert.Contains("Beispiel:", body);
        Assert.Contains("href=\"" + Path + "\"", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, Path, member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("name=\"p1-file\"", memberBody);
        var current = await CurrentAsync(db);
        var (memberPost, _, memberLocation, _) = await PostAsync(app, member, true, ("p1-version", current.MovieVersion), ("p1-file", "{Title} changed"));
        Assert.NotEqual(HttpStatusCode.SeeOther, memberPost);
        Assert.Null(memberLocation);
        Assert.Equal(current.MovieFile, (await CurrentAsync(db)).MovieFile);
        await app.StopAsync();
    }

    [Fact]
    public async Task APostWithoutTheTokenChangesNothing()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var current = await CurrentAsync(db);

        var (status, _, _, _) = await PostAsync(app, admin, false, ("p1-version", current.MovieVersion), ("p1-file", "{Title} ({Year}) {Quality}"));
        Assert.NotEqual(HttpStatusCode.SeeOther, status);
        Assert.Equal(current.MovieFile, (await CurrentAsync(db)).MovieFile);
        await app.StopAsync();
    }

    [Fact]
    public async Task OneSaveChangesThePatternsOfTwoMediaTypesAndLinksToRename()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var current = await CurrentAsync(db);

        var (status, _, location, cookies) = await PostAsync(app, admin, true,
            ("p1-version", current.MovieVersion), ("p1-folder", "Made-up films/{Title} ({Year})"), ("p1-file", "{Title} ({Year}) {Quality} {Release Group}"),
            ("p6-version", current.MusicVersion), ("p6-folder", "Made-up music/{Artist}/{Album}"), ("p6-file", "{Track:00} {Track Title} {Release Group}"));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal(Path, location);
        Assert.Equal("Made-up films/{Title} ({Year})/{Title} ({Year}) {Quality} {Release Group}", await OneAsync(db, """SELECT "Pattern" FROM "NamingPatterns" WHERE "MediaTypeId" = 1 AND "MediaSubtypeId" IS NULL"""));
        Assert.Equal("Made-up music/{Artist}/{Album}/{Track:00} {Track Title} {Release Group}", await OneAsync(db, """SELECT "Pattern" FROM "NamingPatterns" WHERE "MediaTypeId" = 6 AND "MediaSubtypeId" IS NULL"""));

        // the hint after the redirect carries the link to the Rename page
        Assert.Contains("/admin/libraries/rename", System.Net.WebUtility.UrlDecode(cookies));
        await app.StopAsync();
    }

    [Fact]
    public async Task AnInvalidPatternIsRefusedNothingIsSavedAndTheTypedValueIsShownAgain()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var current = await CurrentAsync(db);

        // a good change for movies and a wrong one for music (an unknown placeholder): neither is saved
        var (status, body, _, _) = await PostAsync(app, admin, true,
            ("p1-version", current.MovieVersion), ("p1-file", "{Title} ({Year}) {Quality} Typed good"),
            ("p6-version", current.MusicVersion), ("p6-file", "{Track Title} {NoSuchThing}"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Contains("value=\"{Track Title} {NoSuchThing}\"", body);
        Assert.Contains("Typed good", body);
        Assert.Contains("Platzhalter", body);
        var after = await CurrentAsync(db);
        Assert.Equal(current.MovieFile, after.MovieFile);
        Assert.Equal(current.MusicFile, after.MusicFile);
        await app.StopAsync();
    }

    [Fact]
    public void EveryChipIsAKnownPlaceholder()
    {
        foreach (var token in Jularr.Web.Pages.NamingPage.Tokens.Values.SelectMany(x => x)) Assert.Contains(token, NamingTokens.Supported);
    }
}
