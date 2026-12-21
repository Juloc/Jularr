using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class RequestRulesPageTests
{
    // the schema brings the default rule "Standard"; one more rule with a person on it
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Requests', 'Acquisition');
        INSERT INTO "RequestRules" ("Name", "RequestLimit", "PeriodDays", "IsAutomaticApproval") VALUES ('Made-up family', 5, 7, TRUE);
        """;

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    // a post with or without the form's token (the session's, sent as the header)
    internal static async Task<(HttpStatusCode Status, string Body, string? Location)> PostAsync(WebApplication app, string path, string session, bool token, params (string Name, string Value)[] fields)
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

    [Fact]
    public async Task AdminSeesTheDefaultRuleWithItsUseAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/requests/rules", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Anfrageregeln", body);
        Assert.Contains("Standard", body);
        Assert.Contains("Made-up family", body);
        Assert.Contains("Von 0 Personen genutzt", body);
        Assert.Contains("5 je 7 Tage", body);
        Assert.Contains("href=\"/admin/requests/rules/new\"", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/requests/rules", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Made-up family", memberBody);
        var (memberEdit, _) = await DownloadsPageTests.GetAsync(app, "/admin/requests/rules/new", member);
        Assert.NotEqual(HttpStatusCode.OK, memberEdit);
        await app.StopAsync();
    }

    [Fact]
    public async Task ACreateNeedsTheTokenAndAnEmptyLimitIsUnlimited()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (formStatus, form) = await DownloadsPageTests.GetAsync(app, "/admin/requests/rules/new", admin);
        Assert.Equal(HttpStatusCode.OK, formStatus);
        Assert.Contains("Leer = unbegrenzt", form);

        var fields = new[] { ("name", "Made-up new rule"), ("description", ""), ("limit", ""), ("period", "30"), ("approval", "1"), ("media", "Movie") };
        var (refused, _, _) = await PostAsync(app, "/admin/requests/rules/new", admin, false, fields);
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("0", await OneAsync(db, """SELECT count(*)::text FROM "RequestRules" WHERE "Name" = 'Made-up new rule'"""));

        var (status, _, location) = await PostAsync(app, "/admin/requests/rules/new", admin, true, fields);
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/admin/requests/rules", location);
        Assert.Equal("1", await OneAsync(db, """SELECT count(*)::text FROM "RequestRules" WHERE "Name" = 'Made-up new rule' AND "RequestLimit" IS NULL AND "IsAutomaticApproval" AND NOT "IsDefault" """));
        await app.StopAsync();
    }

    [Fact]
    public async Task ASaveWithAnInvalidLimitShowsTheTypedValuesAgainAndChangesNothing()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var id = await OneAsync(db, """SELECT "Id"::text FROM "RequestRules" WHERE "Name" = 'Made-up family'""");
        var version = await OneAsync(db, """SELECT "Version"::text FROM "RequestRules" WHERE "Name" = 'Made-up family'""");

        var (status, body, _) = await PostAsync(app, "/admin/requests/rules/" + id, admin, true,
            ("version", version), ("name", "Typed rule name"), ("description", "Typed text"), ("limit", "0"), ("period", "14"), ("approval", "0"), ("media", "Book"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Contains("value=\"Typed rule name\"", body);
        Assert.Contains("Typed text", body);
        Assert.Contains("value=\"14\"", body);
        Assert.Contains("Außerhalb des erlaubten Bereichs", body);
        Assert.Equal("Made-up family", await OneAsync(db, $"""SELECT "Name" FROM "RequestRules" WHERE "Id" = {id}"""));

        // a valid save keeps the rule's id and changes it
        var (saved, _, location) = await PostAsync(app, "/admin/requests/rules/" + id, admin, true,
            ("version", version), ("name", "Made-up family"), ("description", ""), ("limit", "8"), ("period", "14"), ("approval", "0"), ("media", "Book"));
        Assert.Equal(HttpStatusCode.SeeOther, saved);
        Assert.Equal("/admin/requests/rules", location);
        Assert.Equal("8", await OneAsync(db, $"""SELECT "RequestLimit"::text FROM "RequestRules" WHERE "Id" = {id}"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task DeleteAsksFirstAndTheDefaultRuleHasNoDelete()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var id = await OneAsync(db, """SELECT "Id"::text FROM "RequestRules" WHERE "Name" = 'Made-up family'""");
        var version = await OneAsync(db, """SELECT "Version"::text FROM "RequestRules" WHERE "Name" = 'Made-up family'""");
        var defaultId = await OneAsync(db, """SELECT "Id"::text FROM "RequestRules" WHERE "IsDefault" """);
        var defaultVersion = await OneAsync(db, """SELECT "Version"::text FROM "RequestRules" WHERE "IsDefault" """);

        // the editor of a rule links to the question; a visit to the question deletes nothing and says who falls back
        var (_, editor) = await DownloadsPageTests.GetAsync(app, "/admin/requests/rules/" + id, admin);
        Assert.Contains("href=\"/admin/requests/rules/" + id + "/delete\"", editor);
        var (askStatus, ask) = await DownloadsPageTests.GetAsync(app, "/admin/requests/rules/" + id + "/delete", admin);
        Assert.Equal(HttpStatusCode.OK, askStatus);
        Assert.Contains("fallen auf die Standardregel zurück", ask);
        Assert.Equal("1", await OneAsync(db, $"""SELECT count(*)::text FROM "RequestRules" WHERE "Id" = {id}"""));

        // the default rule: no link to a delete, a page that says so, and a post is refused
        var (_, defaultEditor) = await DownloadsPageTests.GetAsync(app, "/admin/requests/rules/" + defaultId, admin);
        Assert.DoesNotContain("/delete", defaultEditor);
        Assert.Contains("kann nicht gelöscht werden", defaultEditor);
        var (_, defaultAsk) = await DownloadsPageTests.GetAsync(app, "/admin/requests/rules/" + defaultId + "/delete", admin);
        Assert.Contains("kann nicht gelöscht werden", defaultAsk);
        Assert.DoesNotContain("confirm-form", defaultAsk);
        var (refused, _, _) = await PostAsync(app, "/admin/requests/rules/" + defaultId + "/delete", admin, true, ("version", defaultVersion));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("1", await OneAsync(db, $"""SELECT count(*)::text FROM "RequestRules" WHERE "Id" = {defaultId}"""));

        // the confirmed post deletes the other rule
        var (status, _, location) = await PostAsync(app, "/admin/requests/rules/" + id + "/delete", admin, true, ("version", version));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/admin/requests/rules", location);
        Assert.Equal("0", await OneAsync(db, $"""SELECT count(*)::text FROM "RequestRules" WHERE "Id" = {id}"""));
        await app.StopAsync();
    }
}
