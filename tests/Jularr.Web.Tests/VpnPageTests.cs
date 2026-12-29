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
        Assert.Contains("href=\"/downloads/blocked\"", body);
        // the VPN is a tab of the Downloads area, marked as the current one
        Assert.Contains("href=\"/downloads/queue\"", body);
        Assert.Matches("aria-current=\"page\"[^>]*href=\"/downloads/vpn\"|href=\"/downloads/vpn\"[^>]*aria-current=\"page\"", body);
        // a stopped tunnel is a state tag with its words; the row has the check icon and, as the tunnel is not running, no stop icon
        Assert.Contains("gestoppt", body);
        Assert.Contains("aria-label=\"Prüfen\"", body);
        Assert.DoesNotContain("aria-label=\"Stoppen\"", body);
        // ONE main action (check the first tunnel) and the profile link in the "⋮", no text link in the head
        Assert.Contains("Tunnel prüfen", body);
        Assert.Contains("href=\"/Admin/Network\"", body);
        Assert.Contains("Profil hinzufügen oder bearbeiten", body);
        Assert.DoesNotContain("Profile bearbeiten", body);
        // one short line instead of a warning per group, no notice box
        Assert.Contains("Mit VPN und ohne Tunnel wartet eine Quelle, statt direkt zu verbinden.", body);
        Assert.DoesNotContain("class=\"notice", PageContent.Of(body));
        // ONE table of the sources with the kind column and the switch column
        Assert.Contains("Made-up news server", body);
        Assert.Contains("Made-up Anna", body);
        Assert.Contains("Usenet-Server", body);
        Assert.Contains("Direkte Quelle", body);
        Assert.Contains("Metadaten", body);
        Assert.Contains("TMDB", body);
        Assert.DoesNotContain(">tmdb<", body);
        Assert.Contains("Quellen-Browser", body);
        Assert.Contains("Über das VPN", body);
        // the LAN-only ones carry no switch and are not listed
        Assert.DoesNotContain("Made-up SABnzbd", body);
        Assert.DoesNotContain(">plex<", body);
        Assert.DoesNotContain("<style", body);

        // the group filter in the bar
        var (_, direct) = await DownloadsPageTests.GetAsync(app, "/downloads/vpn?group=direct", admin);
        Assert.Contains("Made-up Anna", direct);
        Assert.DoesNotContain("Made-up news server", direct);
        Assert.Contains("<option value=\"direct\" selected>", direct);

        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/downloads/vpn", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Made-up profile", memberBody);
        await app.StopAsync();
    }

    [Fact]
    public async Task WithTheVpnModuleOffThePageSaysSoInsteadOfFailing()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await db.ExecAsync("""UPDATE "InstanceModules" SET "IsEnabled" = FALSE WHERE "Key" = 'Vpn';""");
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/downloads/vpn", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Das VPN-Modul ist aus", body);
        Assert.Contains("href=\"/admin/settings/features\"", body);
        Assert.DoesNotContain("Made-up profile", body);
        Assert.Contains("href=\"/downloads/blocked\"", body);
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

        // the filter stays after a switch
        var (_, _, kept) = await DownloadsPageTests.PostAsync(app, "/vpn/switch/connection-3", admin, ("active", "1"), ("next", "/downloads/vpn?group=direct"));
        Assert.Equal("/downloads/vpn?group=direct", kept);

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

    [Fact]
    public async Task AProfileIconStopsTheTunnelAndAMemberCannotPost()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, _, location) = await DownloadsPageTests.PostAsync(app, "/downloads/vpn?id=1", admin, ("do", "stop"), ("next", "/downloads/vpn"));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/downloads/vpn", location);
        var (unknown, _, _) = await DownloadsPageTests.PostAsync(app, "/downloads/vpn", admin, ("do", "check"), ("id", "x"));
        Assert.NotEqual(HttpStatusCode.SeeOther, unknown);
        var (memberStatus, _, _) = await DownloadsPageTests.PostAsync(app, "/vpn/switch/connection-1", member, ("active", "1"));
        Assert.NotEqual(HttpStatusCode.SeeOther, memberStatus);
        Assert.Equal("false", (await db.ColumnAsync("""SELECT "UseVpn"::text FROM "AcquisitionConnections" WHERE "Id" = 1""")).Single());
        await app.StopAsync();
    }
}
