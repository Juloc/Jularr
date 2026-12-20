using System.Net;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

public sealed class VpnPageTests
{
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Vpn';
        INSERT INTO "VpnProfiles" ("Id", "Name", "ProtectedConfiguration", "EndpointHost", "EndpointPort", "TunnelAddresses", "DnsServers", "HasIpv6Route")
            VALUES (1, 'Made-up profile', '\x00', 'vpn.example.test', 51820, '{10.0.0.2/32}', '{10.0.0.1}', FALSE);
        INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "Host", "UseSsl") VALUES (1, 'Made-up news server', 6, 'news.example.com', TRUE);
        INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl", "ProtectedApiKey") VALUES (2, 'Made-up SABnzbd', 2, 'http://192.0.2.10:8080', '\x00');
        INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl") VALUES (3, 'Made-up Anna', 5, 'https://annas-archive.example.com');
        INSERT INTO "Providers" ("Key", "IsEnabled") VALUES ('tmdb', TRUE), ('plex', TRUE) ON CONFLICT ("Key") DO NOTHING;
        """;

    [Fact]
    public async Task AdminSeesProfilesAndTheSwitchableSourcesAndAMemberGetsNoAccess()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/downloads/vpn", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Made-up profile", body);
        // the VPN is a tab of the Downloads area, marked as the current one
        Assert.Contains("href=\"/downloads/queue\"", body);
        Assert.Matches("aria-current=\"page\"[^>]*href=\"/downloads/vpn\"|href=\"/downloads/vpn\"[^>]*aria-current=\"page\"", body);
        // a stopped tunnel is the quiet paused state chip, not a badge
        Assert.Matches("class=\"schip paused\".{0,200}gestoppt", body.ReplaceLineEndings(" "));
        Assert.Contains("Made-up news server", body);
        Assert.Contains("Made-up Anna", body);
        Assert.Contains("TMDB", body);
        Assert.DoesNotContain(">tmdb<", body);
        Assert.Contains("Quellen-Browser", body);
        Assert.Contains("wartet", body);
        Assert.Contains("href=\"/Admin/Network\"", body);
        // the LAN-only ones carry no switch and are not listed
        Assert.DoesNotContain("Made-up SABnzbd", body);
        Assert.DoesNotContain(">plex<", body);
        Assert.DoesNotContain("<style", body);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/downloads/vpn", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Made-up profile", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task ASwitchPostsOnceAndIsSavedAndALanOnlySourceCannotBeSwitched()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, _, location) = await DownloadsPageTests.PostAsync(app, "/vpn/switch/connection-1", admin, ("active", "1"), ("next", "/downloads/vpn"));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/downloads/vpn", location);
        Assert.Equal("true", (await db.ColumnAsync("""SELECT "UseVpn"::text FROM "AcquisitionConnections" WHERE "Id" = 1""")).Single());
        var (_, page) = await DownloadsPageTests.GetAsync(app, "/downloads/vpn", admin);
        Assert.Contains("aria-checked=\"true\"", page);

        await DownloadsPageTests.PostAsync(app, "/vpn/switch/browser", admin, ("active", "1"), ("next", "/downloads/vpn"));
        Assert.Equal("true", (await db.ColumnAsync("""SELECT "BrowserUseVpn"::text FROM "InstanceSettings" WHERE "Id" = 1""")).Single());
        await DownloadsPageTests.PostAsync(app, "/vpn/switch/connection-1", admin, ("active", "0"), ("next", "/downloads/vpn"));
        Assert.Equal("false", (await db.ColumnAsync("""SELECT "UseVpn"::text FROM "AcquisitionConnections" WHERE "Id" = 1""")).Single());

        // only "0" or "1" is a switch
        var (odd, _, _) = await DownloadsPageTests.PostAsync(app, "/vpn/switch/connection-1", admin, ("active", "2"), ("next", "/downloads/vpn"));
        Assert.NotEqual(HttpStatusCode.SeeOther, odd);
        Assert.Equal("false", (await db.ColumnAsync("""SELECT "UseVpn"::text FROM "AcquisitionConnections" WHERE "Id" = 1""")).Single());

        // SABnzbd is LAN-only: the backend refuses it and nothing changes
        var (refused, _, _) = await DownloadsPageTests.PostAsync(app, "/vpn/switch/connection-2", admin, ("active", "1"), ("next", "/downloads/vpn"));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("false", (await db.ColumnAsync("""SELECT "UseVpn"::text FROM "AcquisitionConnections" WHERE "Id" = 2""")).Single());
        await app.StopAsync();
    }
}
