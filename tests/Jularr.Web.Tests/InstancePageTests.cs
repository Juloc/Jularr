using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class InstancePageTests
{
    // values the page does not show: they must stay exactly as they are
    private const string Seed = """
        UPDATE "InstanceSettings" SET "Name" = 'Made-up home', "BackupIntervalHours" = 7, "BackupKeep" = 9, "LibraryScanIntervalHours" = 5, "ProviderSyncIntervalMinutes" = 11,
            "WantedSearchIntervalMinutes" = 13, "PublicUrl" = 'https://example.com/' WHERE "Id" = 1;
        """;

    private const string Hidden = """SELECT "BackupIntervalHours" || '|' || "BackupKeep" || '|' || "LibraryScanIntervalHours" || '|' || "ProviderSyncIntervalMinutes" || '|' || "WantedSearchIntervalMinutes" || '|' || "PublicUrl" || '|' || "TrustedProxies"::text FROM "InstanceSettings" WHERE "Id" = 1""";

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    private static async Task<(HttpStatusCode Status, string Body, string? Location)> PostAsync(WebApplication app, string session, bool token, params (string Name, string Value)[] fields)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/admin/settings");
        request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + session);
        request.Headers.Add("Origin", "http://localhost");
        request.Headers.Host = "localhost";
        request.Headers.Add("Accept-Language", "de");
        if (token) request.Headers.Add(RequestChecks.Header, "1");
        request.Content = new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)));
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(), response.Headers.Location?.ToString());
    }

    private static (string, string)[] Form(string version, string locale, string name, string collection = "50") =>
    [
        ("version", version), ("name", name), ("locale", locale), ("confirm_sources", "1"), ("subtitles", "en, de"), ("collection_limit", collection), ("unit_group_limit", "40"),
        ("cache_megabytes", "100"), ("cache_works", "20"), ("history_days", "30"), ("history_megabytes", "500"),
    ];

    [Fact]
    public async Task AdminSeesOnlyTheSettingsThatStayAndAMemberIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/settings", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("value=\"Made-up home\"", body);
        Assert.Contains("Allgemein", body);
        Assert.Contains("Grenzen", body);
        Assert.Contains("Zwischenspeicher", body);
        Assert.Contains("Verlauf", body);
        // the tab row of Settings
        Assert.Contains("href=\"/admin/settings/features\"", body);
        // what moved elsewhere is not shown
        Assert.DoesNotContain("example.com", body);
        Assert.DoesNotContain("name=\"public", body);
        Assert.DoesNotContain("name=\"backup", body);
        Assert.DoesNotContain("name=\"proxies", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/settings", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Made-up home", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task APostNeedsTheTokenAndAMemberCannotPost()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        var version = await OneAsync(db, """SELECT "Version"::text FROM "InstanceSettings" WHERE "Id" = 1""");
        var locale = await OneAsync(db, """SELECT "UiLocaleId"::text FROM "InstanceSettings" WHERE "Id" = 1""");

        var (noToken, _, _) = await PostAsync(app, admin, false, Form(version, locale, "Made-up other"));
        Assert.NotEqual(HttpStatusCode.SeeOther, noToken);
        var (byMember, _, _) = await PostAsync(app, member, true, Form(version, locale, "Made-up other"));
        Assert.NotEqual(HttpStatusCode.SeeOther, byMember);
        Assert.Equal("Made-up home", await OneAsync(db, """SELECT "Name" FROM "InstanceSettings" WHERE "Id" = 1"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task ASaveChangesTheShownFieldsAndKeepsTheHiddenSettingsExactly()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var before = await OneAsync(db, Hidden);
        var version = await OneAsync(db, """SELECT "Version"::text FROM "InstanceSettings" WHERE "Id" = 1""");
        var locale = await OneAsync(db, """SELECT "UiLocaleId"::text FROM "InstanceSettings" WHERE "Id" = 1""");

        var (status, _, location) = await PostAsync(app, admin, true, Form(version, locale, "Made-up other"));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/admin/settings", location);
        Assert.Equal("Made-up other", await OneAsync(db, """SELECT "Name" FROM "InstanceSettings" WHERE "Id" = 1"""));
        Assert.Equal("50", await OneAsync(db, """SELECT "CollectionLimit"::text FROM "InstanceSettings" WHERE "Id" = 1"""));
        Assert.Equal("30", await OneAsync(db, """SELECT "HistoryRetentionDays"::text FROM "InstanceSettings" WHERE "Id" = 1"""));
        Assert.Equal(before, await OneAsync(db, Hidden));
        Assert.StartsWith("7|9|5|11|13|https://example.com/|", await OneAsync(db, Hidden));
        await app.StopAsync();
    }

    [Fact]
    public async Task AnInvalidValueIsRefusedShownAgainAtItsFieldAndNothingIsSaved()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var version = await OneAsync(db, """SELECT "Version"::text FROM "InstanceSettings" WHERE "Id" = 1""");
        var locale = await OneAsync(db, """SELECT "UiLocaleId"::text FROM "InstanceSettings" WHERE "Id" = 1""");

        var (status, body, _) = await PostAsync(app, admin, true, Form(version, locale, "Typed name", "0"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Contains("value=\"Typed name\"", body);
        Assert.Contains("Außerhalb des erlaubten Bereichs", body);
        Assert.Equal("Made-up home", await OneAsync(db, """SELECT "Name" FROM "InstanceSettings" WHERE "Id" = 1"""));
        Assert.Equal(version, await OneAsync(db, """SELECT "Version"::text FROM "InstanceSettings" WHERE "Id" = 1"""));
        await app.StopAsync();
    }
}
