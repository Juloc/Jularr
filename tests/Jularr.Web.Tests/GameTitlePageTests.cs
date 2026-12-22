using System.Net;
using System.Text.RegularExpressions;
using Base.Service;
using Jularr.Web.Game;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class GameTitlePageTests
{
    // one game in three versions: two Game Boy Advance files of the browser and a disc image it cannot play
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'Emulation');
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear", "ReleasedOn") VALUES (501, 7, 'Example Quest', 2002, DATE '2002-11-18');
        INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (1, 501);
        INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (1, 501, 1), (2, 501, 1), (3, 501, 1);
        INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (1, 501, 1, 5), (2, 501, 2, 5), (3, 501, 3, 5);
        INSERT INTO "GamePlatforms" ("Id", "Name", "IgdbId") VALUES (11, 'Game Boy Advance', 24), (12, 'PlayStation', 7);
        INSERT INTO "GameReleases" ("WorkVersionId", "GamePlatformId") VALUES (1, 11), (2, 11), (3, 12);
        INSERT INTO "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") OVERRIDING SYSTEM VALUE VALUES (1, 'media', 3, '/media', FALSE);
        INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES (1, 'Games', 7, 1, 'Games');
        INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "Sha1") VALUES
            (1, 'Example Quest (USA).gba', 4, now(), 1, now(), repeat('a', 40)),
            (1, 'Example Quest (Europe) (En,De).gba', 4, now(), 2, now(), repeat('b', 40)),
            (1, 'Example Quest (Japan).chd', 4, now(), 3, now(), repeat('c', 40));
        """;

    private const string HideFromMember = """
        INSERT INTO "ProfileMediaRules" ("ProfileId", "MediaTypeId", "IsBlocked")
        SELECT profile."ProfileId", 7, TRUE FROM "AccountProfiles" AS profile JOIN "Accounts" AS account ON account."Id" = profile."AccountId" WHERE account."Username" = 'ulrich'
        """;

    private sealed record Setup(TestDatabase Db, WebApplication App, string Admin, string Member) : IAsyncDisposable
    {
        public static async Task<Setup> StartAsync()
        {
            var db = await TestDatabase.CreateAsync();
            await JularrSchema.InstallAsync(db);
            await db.ExecAsync(Seed);
            var app = await DownloadsPageTests.StartAsync(db);
            var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
            await JularrSchema.ProfilesAsync(db);
            return new Setup(db, app, admin, member);
        }

        public async Task<string> PageAsync(string who)
        {
            var (status, body) = await DownloadsPageTests.GetAsync(App, "/title/501", who);
            Assert.Equal(HttpStatusCode.OK, status);
            return WebUtility.HtmlDecode(body);
        }

        // a state of the person, made through the play page's door
        public async Task SaveStateAsync(string who, long asset, bool automatic)
        {
            var (_, page) = await DownloadsPageTests.GetAsync(App, "/play/" + asset, who);
            var token = WebUtility.HtmlDecode(Regex.Match(page, "data-token=\"([^\"]+)\"").Groups[1].Value);
            using var client = App.GetTestClient();
            var request = new HttpRequestMessage(HttpMethod.Post, "/play/" + asset + "/states?picture=0&automatic=" + (automatic ? "true" : "false")) { Content = new ByteArrayContent([1, 2, 3]) };
            request.Headers.Host = "localhost";
            request.Headers.Add("Origin", "http://localhost");
            request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + who);
            request.Headers.Add(GamePlayDoors.TokenHeader, token);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        public async ValueTask DisposeAsync()
        {
            await App.DisposeAsync();
            await Db.DisposeAsync();
        }
    }

    private static async Task<string> ScalarAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    private static int Count(string body, string part) => Regex.Matches(body, Regex.Escape(part)).Count;

    [Fact]
    public async Task AGameNeverPlayedOffersToPlayItAndItsVersions()
    {
        await using var setup = await Setup.StartAsync();

        var page = await setup.PageAsync(setup.Member);

        Assert.Contains("href=\"/play/1\"", page);
        Assert.DoesNotContain("Von vorne", page);
        Assert.DoesNotContain("Weiterspielen", page);
        Assert.DoesNotContain("Spielstände", page);
        Assert.Contains("Fassungen", page);
        Assert.Contains("Game Boy Advance · Deutsch", page.Replace("Englisch, ", ""));
        Assert.Contains("Europa", page);
        // the disc image is listed, but the browser has no button for it
        Assert.Contains("PlayStation · Japanisch", page);
        Assert.Contains("href=\"/play/2\"", page);
        Assert.DoesNotContain("href=\"/play/3\"", page);
        Assert.Contains("18. November 2002", page);
    }

    [Fact]
    public async Task ThePlayedGameGoesOnWithTheVersionPlayedLastAndOnlyTheOwnStatesAreListed()
    {
        await using var setup = await Setup.StartAsync();
        await setup.SaveStateAsync(setup.Member, 2, automatic: true);
        await setup.SaveStateAsync(setup.Member, 2, automatic: false);

        var page = await setup.PageAsync(setup.Member);

        var automatic = Regex.Match(page, "href=\"/play/2\\?state=(\\d+)\"").Groups[1].Value;
        Assert.NotEmpty(automatic);
        Assert.Contains("Weiterspielen", page);
        Assert.Contains("Von vorne", page);
        Assert.Contains("Spielstände", page);
        Assert.Contains("Automatisch", page);
        Assert.Equal(2, Count(page, ">Laden<"));
        Assert.Contains("zuletzt gespielt", page);

        var other = await setup.PageAsync(setup.Admin);
        Assert.DoesNotContain("?state=", other);
        Assert.DoesNotContain("Spielstände", other);
        Assert.DoesNotContain("Weiterspielen", other);
    }

    [Fact]
    public async Task AHiddenGameShowsNothingAndItsButtonsFindNothing()
    {
        await using var setup = await Setup.StartAsync();
        await setup.SaveStateAsync(setup.Member, 1, automatic: true);
        await setup.Db.ExecAsync(HideFromMember);

        var (status, body) = await DownloadsPageTests.GetAsync(setup.App, "/title/501", setup.Member);
        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.DoesNotContain("Example Quest", body);
        foreach (var door in new[] { "/title/501/finished", "/title/501/watchlist" })
        {
            var (refused, _, _) = await DownloadsPageTests.PostAsync(setup.App, door, setup.Member, ("on", "1"));
            Assert.Equal(HttpStatusCode.NotFound, refused);
        }

        Assert.Equal("0", await ScalarAsync(setup.Db, "SELECT ((SELECT count(*) FROM \"WatchlistEntries\") + (SELECT count(*) FROM \"MediaProgress\"))::text"));
    }

    [Fact]
    public async Task AFileWithoutAPlatformIsAVersionByItsExtension()
    {
        await using var setup = await Setup.StartAsync();
        await setup.Db.ExecAsync("DELETE FROM \"GameReleases\"");

        var page = await setup.PageAsync(setup.Member);

        Assert.Contains("href=\"/play/2\"", page);
        Assert.Contains("Game Boy Advance · ", page);
        Assert.DoesNotContain("href=\"/play/3\"", page);
    }

    [Fact]
    public async Task DurchgespieltAndMerkenArePostsOfTheOwnProfileThatKeepThePlayTime()
    {
        await using var setup = await Setup.StartAsync();
        await setup.Db.ExecAsync("""
            INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "ProgressPositionTypeId", "PositionMs", "UpdatedAt")
            SELECT profile."ProfileId", 501, 3, 22800000, TIMESTAMPTZ '2026-01-02 10:00:00+00' FROM "AccountProfiles" AS profile JOIN "Accounts" AS account ON account."Id" = profile."AccountId" WHERE account."Username" = 'ulrich'
            """);
        const string Row = "SELECT \"IsCompleted\"::text || ' ' || \"PositionMs\" || ' ' || extract(epoch FROM \"UpdatedAt\")::bigint FROM \"MediaProgress\"";

        var page = await setup.PageAsync(setup.Member);
        Assert.Contains("6 Std. 20 Min. gespielt", page);
        Assert.Contains("action=\"/title/501/finished\"", page);
        Assert.Contains("name=\"_token\"", page);

        var (status, _, location) = await DownloadsPageTests.PostAsync(setup.App, "/title/501/finished", setup.Member, ("on", "1"), ("from", "/library"));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/title/501?from=%2Flibrary", location);
        Assert.Equal("true 22800000 1767348000", await ScalarAsync(setup.Db, Row));
        Assert.Contains("Nicht durchgespielt", await setup.PageAsync(setup.Member));

        await DownloadsPageTests.PostAsync(setup.App, "/title/501/finished", setup.Member, ("on", "0"));
        Assert.Equal("false 22800000 1767348000", await ScalarAsync(setup.Db, Row));

        await DownloadsPageTests.PostAsync(setup.App, "/title/501/watchlist", setup.Member, ("on", "1"), ("from", "https://example.com/"));
        Assert.Equal("1", await ScalarAsync(setup.Db, "SELECT count(*)::text FROM \"WatchlistEntries\""));
        Assert.Contains("Gemerkt", await setup.PageAsync(setup.Member));
        Assert.DoesNotContain("Gemerkt", await setup.PageAsync(setup.Admin));
        await DownloadsPageTests.PostAsync(setup.App, "/title/501/watchlist", setup.Member, ("on", "0"));
        Assert.Equal("0", await ScalarAsync(setup.Db, "SELECT count(*)::text FROM \"WatchlistEntries\""));

        // without the session's token, and for a title that is not there, nothing happens
        using var client = setup.App.GetTestClient();
        var forged = new HttpRequestMessage(HttpMethod.Post, "/title/501/watchlist") { Content = new FormUrlEncodedContent([new("on", "1")]) };
        forged.Headers.Host = "localhost";
        forged.Headers.Add("Origin", "http://localhost");
        forged.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + setup.Member);
        using var answer = await client.SendAsync(forged);
        Assert.False(answer.IsSuccessStatusCode || answer.StatusCode == HttpStatusCode.SeeOther);
        var (foreign, _, _) = await DownloadsPageTests.PostAsync(setup.App, "/title/999999/finished", setup.Member, ("on", "1"));
        Assert.Equal(HttpStatusCode.NotFound, foreign);
        Assert.Equal("0", await ScalarAsync(setup.Db, "SELECT count(*)::text FROM \"WatchlistEntries\""));
    }
}
