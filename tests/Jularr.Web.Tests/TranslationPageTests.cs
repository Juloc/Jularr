using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class TranslationPageTests
{
    private const string Path = "/admin/languages/translation";
    private const string On = """UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Translation';""";

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    // a post with or without the form's token (the session's, sent as the header)
    private static async Task<(HttpStatusCode Status, string Body, string? Location)> PostAsync(WebApplication app, string session, bool token, params (string Name, string Value)[] fields)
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

    private static (string, string)[] Save(string machines, string model) => [("do", "save"), ("machines", machines), ("model", model), ("free", ""), ("free_was", "")];

    [Fact]
    public async Task AdminSeesTheTwoPartsAndTheFoldedSetupAndAMemberIsRefusedOnThePageAndEveryPost()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(On);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, Path, admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Übersetzte Bücher", body);
        Assert.Contains("Einrichtung", body);
        Assert.Contains("fold-card", body);
        Assert.DoesNotContain("fold-card\" open", body);
        // the tab row of Languages, with this page marked
        Assert.Contains("href=\"/admin/languages\"", body);
        Assert.Contains("href=\"/admin/languages/speech\"", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, Path, member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Übersetzte Bücher", memberBody);
        foreach (var fields in new[] { Save("10.0.0.5", ""), [("do", "check")], [("do", "pull"), ("model", "translategemma:4b"), ("machine", "0")], [("do", "test"), ("model", "translategemma:4b")] })
        {
            var (refused, _, _) = await PostAsync(app, member, true, fields);
            Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        }

        Assert.Equal("0", await OneAsync(db, """SELECT cardinality("TranslationMachines")::text FROM "InstanceSettings" WHERE "Id" = 1"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task APostWithoutTheTokenChangesNothing()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(On);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, _, _) = await PostAsync(app, admin, false, Save("10.0.0.5", "ollama:translategemma:4b"));
        Assert.NotEqual(HttpStatusCode.SeeOther, status);
        Assert.Equal("0", await OneAsync(db, """SELECT cardinality("TranslationMachines")::text FROM "InstanceSettings" WHERE "Id" = 1"""));
        Assert.Equal("", await OneAsync(db, """SELECT coalesce("TranslationModel", '') FROM "InstanceSettings" WHERE "Id" = 1"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task WithTheTranslationModuleOffThePageSaysSoAndLinksToFeatures()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync("""UPDATE "InstanceModules" SET "IsEnabled" = FALSE WHERE "Key" = 'Translation';""");
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, Path, admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Übersetzung ist aus", body);
        Assert.Contains("href=\"/admin/settings/features\"", body);
        Assert.DoesNotContain("Übersetzte Bücher", body);
        await app.StopAsync();
    }

    [Fact]
    public async Task OneSaveStoresTheMachinesAndTheModel()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(On);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, _, location) = await PostAsync(app, admin, true, Save("10.0.0.5\n10.0.0.6:11500", "ollama:translategemma:4b"));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal(Path, location);
        Assert.Equal("http://10.0.0.5:11434/,http://10.0.0.6:11500/", await OneAsync(db, """SELECT array_to_string("TranslationMachines", ',') FROM "InstanceSettings" WHERE "Id" = 1"""));
        Assert.Equal("ollama:translategemma:4b", await OneAsync(db, """SELECT "TranslationModel" FROM "InstanceSettings" WHERE "Id" = 1"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task AnInvalidMachineAddressIsRefusedShownAgainAndNothingIsSaved()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(On);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        // a public address is not accepted
        var (status, body, _) = await PostAsync(app, admin, true, Save("192.0.2.7", "ollama:translategemma:4b"));
        Assert.NotEqual(HttpStatusCode.SeeOther, status);
        Assert.Contains("Eine Adresse ist nicht gültig", body);
        Assert.Contains("192.0.2.7", body);
        Assert.Contains("fold-card", body);
        Assert.Matches("fold-card[^>]* open", body);
        Assert.Equal("0", await OneAsync(db, """SELECT cardinality("TranslationMachines")::text FROM "InstanceSettings" WHERE "Id" = 1"""));
        Assert.Equal("", await OneAsync(db, """SELECT coalesce("TranslationModel", '') FROM "InstanceSettings" WHERE "Id" = 1"""));
        await app.StopAsync();
    }
}
