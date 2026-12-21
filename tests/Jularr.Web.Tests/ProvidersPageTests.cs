using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class ProvidersPageTests
{
    // made-up registry rows: TMDB is on and has no key, MusicBrainz needs none
    private const string Seed = """
        INSERT INTO "Providers" ("Key", "IsEnabled") VALUES ('tmdb', TRUE), ('musicbrainz', FALSE), ('plex', TRUE) ON CONFLICT ("Key") DO UPDATE SET "IsEnabled" = EXCLUDED."IsEnabled";
        UPDATE "Providers" SET "ProtectedSecret" = NULL WHERE "Key" = 'tmdb';
        """;

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    private static async Task<(HttpStatusCode Status, string Body, string? Location)> PostAsync(WebApplication app, string session, bool token, params (string Name, string Value)[] fields)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/admin/integrations");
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
    public async Task AdminSeesTheProvidersAndTheTabsAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/integrations", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Metadaten-Anbieter", body);
        Assert.Contains("TMDB", body);
        Assert.Contains("MusicBrainz", body);
        Assert.Contains("Schlüssel fehlt", body);
        Assert.DoesNotContain("Plex", body);
        Assert.Contains("href=\"/Admin/Providers?view=servers\"", body);
        Assert.Contains("href=\"/Admin/Catalog\"", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/integrations", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("TMDB", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task ASaveNeedsTheTokenAndChangesTheSwitchAndTheKeyTogether()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var fields = new[] { ("on-tmdb", "1"), ("secret-tmdb", "made-up-key-123"), ("on-musicbrainz", "1") };

        var (refused, _, _) = await PostAsync(app, admin, false, fields);
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("false", await OneAsync(db, """SELECT "IsEnabled"::text FROM "Providers" WHERE "Key" = 'musicbrainz'"""));
        Assert.Equal("0", await OneAsync(db, """SELECT count(*)::text FROM "Providers" WHERE "Key" = 'tmdb' AND "ProtectedSecret" IS NOT NULL"""));

        var (status, _, location) = await PostAsync(app, admin, true, fields);
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/admin/integrations", location);
        Assert.Equal("true", await OneAsync(db, """SELECT "IsEnabled"::text FROM "Providers" WHERE "Key" = 'musicbrainz'"""));
        Assert.Equal("1", await OneAsync(db, """SELECT count(*)::text FROM "Providers" WHERE "Key" = 'tmdb' AND "ProtectedSecret" IS NOT NULL"""));

        // an empty key field keeps the stored key; the switch left off turns TMDB off
        var (kept, _, _) = await PostAsync(app, admin, true, ("secret-tmdb", ""), ("on-musicbrainz", "1"));
        Assert.Equal(HttpStatusCode.SeeOther, kept);
        Assert.Equal("1", await OneAsync(db, """SELECT count(*)::text FROM "Providers" WHERE "Key" = 'tmdb' AND "ProtectedSecret" IS NOT NULL AND NOT "IsEnabled" """));

        // the stored key is never written back
        var (_, page) = await DownloadsPageTests.GetAsync(app, "/admin/integrations", admin);
        Assert.DoesNotContain("made-up-key-123", page);
        Assert.Contains("Leer lassen, um ihn zu behalten", page);
        await app.StopAsync();
    }

    [Fact]
    public async Task ATestKeepsWhatWasTypedSavesNothingAndSaysWhatItFound()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body, _) = await PostAsync(app, admin, true, ("test", "tmdb"), ("on-tmdb", "1"), ("secret-tmdb", "typed-made-up-key"), ("on-musicbrainz", "1"));
        Assert.NotEqual(HttpStatusCode.SeeOther, status);
        Assert.Contains("typed-made-up-key", body);
        Assert.Contains("Ein Schlüssel ist vorhanden", body);
        Assert.Contains("Es wurde nichts gespeichert", body);
        Assert.Equal("false", await OneAsync(db, """SELECT "IsEnabled"::text FROM "Providers" WHERE "Key" = 'musicbrainz'"""));
        Assert.Equal("0", await OneAsync(db, """SELECT count(*)::text FROM "Providers" WHERE "Key" = 'tmdb' AND "ProtectedSecret" IS NOT NULL"""));

        // nothing typed and nothing stored: the card says the key is missing
        var (_, missing, _) = await PostAsync(app, admin, true, ("test", "tmdb"), ("on-tmdb", "1"));
        Assert.Contains("Es fehlt ein Schlüssel", missing);
        await app.StopAsync();
    }
}
