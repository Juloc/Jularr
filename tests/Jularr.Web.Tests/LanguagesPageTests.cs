using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class LanguagesPageTests
{
    // English (the source) and a made-up German with two of four texts translated: 50 %
    private const string Seed = """
        INSERT INTO "UiLocales" ("Locale", "Name") VALUES ('en', 'English'), ('de', 'Made-up German') ON CONFLICT ("Locale") DO NOTHING;
        INSERT INTO "UiTranslationMessages" ("Key", "EnglishText") VALUES ('made.one', 'One'), ('made.two', 'Two'), ('made.three', 'Three'), ('made.four', 'Four');
        INSERT INTO "UiTranslations" ("UiLocaleId", "UiTranslationMessageId", "Text", "UiTranslationStatusTypeId", "MessageVersion")
            SELECT l."Id", m."Id", 'Made-up ' || m."Key", 4, m."Version" FROM "UiLocales" l, "UiTranslationMessages" m WHERE l."Locale" = 'de' AND m."Key" IN ('made.one', 'made.two');
        """;

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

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

    // the fields of the one form for the German row: its id and version are read from the database
    private static async Task<(string Id, (string, string)[] Fields)> GermanAsync(TestDatabase db, bool on, string name = "Made-up German")
    {
        var id = await OneAsync(db, """SELECT "Id"::text FROM "UiLocales" WHERE "Locale" = 'de'""");
        var version = await OneAsync(db, """SELECT "CatalogVersion"::text FROM "UiLocales" WHERE "Locale" = 'de'""");
        (string, string)[] fields = [("v_" + id, version), ("name_" + id, name), ("rtl_" + id, "0"), .. on ? new[] { ("on_" + id, "1") } : []];
        return (id, fields);
    }

    [Fact]
    public async Task AdminSeesTheListWithItsPercentAndTextsLinkAndAMemberIsRefusedEverywhere()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/languages", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Made-up German", body);
        Assert.Contains("50 %", body);
        Assert.Contains("href=\"/admin/languages/de/texts\"", body);
        Assert.Contains("href=\"/admin/languages/new\"", body);
        // the tab row of the entry, with the pages still on the old host
        Assert.Contains("href=\"/admin/languages/translation\"", body);
        Assert.DoesNotContain("<style", body);

        var (newStatus, newBody) = await DownloadsPageTests.GetAsync(app, "/admin/languages/new", admin);
        Assert.Equal(HttpStatusCode.OK, newStatus);
        Assert.Contains("Sprache hinzufügen", newBody);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/languages", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Made-up German", memberBody);
        var (memberNew, _) = await DownloadsPageTests.GetAsync(app, "/admin/languages/new", member);
        Assert.NotEqual(HttpStatusCode.OK, memberNew);

        var (_, fields) = await GermanAsync(db, false);
        var (savePost, _, _) = await PostAsync(app, "/admin/languages", member, true, fields);
        Assert.NotEqual(HttpStatusCode.SeeOther, savePost);
        var (addPost, _, _) = await PostAsync(app, "/admin/languages/new", member, true, ("code", "fr"), ("name", "Made-up French"), ("rtl", "0"));
        Assert.NotEqual(HttpStatusCode.SeeOther, addPost);
        Assert.Equal("true", await OneAsync(db, """SELECT "IsEnabled"::text FROM "UiLocales" WHERE "Locale" = 'de'"""));
        Assert.Equal("0", await OneAsync(db, """SELECT count(*)::text FROM "UiLocales" WHERE "Locale" = 'fr'"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task APostWithoutTheTokenChangesNothingAndOneSaveSwitchesALanguageOffAndOn()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (_, off) = await GermanAsync(db, false);
        var (refused, _, _) = await PostAsync(app, "/admin/languages", admin, false, off);
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("true", await OneAsync(db, """SELECT "IsEnabled"::text FROM "UiLocales" WHERE "Locale" = 'de'"""));
        var (refusedAdd, _, _) = await PostAsync(app, "/admin/languages/new", admin, false, ("code", "fr"), ("name", "Made-up French"), ("rtl", "0"));
        Assert.NotEqual(HttpStatusCode.SeeOther, refusedAdd);
        Assert.Equal("0", await OneAsync(db, """SELECT count(*)::text FROM "UiLocales" WHERE "Locale" = 'fr'"""));

        var (status, _, location) = await PostAsync(app, "/admin/languages", admin, true, off);
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/admin/languages", location);
        Assert.Equal("false", await OneAsync(db, """SELECT "IsEnabled"::text FROM "UiLocales" WHERE "Locale" = 'de'"""));
        // English, which was not sent as changed, stays on
        Assert.Equal("true", await OneAsync(db, """SELECT "IsEnabled"::text FROM "UiLocales" WHERE "Locale" = 'en'"""));

        var (_, on) = await GermanAsync(db, true, "Made-up Deutsch");
        var (back, _, _) = await PostAsync(app, "/admin/languages", admin, true, on);
        Assert.Equal(HttpStatusCode.SeeOther, back);
        Assert.Equal("true", await OneAsync(db, """SELECT "IsEnabled"::text FROM "UiLocales" WHERE "Locale" = 'de'"""));
        Assert.Equal("Made-up Deutsch", await OneAsync(db, """SELECT "Name" FROM "UiLocales" WHERE "Locale" = 'de'"""));

        // a stale version is refused and nothing changes
        var (_, stale) = await GermanAsync(db, false);
        var staleFields = stale.Select(f => f.Item1.StartsWith("v_", StringComparison.Ordinal) ? (f.Item1, "1") : f).ToArray();
        var (staleStatus, _, _) = await PostAsync(app, "/admin/languages", admin, true, staleFields);
        Assert.NotEqual(HttpStatusCode.SeeOther, staleStatus);
        Assert.Equal("true", await OneAsync(db, """SELECT "IsEnabled"::text FROM "UiLocales" WHERE "Locale" = 'de'"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task AddingALanguageWithABadOrTakenCodeIsRefusedAndAGoodOneIsAdded()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        foreach (var bad in new[] { "", "x", "../etc", "fr fr", "zz-ZZ-ZZ-ZZ", "xxx-yyyyyyyyyy" })
        {
            var (status, _, _) = await PostAsync(app, "/admin/languages/new", admin, true, ("code", bad), ("name", "Made-up French"), ("rtl", "0"));
            Assert.NotEqual(HttpStatusCode.SeeOther, status);
        }

        // a shape that passes but is no language, and a code that is taken
        var (notLocale, _, _) = await PostAsync(app, "/admin/languages/new", admin, true, ("code", "qqq-zz"), ("name", "Made-up nothing"), ("rtl", "0"));
        Assert.NotEqual(HttpStatusCode.SeeOther, notLocale);
        var (taken, takenBody, _) = await PostAsync(app, "/admin/languages/new", admin, true, ("code", "de"), ("name", "Made-up second German"), ("rtl", "0"));
        Assert.NotEqual(HttpStatusCode.SeeOther, taken);
        Assert.Contains("gibt es schon", takenBody);
        var (noName, _, _) = await PostAsync(app, "/admin/languages/new", admin, true, ("code", "fr"), ("name", " "), ("rtl", "0"));
        Assert.NotEqual(HttpStatusCode.SeeOther, noName);
        Assert.Equal("2", await OneAsync(db, """SELECT count(*)::text FROM "UiLocales" """));

        var (added, _, location) = await PostAsync(app, "/admin/languages/new", admin, true, ("code", "fr"), ("name", "Made-up French"), ("rtl", "0"));
        Assert.Equal(HttpStatusCode.SeeOther, added);
        Assert.Equal("/admin/languages", location);
        Assert.Equal("1", await OneAsync(db, """SELECT count(*)::text FROM "UiLocales" WHERE "Locale" = 'fr' AND "Name" = 'Made-up French'"""));
        await app.StopAsync();
    }
}
