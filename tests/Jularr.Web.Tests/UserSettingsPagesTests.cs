using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

/// <summary>The settings areas "AniList" and "Gerät koppeln": a mapped member uses them, a person without a mapped account is refused, posts need the form token, and opening a code pairs nothing.</summary>
public sealed class UserSettingsPagesTests
{
    private const string ConnectedMember = "INSERT INTO \"AniListConnections\" (\"ProfileId\", \"ViewerId\", \"ViewerName\", \"ProtectedToken\") SELECT \"ProfileId\", 7, 'Mika', '\\x00' FROM \"AccountProfiles\" WHERE \"AccountId\" = (SELECT \"Id\" FROM \"Accounts\" WHERE \"Username\" = 'ulrich')";

    private static async Task<(WebApplication App, string Member)> StartAsync(TestDatabase db)
    {
        await JularrSchema.InstallAsync(db);
        var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        // every account keeps exactly one hidden profile; the user services need it, so the test accounts get theirs
        await db.ExecAsync("INSERT INTO \"UiLocales\" (\"Locale\", \"Name\") VALUES ('de', 'Deutsch') ON CONFLICT DO NOTHING");
        await db.ExecAsync("""
            DO $$ DECLARE a bigint; p bigint; BEGIN
              FOR a IN SELECT "Id" FROM "Accounts" WHERE "Id" NOT IN (SELECT "AccountId" FROM "AccountProfiles") LOOP
                INSERT INTO "Profiles" ("OwnerAccountId", "DisplayName", "UiLocaleId") SELECT a, 'p', "Id" FROM "UiLocales" ORDER BY "Id" LIMIT 1 RETURNING "Id" INTO p;
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES (a, p);
              END LOOP; END $$
            """);
        await db.ExecAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = TRUE WHERE \"Key\" IN ('Library', 'ProgressSync', 'AniList', 'Devices')");
        return (app, member);
    }

    private static Task ConfigureAniListAsync(TestDatabase db) =>
        db.ExecAsync("UPDATE \"Providers\" SET \"IsEnabled\" = TRUE, \"ExternalId\" = 'client-1', \"ProtectedSecret\" = '\\x00' WHERE \"Key\" = 'anilist'");

    private static async Task<string> StrangerAsync(WebApplication app)
    {
        var stranger = await app.Services.GetRequiredService<UserStore>().CreateAsync("stranger", "", "made-up-secret", true, [], ["member"], false, noTotp: true);
        return await app.Services.GetRequiredService<SessionStore>().CreateAsync(stranger.Id, "192.0.2.7", "test");
    }

    // a post that carries no form token
    private static async Task<HttpStatusCode> PostWithoutTokenAsync(WebApplication app, string path, string token, params (string Name, string Value)[] fields)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + token);
        request.Headers.Add("Origin", "http://localhost");
        request.Headers.Host = "localhost";
        request.Content = new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)));
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    [Fact]
    public async Task AMemberSeesTheConnectFormAndAStrangerIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var _ = app;
        await ConfigureAniListAsync(db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/settings/anilist", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("AniList verbinden", body);
        Assert.Contains("https://anilist.co/api/v2/oauth/authorize?client_id=client-1", body);
        Assert.Contains("noopener", body);
        Assert.Contains("type=\"password\"", body);
        Assert.Contains("autocomplete=\"off\"", body);
        Assert.DoesNotContain("<style", body);

        var strangerToken = await StrangerAsync(app);
        var (strangerStatus, strangerBody) = await DownloadsPageTests.GetAsync(app, "/settings/anilist", strangerToken);
        Assert.Equal(HttpStatusCode.Forbidden, strangerStatus);
        Assert.DoesNotContain("AniList verbinden", strangerBody);
        Assert.Equal(HttpStatusCode.Forbidden, (await DownloadsPageTests.GetAsync(app, "/settings/anilist/disconnect", strangerToken)).Status);
        await app.StopAsync();
    }

    [Fact]
    public async Task NotSetUpAndAModuleThatIsOffShowAnEmptyState()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var _ = app;

        var (_, notSetUp) = await DownloadsPageTests.GetAsync(app, "/settings/anilist", member);
        Assert.Contains("AniList ist noch nicht eingerichtet", notSetUp);
        Assert.DoesNotContain("AniList verbinden", notSetUp);

        await db.ExecAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'AniList'");
        var (status, off) = await DownloadsPageTests.GetAsync(app, "/settings/anilist", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("AniList ist hier nicht verfügbar", off);
        await app.StopAsync();
    }

    [Fact]
    public async Task ConnectedShowsTheNameTheProblemAndSavesThePushSwitch()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var _ = app;
        await ConfigureAniListAsync(db);
        await db.ExecAsync(ConnectedMember);

        var (_, body) = await DownloadsPageTests.GetAsync(app, "/settings/anilist", member);
        Assert.Contains("Verbunden als Mika", body);
        Assert.Contains("/settings/anilist/disconnect", body);
        Assert.DoesNotContain("AniList verbinden", body);
        Assert.DoesNotContain("abgelaufen", body);

        await db.ExecAsync("UPDATE \"AniListConnections\" SET \"ExpiresAt\" = now() - interval '1 day'");
        Assert.Contains("abgelaufen", (await DownloadsPageTests.GetAsync(app, "/settings/anilist", member)).Body);

        Assert.Equal(HttpStatusCode.Forbidden, await PostWithoutTokenAsync(app, "/settings/anilist", member, ("do", "push"), ("push", "1")));
        Assert.Equal(["0"], await db.ColumnAsync("SELECT count(*)::text FROM \"AniListConnections\" WHERE \"PushEnabledAt\" IS NOT NULL"));

        var (status, _, location) = await DownloadsPageTests.PostAsync(app, "/settings/anilist", member, ("do", "push"), ("push", "1"));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/settings/anilist", location);
        Assert.Equal(["1"], await db.ColumnAsync("SELECT count(*)::text FROM \"AniListConnections\" WHERE \"PushEnabledAt\" IS NOT NULL"));
        await DownloadsPageTests.PostAsync(app, "/settings/anilist", member, ("do", "push"));
        Assert.Equal(["0"], await db.ColumnAsync("SELECT count(*)::text FROM \"AniListConnections\" WHERE \"PushEnabledAt\" IS NOT NULL"));
        await app.StopAsync();
    }

    [Fact]
    public async Task DisconnectAsksFirstAndOnlyThePostDisconnects()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var _ = app;
        await ConfigureAniListAsync(db);
        await db.ExecAsync(ConnectedMember);

        var (status, question) = await DownloadsPageTests.GetAsync(app, "/settings/anilist/disconnect", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("AniList trennen?", question);
        Assert.Equal(["1"], await db.ColumnAsync("SELECT count(*)::text FROM \"AniListConnections\""));

        Assert.Equal(HttpStatusCode.Forbidden, await PostWithoutTokenAsync(app, "/settings/anilist/disconnect", member));
        Assert.Equal(["1"], await db.ColumnAsync("SELECT count(*)::text FROM \"AniListConnections\""));

        var (posted, _, location) = await DownloadsPageTests.PostAsync(app, "/settings/anilist/disconnect", member);
        Assert.Equal(HttpStatusCode.SeeOther, posted);
        Assert.Equal("/settings/anilist", location);
        Assert.Equal(["0"], await db.ColumnAsync("SELECT count(*)::text FROM \"AniListConnections\""));
        await app.StopAsync();
    }

    [Fact]
    public async Task ApprovingPairsTheDeviceAndOpeningACodeAlonePairsNothing()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var _ = app;
        await db.ExecAsync("INSERT INTO \"DevicePairings\" (\"Code\", \"DeviceName\", \"DevicePlatform\", \"ExpiresAt\") VALUES ('123456', 'Living room TV', 'tv', now() + interval '10 minutes')");
        const string Unpaired = "SELECT count(*)::text FROM \"DevicePairings\" WHERE \"ApprovedAccountId\" IS NOT NULL";

        var (status, ask) = await DownloadsPageTests.GetAsync(app, "/settings/devices", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Gerät anzeigen", ask);
        Assert.DoesNotContain("Living room TV", ask);

        // the code in the address shows the device, the code and the warning, and nothing is paired
        var (_, shown) = await DownloadsPageTests.GetAsync(app, "/settings/devices?code=123456", member);
        Assert.Contains("Living room TV", shown);
        Assert.Contains("(tv)", shown);
        Assert.Contains("123456", shown);
        Assert.Contains("wer ihn hat, meldet sich als du an", shown);
        Assert.Contains("Mit diesem Profil koppeln", shown);
        Assert.Equal(["0"], await db.ColumnAsync(Unpaired));

        // a code nobody knows says so
        var (_, wrong) = await DownloadsPageTests.GetAsync(app, "/settings/devices?code=000000", member);
        Assert.Contains("unbekannt oder abgelaufen", wrong);
        Assert.DoesNotContain("Mit diesem Profil koppeln", wrong);

        // showing a code redirects to it, escaped; it pairs nothing
        var (showStatus, _, location) = await DownloadsPageTests.PostAsync(app, "/settings/devices", member, ("do", "show"), ("code", "123456"));
        Assert.Equal(HttpStatusCode.SeeOther, showStatus);
        Assert.Equal("/settings/devices?code=123456", location);
        Assert.Equal(["0"], await db.ColumnAsync(Unpaired));

        var id = (await db.ColumnAsync("SELECT \"Id\"::text FROM \"DevicePairings\""))[0];
        Assert.Equal(HttpStatusCode.Forbidden, await PostWithoutTokenAsync(app, "/settings/devices?code=123456", member, ("do", "approve"), ("id", id), ("code", "123456")));
        Assert.Equal(["0"], await db.ColumnAsync(Unpaired));

        var (approved, _, back) = await DownloadsPageTests.PostAsync(app, "/settings/devices?code=123456", member, ("do", "approve"), ("id", id), ("code", "123456"));
        Assert.Equal(HttpStatusCode.SeeOther, approved);
        Assert.Equal("/settings/devices", back);
        Assert.Equal(["1"], await db.ColumnAsync(Unpaired));
        await app.StopAsync();
    }

    [Fact]
    public async Task PairingIsNotFoundWithoutTheModuleAndRefusedForAStranger()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var _ = app;

        Assert.Equal(HttpStatusCode.Forbidden, (await DownloadsPageTests.GetAsync(app, "/settings/devices", await StrangerAsync(app))).Status);
        await db.ExecAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'Devices'");
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/settings/devices", member)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.PostAsync(app, "/settings/devices", member, ("do", "show"), ("code", "123456"))).Status);
        await app.StopAsync();
    }
}
