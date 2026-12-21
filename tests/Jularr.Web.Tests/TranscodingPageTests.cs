using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class TranscodingPageTests
{
    // a stored benchmark that proposes VAAPI and seven conversions at once
    private const string Benchmark = """
        INSERT INTO "TranscodeBenchmarks" ("Id", "RanAt", "CpuCores", "BestTranscodeAccelerationTypeId", "RecommendedMaxTranscodes") VALUES (1, now(), 8, 3, 7);
        """;

    private const string Home = "/admin/system/transcoding";

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    // a post with or without the form's token (the session's, sent as the header)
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

    private static (string, string)[] Fields(string version, string acceleration, string max, string buffer = "120", string reconnect = "3") =>
        [("version", version), ("acceleration", acceleration), ("max", max), ("ladder", "1080"), ("ladder", "720"), ("buffer", buffer), ("reconnect", reconnect)];

    private const string Row = """SELECT concat("TranscodeAccelerationTypeId", '/', "MaxTranscodes", '/', "LadderHeights"::text, '/', "BufferSeconds", '/', "ReconnectSeconds", '/', "Version") FROM "TranscodeSettings" """;

    [Fact]
    public async Task AdminSeesTheEncodersBenchmarkAndSettingsAndAMemberIsRefusedOnThePageAndEveryPost()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Benchmark);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        var before = await OneAsync(db, Row);

        var (status, body) = await DownloadsPageTests.GetAsync(app, Home, admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Encoder dieses Servers", body);
        Assert.Contains("Benchmark starten", body);
        Assert.Contains("Vorschlag übernehmen", body);
        Assert.Contains("Gleichzeitige Umwandlungen", body);
        // the tab row of Maintenance, the page's own tab among them
        Assert.Contains("href=\"/admin/system/transcoding\"", body);
        Assert.Contains("href=\"/admin/system\"", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, Home, member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Vorschlag übernehmen", memberBody);
        var version = await OneAsync(db, """SELECT "Version"::text FROM "TranscodeSettings" """);
        var (save, _, _) = await PostAsync(app, Home, member, true, Fields(version, "2", "3"));
        Assert.NotEqual(HttpStatusCode.SeeOther, save);
        var (run, _, _) = await PostAsync(app, Home + "/benchmark", member, true);
        Assert.NotEqual(HttpStatusCode.SeeOther, run);
        var (use, _, _) = await PostAsync(app, Home + "/proposal", member, true);
        Assert.NotEqual(HttpStatusCode.SeeOther, use);
        Assert.Equal(before, await OneAsync(db, Row));
        Assert.Equal("0", await OneAsync(db, """SELECT count(*)::text FROM "Operations" WHERE "OperationTypeId" = 5"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task APostWithoutTheTokenChangesNothing()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Benchmark);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var before = await OneAsync(db, Row);
        var version = await OneAsync(db, """SELECT "Version"::text FROM "TranscodeSettings" """);

        var (save, _, _) = await PostAsync(app, Home, admin, false, Fields(version, "2", "3"));
        var (use, _, _) = await PostAsync(app, Home + "/proposal", admin, false);
        var (run, _, _) = await PostAsync(app, Home + "/benchmark", admin, false);
        Assert.NotEqual(HttpStatusCode.SeeOther, save);
        Assert.NotEqual(HttpStatusCode.SeeOther, use);
        Assert.NotEqual(HttpStatusCode.SeeOther, run);
        Assert.Equal(before, await OneAsync(db, Row));
        await app.StopAsync();
    }

    [Fact]
    public async Task ASaveChangesTheSettingsAndAWrongValueShowsTheTypedValuesAgain()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var version = await OneAsync(db, """SELECT "Version"::text FROM "TranscodeSettings" """);

        var (status, body, _) = await PostAsync(app, Home, admin, true, Fields(version, "2", "99", "200", "5"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Contains("value=\"99\"", body);
        Assert.Contains("value=\"200\"", body);
        Assert.Contains("value=\"5\"", body);
        Assert.DoesNotContain("/200/5/", await OneAsync(db, Row));

        var (saved, _, location) = await PostAsync(app, Home, admin, true, Fields(version, "2", "3", "200", "5"));
        Assert.Equal(HttpStatusCode.SeeOther, saved);
        Assert.Equal(Home, location);
        // acceleration, maximum, ladder, buffer and reconnect changed; the version moved on
        Assert.StartsWith("2/3/{720,1080}/200/5/", await OneAsync(db, Row));

        // a save from the old version is refused and keeps what was stored
        var (stale, staleBody, _) = await PostAsync(app, Home, admin, true, Fields(version, "4", "9"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, stale);
        Assert.Contains("value=\"9\"", staleBody);
        Assert.StartsWith("2/3/", await OneAsync(db, Row));
        await app.StopAsync();
    }

    [Fact]
    public async Task UseProposalWritesExactlyTheProposalAndKeepsTheOtherSettings()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var version = await OneAsync(db, """SELECT "Version"::text FROM "TranscodeSettings" """);
        var (seed, _, _) = await PostAsync(app, Home, admin, true, Fields(version, "2", "3", "200", "5"));
        Assert.Equal(HttpStatusCode.SeeOther, seed);
        var before = await OneAsync(db, Row);

        // no stored result: nothing changes, and the page shows no button
        var (none, _, noneBack) = await PostAsync(app, Home + "/proposal", admin, true);
        Assert.Equal(HttpStatusCode.SeeOther, none);
        Assert.Equal(Home, noneBack);
        Assert.Equal(before, await OneAsync(db, Row));
        var (_, withoutResult) = await DownloadsPageTests.GetAsync(app, Home, admin);
        Assert.DoesNotContain("Vorschlag übernehmen", withoutResult);

        await db.ExecAsync(Benchmark);
        var (_, withResult) = await DownloadsPageTests.GetAsync(app, Home, admin);
        Assert.Contains("Vorschlag übernehmen", withResult);
        var (used, _, location) = await PostAsync(app, Home + "/proposal", admin, true);
        Assert.Equal(HttpStatusCode.SeeOther, used);
        Assert.Equal(Home, location);
        // VAAPI (3) and 7 at once; ladder, buffer and reconnect as they were
        Assert.StartsWith("3/7/{720,1080}/200/5/", await OneAsync(db, Row));
        await app.StopAsync();
    }
}
