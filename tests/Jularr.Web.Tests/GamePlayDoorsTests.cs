using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Service;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.User.Game.V1;
using Jularr.Web.Game;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class GamePlayDoorsTests
{
    private const long Asset = 1;
    private const string Root = "/play/1";

    // one Game Boy Advance game with a file, seen by every profile; the file itself is never opened here
    private const string Game = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'Emulation');
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear") VALUES (501, 7, 'Example Quest', 2002);
        INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (1, 501);
        INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (1, 501, 1);
        INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (1, 501, 1, 5);
        INSERT INTO "GamePlatforms" ("Id", "Name", "IgdbId") VALUES (11, 'Game Boy Advance', 24);
        INSERT INTO "GameReleases" ("WorkVersionId", "GamePlatformId") VALUES (1, 11);
        INSERT INTO "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") OVERRIDING SYSTEM VALUE VALUES (1, 'media', 3, '/media', FALSE);
        INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES (1, 'Games', 7, 1, 'Games');
        INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "Sha1")
            VALUES (1, 'Example Quest (USA).gba', 4, now(), 1, now(), repeat('a', 40));
        """;

    private const string HideFromMember = """
        INSERT INTO "ProfileMediaRules" ("ProfileId", "MediaTypeId", "IsBlocked")
        SELECT profile."ProfileId", 7, TRUE FROM "AccountProfiles" AS profile JOIN "Accounts" AS account ON account."Id" = profile."AccountId" WHERE account."Username" = 'ulrich'
        """;

    private sealed record Person(string Session, string Token);

    private sealed class Host : IAsyncDisposable
    {
        public TestDatabase Db { get; private set; } = null!;
        public WebApplication App { get; private set; } = null!;
        public Person Admin { get; private set; } = null!;
        public Person Member { get; private set; } = null!;

        public static async Task<Host> StartAsync()
        {
            var host = new Host { Db = await TestDatabase.CreateAsync() };
            await JularrSchema.InstallAsync(host.Db);
            await host.Db.ExecAsync(Game);
            host.App = await DownloadsPageTests.StartAsync(host.Db);
            var (admin, member) = await DownloadsPageTests.PeopleAsync(host.App, host.Db);
            await JularrSchema.ProfilesAsync(host.Db);
            host.Admin = new(admin, await host.TokenAsync(admin));
            host.Member = new(member, await host.TokenAsync(member));
            return host;
        }

        // the form token of the session, as any page with a form carries it
        private async Task<string> TokenAsync(string session)
        {
            var (_, body) = await DownloadsPageTests.GetAsync(App, Jularr.Web.Pages.PlaybackSettingsPage.Path, session);
            var found = Regex.Match(body, "name=\"_token\" value=\"([^\"]+)\"");
            Assert.True(found.Success, "no form token on the page");
            return WebUtility.HtmlDecode(found.Groups[1].Value);
        }

        public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, Person? who, byte[]? body = null, string? token = null, string origin = "http://localhost", string? mark = null)
        {
            var client = App.GetTestClient();
            var request = new HttpRequestMessage(method, path);
            request.Headers.Host = "localhost";
            if (mark is not null) request.Headers.TryAddWithoutValidation("If-None-Match", mark);
            if (who is not null) request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + who.Session);
            if (method != HttpMethod.Get)
            {
                request.Headers.Add("Origin", origin);
                if ((token ?? who?.Token) is { Length: > 0 } sent) request.Headers.Add(GamePlayDoors.TokenHeader, sent);
                request.Content = new ByteArrayContent(body ?? []);
            }

            return await client.SendAsync(request);
        }

        public async Task<HttpStatusCode> StatusAsync(HttpMethod method, string path, Person? who, byte[]? body = null, string? token = null, string origin = "http://localhost")
        {
            using var response = await SendAsync(method, path, who, body, token, origin);
            return response.StatusCode;
        }

        public async Task<long> CreateStateAsync(Person who, byte[] state)
        {
            using var response = await SendAsync(HttpMethod.Post, Root + "/states?picture=0", who, state);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.GetProperty("entryId").GetInt64();
        }

        public async ValueTask DisposeAsync()
        {
            await App.DisposeAsync();
            await Db.DisposeAsync();
        }
    }

    private static IEnumerable<(HttpMethod Method, string Path)> Writes(long entry) =>
    [
        (HttpMethod.Put, Root + "/memory"),
        (HttpMethod.Post, Root + "/states?picture=0"),
        (HttpMethod.Put, Root + "/saves/entries/" + entry + "/name"),
        (HttpMethod.Delete, Root + "/saves/entries/" + entry),
        (HttpMethod.Post, Root + "/saves/entries/" + entry + "/current"),
        (HttpMethod.Post, Root + "/play-time?seconds=60"),
        (HttpMethod.Put, Root + "/controls"),
        (HttpMethod.Delete, Root + "/controls"),
    ];

    private static IEnumerable<string> Reads(long entry) =>
        [Root + "/rom", Root + "/memory", Root + "/saves/entries/" + entry + "/data", Root + "/saves/entries/" + entry + "/picture"];

    [Fact]
    public async Task AGameWithoutAPlatformIsPlayedByItsPathAsTheFilesListHasIt()
    {
        await using var host = await Host.StartAsync();
        await host.Db.ExecAsync("DELETE FROM \"GameReleases\"");

        var (status, page) = await DownloadsPageTests.GetAsync(host.App, "/play/1", host.Member.Session);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-core=\"mgba\"", page);
        Assert.Equal(HttpStatusCode.OK, await host.StatusAsync(HttpMethod.Put, Root + "/memory", host.Member, [1, 2, 3]));
        Assert.Equal(HttpStatusCode.OK, await host.StatusAsync(HttpMethod.Post, Root + "/states?picture=0", host.Member, [4]));
        Assert.Equal(HttpStatusCode.NoContent, await host.StatusAsync(HttpMethod.Post, Root + "/play-time?seconds=60", host.Member));
    }

    [Fact]
    public async Task ThePlayPageLoadsOnlyAnOwnStateNamedInTheAddress()
    {
        var saves = new GameSaveEntryV1[]
        {
            new(7, GameSaveType.State, false, false, null, false, 3, DateTime.UnixEpoch, DateTime.UnixEpoch, 1),
            new(8, GameSaveType.Memory, true, false, null, false, 3, DateTime.UnixEpoch, DateTime.UnixEpoch, 1),
        };
        Assert.Equal(7, Pages.GamePlayPage.StateOf("7", saves));
        foreach (var value in new[] { null, "", "8", "9", "-7", "+7", " 7", "7a", "7.0", "99999999999999999999" }) Assert.Null(Pages.GamePlayPage.StateOf(value, saves));

        await using var host = await Host.StartAsync();
        var id = await host.CreateStateAsync(host.Member, [1, 2, 3]);

        var (_, own) = await DownloadsPageTests.GetAsync(host.App, "/play/1?state=" + id, host.Member.Session);
        Assert.Contains("data-start-state=\"" + id + "\"", own);
        Assert.Matches("<a[^>]* data-back[^>]*href=\"/title/|<a[^>]*href=\"/title/[^>]* data-back", own);     // Return.js leads it to where the person came from (decision 1061 of base)
        Assert.Contains("href=\"/title/", own);
        Assert.DoesNotContain("href=\"/games/files\"", own);
        var (status, foreign) = await DownloadsPageTests.GetAsync(host.App, "/play/1?state=" + id, host.Admin.Session);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain("data-start-state", foreign);
    }

    [Fact]
    public async Task TheRomStaysInTheBrowserAndEveryStartStillAsksForTheRight()
    {
        await using var host = await Host.StartAsync();
        var folder = Directory.CreateTempSubdirectory("jularr-rom").FullName;
        try
        {
            var file = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "Games")).FullName, "Example Quest (USA).gba");
            await File.WriteAllBytesAsync(file, [1, 2, 3, 4]);
            await host.Db.ExecAsync($"UPDATE \"StorageMounts\" SET \"SharePath\" = '{folder}'");

            async Task<(HttpStatusCode Status, string Cache, string? Mark, byte[] Body)> RomAsync(Person? who, string? mark = null)
            {
                using var answer = await host.SendAsync(HttpMethod.Get, Root + "/rom", who, mark: mark);
                return (answer.StatusCode, answer.Headers.CacheControl?.ToString() ?? "", answer.Headers.ETag?.ToString(), await answer.Content.ReadAsByteArrayAsync());
            }

            var first = await RomAsync(host.Member);
            Assert.Equal((HttpStatusCode.OK, "no-cache, private"), (first.Status, first.Cache));
            Assert.Equal([1, 2, 3, 4], first.Body);
            Assert.StartsWith("\"", first.Mark);

            var again = await RomAsync(host.Member, first.Mark);
            Assert.Equal((HttpStatusCode.NotModified, "no-cache, private"), (again.Status, again.Cache));
            Assert.Empty(again.Body);

            await File.WriteAllBytesAsync(file, [5, 6, 7, 8, 9]);
            var changed = await RomAsync(host.Member, first.Mark);
            Assert.Equal(HttpStatusCode.OK, changed.Status);
            Assert.Equal([5, 6, 7, 8, 9], changed.Body);
            Assert.NotEqual(first.Mark, changed.Mark);

            // the right mark opens nothing without the right
            var signedOut = await RomAsync(null, changed.Mark);
            await host.Db.ExecAsync(HideFromMember);
            var hidden = await RomAsync(host.Member, changed.Mark);
            foreach (var (refused, status) in new[] { (signedOut, HttpStatusCode.Unauthorized), (hidden, HttpStatusCode.NotFound) })
            {
                Assert.Equal((status, "no-store, private"), (refused.Status, refused.Cache));
                Assert.Null(refused.Mark);
                Assert.Equal(-1, refused.Body.AsSpan().IndexOf<byte>([5, 6, 7, 8, 9]));
            }

            using var memory = await host.SendAsync(HttpMethod.Get, Root + "/memory", host.Admin);
            Assert.Equal("no-store, private", memory.Headers.CacheControl?.ToString());
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static byte[] Json(string text) => System.Text.Encoding.UTF8.GetBytes(text);

    private static async Task<string> ControlsAsync(Host host, Person who)
    {
        using var response = await host.SendAsync(HttpMethod.Get, Root + "/controls", who);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task ControlsBelongToOneProfileAndSystemAndResetRemovesThem()
    {
        await using var host = await Host.StartAsync();
        const string Empty = "{\"keyboard\":[],\"gamepad\":[]}";
        const string Mine = "{\"keyboard\":[\"0=z\",\"8=x\"],\"gamepad\":[\"8=BUTTON_2\"]}";

        Assert.Equal(Empty, await ControlsAsync(host, host.Member));
        Assert.Equal(HttpStatusCode.NoContent, await host.StatusAsync(HttpMethod.Put, Root + "/controls", host.Member, Json(Mine)));
        Assert.Equal(Mine, await ControlsAsync(host, host.Member));
        Assert.Equal(Empty, await ControlsAsync(host, host.Admin));

        // another person's writes and reset leave the row alone
        Assert.Equal(HttpStatusCode.NoContent, await host.StatusAsync(HttpMethod.Put, Root + "/controls", host.Admin, Json("{\"keyboard\":[\"8=p\"],\"gamepad\":[]}")));
        Assert.Equal(HttpStatusCode.NoContent, await host.StatusAsync(HttpMethod.Delete, Root + "/controls", host.Admin));
        Assert.Equal(Mine, await ControlsAsync(host, host.Member));

        // nothing that differs is no row, and so is a reset
        Assert.Equal(HttpStatusCode.NoContent, await host.StatusAsync(HttpMethod.Put, Root + "/controls", host.Member, Json(Empty)));
        Assert.Equal(Empty, await ControlsAsync(host, host.Member));
        Assert.Equal(HttpStatusCode.NoContent, await host.StatusAsync(HttpMethod.Put, Root + "/controls", host.Member, Json(Mine)));
        Assert.Equal(HttpStatusCode.NoContent, await host.StatusAsync(HttpMethod.Delete, Root + "/controls", host.Member));
        Assert.Equal(Empty, await ControlsAsync(host, host.Member));
    }

    [Theory]
    [InlineData("{\"keyboard\":[\"13=x\"],\"gamepad\":[]}")]
    [InlineData("{\"keyboard\":[\"99=x\"],\"gamepad\":[]}")]
    [InlineData("{\"keyboard\":[\"-1=x\"],\"gamepad\":[]}")]
    [InlineData("{\"keyboard\":[\"8=escape\"],\"gamepad\":[]}")]
    [InlineData("{\"keyboard\":[\"8=f5\"],\"gamepad\":[]}")]
    [InlineData("{\"keyboard\":[\"8=left window key\"],\"gamepad\":[]}")]
    [InlineData("{\"keyboard\":[\"8=nonsense\"],\"gamepad\":[]}")]
    [InlineData("{\"keyboard\":[\"8=x\",\"8=z\"],\"gamepad\":[]}")]
    [InlineData("{\"keyboard\":[\"8\"],\"gamepad\":[]}")]
    [InlineData("{\"keyboard\":[null],\"gamepad\":[]}")]
    [InlineData("{\"keyboard\":[],\"gamepad\":[\"8=x\"]}")]
    [InlineData("{\"keyboard\":[\"0=a\",\"1=a\",\"2=a\",\"3=a\",\"4=a\",\"5=a\",\"6=a\",\"7=a\",\"8=a\",\"9=a\",\"10=a\",\"11=a\",\"12=a\",\"16=a\",\"17=a\",\"18=a\",\"19=a\",\"0=a\",\"1=a\",\"2=a\",\"3=a\"],\"gamepad\":[]}")]
    [InlineData("{\"keyboard\":[]}")]
    [InlineData("not json")]
    public async Task ControlsRefuseUnknownButtonsAndValues(string body)
    {
        await using var host = await Host.StartAsync();
        Assert.Equal(HttpStatusCode.BadRequest, await host.StatusAsync(HttpMethod.Put, Root + "/controls", host.Member, Json(body)));
        Assert.Equal("{\"keyboard\":[],\"gamepad\":[]}", await ControlsAsync(host, host.Member));
    }

    [Fact]
    public async Task ControlsRefuseAnOverLongBody()
    {
        await using var host = await Host.StartAsync();
        var body = Json("{\"keyboard\":[],\"gamepad\":[],\"padding\":\"" + new string('a', 4000) + "\"}");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, await host.StatusAsync(HttpMethod.Put, Root + "/controls", host.Member, body));
    }

    [Fact]
    public async Task EveryDoorNeedsASessionAndEveryWriteTheTokenAndTheOwnPage()
    {
        await using var host = await Host.StartAsync();
        var entry = await host.CreateStateAsync(host.Member, [1, 2, 3]);

        foreach (var path in Reads(entry)) Assert.Equal(HttpStatusCode.Unauthorized, await host.StatusAsync(HttpMethod.Get, path, null));
        foreach (var (method, path) in Writes(entry))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await host.StatusAsync(method, path, null, [1]));
            Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync(method, path, host.Member, [1], token: ""));
            Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync(method, path, host.Member, [1], token: host.Admin.Token));
            Assert.Equal(HttpStatusCode.Forbidden, await host.StatusAsync(method, path, host.Member, [1], origin: "https://other.example.com"));
        }
    }

    [Fact]
    public async Task SaveMemoryGoesInAndOutAsBytesAndAnOlderRevisionDoesNotReplaceIt()
    {
        await using var host = await Host.StartAsync();
        Assert.Equal(HttpStatusCode.NoContent, await host.StatusAsync(HttpMethod.Get, Root + "/memory", host.Member));

        Assert.Equal(HttpStatusCode.OK, await host.StatusAsync(HttpMethod.Put, Root + "/memory?basedOn=0", host.Member, [1, 0, 255]));
        using var read = await host.SendAsync(HttpMethod.Get, Root + "/memory", host.Member);
        Assert.Equal(new byte[] { 1, 0, 255 }, await read.Content.ReadAsByteArrayAsync());
        Assert.True(read.Headers.CacheControl is { Private: true, NoStore: true });
        var revision = Assert.Single(read.Headers.GetValues(GamePlayDoors.RevisionHeader));
        Assert.Equal(HttpStatusCode.OK, await host.StatusAsync(HttpMethod.Put, Root + "/memory?basedOn=" + revision, host.Member, [2]));

        using var stale = await host.SendAsync(HttpMethod.Put, Root + "/memory?basedOn=" + revision, host.Member, [9]);
        using var json = JsonDocument.Parse(await stale.Content.ReadAsStringAsync());
        Assert.False(json.RootElement.GetProperty("isCurrent").GetBoolean());
        using var after = await host.SendAsync(HttpMethod.Get, Root + "/memory", host.Member);
        Assert.Equal(new byte[] { 2 }, await after.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task AnotherPersonsSaveAndAHiddenOrUnknownGameAreNotFound()
    {
        await using var host = await Host.StartAsync();
        var entry = await host.CreateStateAsync(host.Admin, [1, 2, 3]);

        // the member sees the game, but not the admin's entry
        Assert.Equal(HttpStatusCode.NotFound, await host.StatusAsync(HttpMethod.Get, Root + "/saves/entries/" + entry + "/data", host.Member));
        Assert.Equal(HttpStatusCode.NotFound, await host.StatusAsync(HttpMethod.Put, Root + "/saves/entries/" + entry + "/name", host.Member, [65]));
        Assert.Equal(HttpStatusCode.NotFound, await host.StatusAsync(HttpMethod.Delete, Root + "/saves/entries/" + entry, host.Member));
        Assert.Equal(HttpStatusCode.OK, await host.StatusAsync(HttpMethod.Get, Root + "/saves/entries/" + entry + "/data", host.Admin));
        Assert.Equal(HttpStatusCode.NotFound, await host.StatusAsync(HttpMethod.Get, "/play/99/memory", host.Member));

        var own = await host.CreateStateAsync(host.Member, [4]);
        await host.Db.ExecAsync(HideFromMember);
        foreach (var path in Reads(own)) Assert.Equal(HttpStatusCode.NotFound, await host.StatusAsync(HttpMethod.Get, path, host.Member));
        foreach (var (method, path) in Writes(own)) Assert.Equal(HttpStatusCode.NotFound, await host.StatusAsync(method, path, host.Member, path.Contains("/memory") || path.Contains("/states") || path.EndsWith("/name") ? [65] : []));
    }

    [Fact]
    public async Task ThePlayPageIsNotFoundForAGameThatIsNotVisible()
    {
        await using var host = await Host.StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await DownloadsPageTests.GetAsync(host.App, "/play/1", host.Member.Session)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(host.App, "/play/99", host.Member.Session)).Status);

        await host.Db.ExecAsync(HideFromMember);
        var (status, body) = await DownloadsPageTests.GetAsync(host.App, "/play/1", host.Member.Session);
        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.DoesNotContain("Example Quest", body);
    }

    [Fact]
    public async Task ContentOverTheBackendsLimitsIsRefused()
    {
        await using var host = await Host.StartAsync();
        var memory = new byte[16 * 1024 * 1024 + 1];
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, await host.StatusAsync(HttpMethod.Put, Root + "/memory", host.Member, memory));
        const int picture = 512 * 1024 + 1;
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, await host.StatusAsync(HttpMethod.Post, Root + "/states?picture=" + picture, host.Member, new byte[picture + 1]));
        Assert.Equal(HttpStatusCode.BadRequest, await host.StatusAsync(HttpMethod.Post, Root + "/states?picture=5", host.Member, [1]));
        Assert.Equal(HttpStatusCode.BadRequest, await host.StatusAsync(HttpMethod.Post, Root + "/play-time?seconds=301", host.Member));
        Assert.Equal(0L, Convert.ToInt64((await host.Db.ColumnAsync("SELECT count(*)::text FROM \"GameSaveEntries\""))[0]));
    }
}
