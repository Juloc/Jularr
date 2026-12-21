using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class LanguageTextsPageTests
{
    // English (the source), a made-up German and French; four texts, two of them translated into German, one into French; and 30 more untranslated ones so the list has two pages
    private const string Seed = """
        INSERT INTO "UiLocales" ("Locale", "Name") VALUES ('en', 'English'), ('de', 'Made-up German'), ('fr', 'Made-up French') ON CONFLICT ("Locale") DO NOTHING;
        INSERT INTO "UiTranslationMessages" ("Key", "EnglishText") VALUES ('made.one', 'One'), ('made.two', 'Two'), ('made.three', 'Three'), ('made.four', 'Hello {name}');
        INSERT INTO "UiTranslationMessages" ("Key", "EnglishText") SELECT 'zz.bulk.' || lpad(n::text, 2, '0'), 'Bulk ' || n FROM generate_series(1, 30) AS n;
        INSERT INTO "UiTranslations" ("UiLocaleId", "UiTranslationMessageId", "Text", "UiTranslationStatusTypeId", "MessageVersion")
            SELECT l."Id", m."Id", l."Locale" || ' ' || m."Key", 4, m."Version" FROM "UiLocales" l, "UiTranslationMessages" m
            WHERE (l."Locale" = 'de' AND m."Key" IN ('made.one', 'made.two')) OR (l."Locale" = 'fr' AND m."Key" = 'made.one');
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

    private static Task<string> TextOfAsync(TestDatabase db, string locale, string key) => db.ColumnAsync($"""
        SELECT coalesce((SELECT t."Text" FROM "UiTranslations" t JOIN "UiLocales" l ON l."Id" = t."UiLocaleId" JOIN "UiTranslationMessages" m ON m."Id" = t."UiTranslationMessageId" WHERE l."Locale" = '{locale}' AND m."Key" = '{key}'), '-')
        """).ContinueWith(t => t.Result.Single());

    private static async Task<(string, string)[]> FieldsAsync(TestDatabase db, string key, string text)
    {
        var version = await OneAsync(db, $"""SELECT "Version"::text FROM "UiTranslationMessages" WHERE "Key" = '{key}'""");
        return [("mv", version), ("tv", ""), ("text", text)];
    }

    [Fact]
    public async Task AdminSeesTheCatalogAndAMemberIsRefusedOnEveryPageAndPost()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/languages/de/texts", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("made.one", body);
        Assert.Contains("de made.one", body);
        Assert.Contains("href=\"/admin/languages/de/texts/made.one\"", body);
        Assert.Contains("Nur fehlende", body);
        Assert.DoesNotContain("<style", body);
        // 25 to a page: the 34 texts run over to a second page
        Assert.Contains("page=2", body);
        Assert.DoesNotContain("zz.bulk.30", body);
        var (_, second) = await DownloadsPageTests.GetAsync(app, "/admin/languages/de/texts?page=2", admin);
        Assert.Contains("zz.bulk.30", second);

        var (oneStatus, one) = await DownloadsPageTests.GetAsync(app, "/admin/languages/de/texts/made.four", admin);
        Assert.Equal(HttpStatusCode.OK, oneStatus);
        Assert.Contains("Hello {name}", one);

        foreach (var path in new[] { "/admin/languages/de/texts", "/admin/languages/de/texts/made.four" })
        {
            var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, path, member);
            Assert.NotEqual(HttpStatusCode.OK, memberStatus);
            Assert.DoesNotContain("made.", memberBody);
        }

        var (refused, _, _) = await PostAsync(app, "/admin/languages/de/texts/made.three", member, true, await FieldsAsync(db, "made.three", "Drei"));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("-", await TextOfAsync(db, "de", "made.three"));
        await app.StopAsync();
    }

    [Fact]
    public async Task MissingOnlyListsOnlyUntranslatedKeysAndTheSearchFindsKeyOrText()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (_, missing) = await DownloadsPageTests.GetAsync(app, "/admin/languages/de/texts?filter=missing", admin);
        Assert.Contains("made.three", missing);
        Assert.Contains("made.four", missing);
        Assert.DoesNotContain("made.one", missing);
        Assert.DoesNotContain("made.two", missing);

        // French has only the first one
        var (_, french) = await DownloadsPageTests.GetAsync(app, "/admin/languages/fr/texts?filter=missing", admin);
        Assert.Contains("made.two", french);
        Assert.DoesNotContain("href=\"/admin/languages/fr/texts/made.one\"", french);

        // the search covers the key, the English text and the translation, and keeps the filter
        var (_, byKey) = await DownloadsPageTests.GetAsync(app, "/admin/languages/de/texts?q=made.tw", admin);
        Assert.Contains("made.two", byKey);
        Assert.DoesNotContain("made.three", byKey);
        var (_, byEnglish) = await DownloadsPageTests.GetAsync(app, "/admin/languages/de/texts?q=hello", admin);
        Assert.Contains("made.four", byEnglish);
        Assert.DoesNotContain("made.one", byEnglish);
        var (_, byTranslation) = await DownloadsPageTests.GetAsync(app, "/admin/languages/de/texts?q=de+made.one", admin);
        Assert.Contains("href=\"/admin/languages/de/texts/made.one\"", byTranslation);
        Assert.DoesNotContain("made.two", byTranslation);
        var (_, both) = await DownloadsPageTests.GetAsync(app, "/admin/languages/de/texts?q=made.t&filter=missing", admin);
        Assert.Contains("made.three", both);
        Assert.DoesNotContain("made.two", both);
        await app.StopAsync();
    }

    [Fact]
    public async Task SavingATranslationChangesOnlyThatKeyOfThatLanguageAndNeedsTheToken()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var before = await OneAsync(db, """SELECT count(*)::text FROM "UiTranslations" """);

        var (noToken, _, _) = await PostAsync(app, "/admin/languages/de/texts/made.three", admin, false, await FieldsAsync(db, "made.three", "Drei"));
        Assert.NotEqual(HttpStatusCode.SeeOther, noToken);
        Assert.Equal("-", await TextOfAsync(db, "de", "made.three"));

        // placeholders that differ from the English are refused
        var (badStatus, badBody, _) = await PostAsync(app, "/admin/languages/de/texts/made.four", admin, true, await FieldsAsync(db, "made.four", "Hallo {wrong}"));
        Assert.NotEqual(HttpStatusCode.SeeOther, badStatus);
        Assert.Contains("Platzhalter", badBody);
        var (emptyStatus, _, _) = await PostAsync(app, "/admin/languages/de/texts/made.three", admin, true, await FieldsAsync(db, "made.three", "  "));
        Assert.NotEqual(HttpStatusCode.SeeOther, emptyStatus);
        Assert.Equal(before, await OneAsync(db, """SELECT count(*)::text FROM "UiTranslations" """));

        var (status, _, location) = await PostAsync(app, "/admin/languages/de/texts/made.three", admin, true, await FieldsAsync(db, "made.three", "Drei"));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/admin/languages/de/texts", location);
        Assert.Equal("Drei", await TextOfAsync(db, "de", "made.three"));
        // nothing else moved: not the same key in French, not the other German texts
        Assert.Equal("-", await TextOfAsync(db, "fr", "made.three"));
        Assert.Equal("-", await TextOfAsync(db, "de", "made.four"));
        Assert.Equal("de made.one", await TextOfAsync(db, "de", "made.one"));
        Assert.Equal("fr made.one", await TextOfAsync(db, "fr", "made.one"));
        Assert.Equal((int.Parse(before) + 1).ToString(), await OneAsync(db, """SELECT count(*)::text FROM "UiTranslations" """));

        // an existing translation is changed with its own version
        var tv = await OneAsync(db, """SELECT t."Version"::text FROM "UiTranslations" t JOIN "UiTranslationMessages" m ON m."Id" = t."UiTranslationMessageId" JOIN "UiLocales" l ON l."Id" = t."UiLocaleId" WHERE l."Locale" = 'de' AND m."Key" = 'made.one'""");
        var mv = await OneAsync(db, """SELECT "Version"::text FROM "UiTranslationMessages" WHERE "Key" = 'made.one'""");
        var (again, _, _) = await PostAsync(app, "/admin/languages/de/texts/made.one", admin, true, ("mv", mv), ("tv", tv), ("text", "Eins"));
        Assert.Equal(HttpStatusCode.SeeOther, again);
        Assert.Equal("Eins", await TextOfAsync(db, "de", "made.one"));
        Assert.Equal("fr made.one", await TextOfAsync(db, "fr", "made.one"));
        await app.StopAsync();
    }

    [Fact]
    public async Task AnUnknownOrMalformedCodeOrKeyIsA404()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        foreach (var path in new[]
        {
            "/admin/languages/zz/texts", "/admin/languages/d/texts", "/admin/languages/de-/texts", "/admin/languages/%2e%2e/texts",
            "/admin/languages/de/texts/made.nothing", "/admin/languages/de/texts/-bad", "/admin/languages/de/texts/a%20b", "/admin/languages/zz/texts/made.one",
        })
        {
            var (status, _) = await DownloadsPageTests.GetAsync(app, path, admin);
            Assert.True(status == HttpStatusCode.NotFound, path + " answered " + status);
        }

        var (unknownKey, _, _) = await PostAsync(app, "/admin/languages/de/texts/made.nothing", admin, true, ("mv", "1"), ("tv", ""), ("text", "Nichts"));
        Assert.Equal(HttpStatusCode.NotFound, unknownKey);
        var (unknownCode, _, _) = await PostAsync(app, "/admin/languages/zz/texts/made.one", admin, true, ("mv", "1"), ("tv", ""), ("text", "Nichts"));
        Assert.Equal(HttpStatusCode.NotFound, unknownCode);
        Assert.Equal("0", await OneAsync(db, """SELECT count(*)::text FROM "UiTranslations" WHERE "Text" = 'Nichts'"""));
        await app.StopAsync();
    }
}
