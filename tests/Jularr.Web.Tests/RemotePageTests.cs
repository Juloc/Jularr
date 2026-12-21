using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

/// <summary>The settings area "Fernbedienung": a mapped member claims a TV's invite and controls that player, a person without a mapped account is refused, a post needs the form token, and nobody sees the state of another person's grant.</summary>
public sealed class RemotePageTests
{
    private const string Invite = "made-up-invite-for-tests";

    private static async Task<(WebApplication App, string Admin, string Member)> StartAsync(TestDatabase db)
    {
        await JularrSchema.InstallAsync(db);
        var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        await db.ExecAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = TRUE WHERE \"Key\" IN ('Library', 'Playback')");
        // a playback needs no film here: the TV's player is what the page reads, so the media columns may stay empty in this test database
        await db.ExecAsync("ALTER TABLE \"PlaybackSessions\" ALTER COLUMN \"MediaAssetId\" DROP NOT NULL, ALTER COLUMN \"StoredFileId\" DROP NOT NULL, ALTER COLUMN \"PlaybackModeTypeId\" DROP NOT NULL");
        return (app, admin, member);
    }

    // The TV of the member's account (a paired device session of its own) plays something and shows an invite, as CreateCompanionInvitationV1 stores it: the hash of the text, five minutes.
    // The controller is the member's own base session, which the first page visit makes.
    private static async Task ShowInviteAsync(WebApplication app, TestDatabase db, string member, bool reporting = true)
    {
        await DownloadsPageTests.GetAsync(app, "/settings/remote", member);
        await db.ExecAsync($"""
            INSERT INTO "AccountSessions" ("AccountId", "ActiveProfileId", "TokenHash", "ExpiresAt", "DevicePlatform", "DeviceName")
                SELECT account."Id", link."ProfileId", sha256('tv-session'::bytea), now() + interval '1 day', 'AndroidTV', 'TV'
                FROM "Accounts" account JOIN "AccountProfiles" link ON link."AccountId" = account."Id" WHERE account."Username" = 'ulrich';
            INSERT INTO "PlaybackSessions" ("PublicId", "ProfileId", "OwnerSessionId", "OwnerSessionRevision")
                SELECT gen_random_uuid(), tv."ActiveProfileId", tv."Id", tv."RotationRevision" FROM "AccountSessions" tv WHERE tv."DevicePlatform" = 'AndroidTV';
            INSERT INTO "PlaybackCompanionStates" ("PlaybackSessionId", "IsPlaying", "PositionMs", "DurationMs", "ReportedAt")
                SELECT "Id", FALSE, 83000, 2700000, {(reporting ? "now()" : "now() - interval '1 hour'")} FROM "PlaybackSessions";
            INSERT INTO "PlaybackCompanionInvitations" ("PlaybackSessionId", "TokenHash", "ExpiresAt")
                SELECT "Id", sha256(convert_to('{Invite}', 'UTF8')), now() + interval '5 minutes' FROM "PlaybackSessions";
            """);
    }

    private static async Task<string> ClaimAsync(WebApplication app, string member)
    {
        var (status, _, location) = await DownloadsPageTests.PostAsync(app, "/settings/remote", member, ("do", "claim"), ("token", Invite));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.StartsWith("/settings/remote?grant=", location);
        return location!;
    }

    private static async Task<HttpStatusCode> PostWithoutTokenAsync(WebApplication app, string token, params (string Name, string Value)[] fields)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/settings/remote");
        request.Headers.Add("Cookie", Cookies.SessionName(new AppId(JularrWebHost.AppIdValue), false) + "=" + token);
        request.Headers.Add("Origin", "http://localhost");
        request.Headers.Host = "localhost";
        request.Content = new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)));
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    [Fact]
    public async Task AMemberSeesTheInviteFormAndAStrangerIsRefused()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, _, member) = await StartAsync(db);
        await using var _ = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/settings/remote", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Einladung vom Fernseher", body);
        Assert.Contains("autocomplete=\"off\"", body);
        Assert.DoesNotContain("<style", body);

        var stranger = await app.Services.GetRequiredService<UserStore>().CreateAsync("stranger", "", "made-up-secret", true, [], ["member"], false, noTotp: true);
        var strangerToken = await app.Services.GetRequiredService<SessionStore>().CreateAsync(stranger.Id, "192.0.2.7", "test");
        var (strangerStatus, strangerBody) = await DownloadsPageTests.GetAsync(app, "/settings/remote", strangerToken);
        Assert.Equal(HttpStatusCode.Forbidden, strangerStatus);
        Assert.DoesNotContain("Einladung vom Fernseher", strangerBody);
        Assert.Equal(HttpStatusCode.Forbidden, (await DownloadsPageTests.PostAsync(app, "/settings/remote", strangerToken, ("do", "claim"), ("token", Invite))).Status);
        await app.StopAsync();
    }

    [Fact]
    public async Task ModuleOffShowsAnEmptyState()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, _, member) = await StartAsync(db);
        await using var _ = app;
        await db.ExecAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'Playback'");
        var (status, body) = await DownloadsPageTests.GetAsync(app, "/settings/remote", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Fernbedienung ist aus", body);
        Assert.DoesNotContain("Einladung vom Fernseher", body);
        await app.StopAsync();
    }

    [Fact]
    public async Task AClaimNeedsTheFormTokenAndLeadsToTheGrantWithoutTheInviteInAnyAddress()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, _, member) = await StartAsync(db);
        await using var _ = app;
        await ShowInviteAsync(app, db, member);

        Assert.Equal(HttpStatusCode.Forbidden, await PostWithoutTokenAsync(app, member, ("do", "claim"), ("token", Invite)));
        Assert.Equal(["0"], await db.ColumnAsync("SELECT count(*)::text FROM \"PlaybackCompanionGrants\""));

        // a wrong invite shows the form again with the reason, and the typed text is not written back
        var (wrongStatus, wrong, _) = await DownloadsPageTests.PostAsync(app, "/settings/remote", member, ("do", "claim"), ("token", "not-the-invite"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrongStatus);
        Assert.Contains("unbekannt, abgelaufen oder schon benutzt", wrong);
        Assert.DoesNotContain("not-the-invite", wrong);

        var location = await ClaimAsync(app, member);
        Assert.DoesNotContain(Invite, location);
        Assert.Equal(["1"], await db.ColumnAsync("SELECT count(*)::text FROM \"PlaybackCompanionGrants\""));

        var (status, page) = await DownloadsPageTests.GetAsync(app, location, member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Mit dem Fernseher verbunden", page);
        Assert.Contains("Pausiert: 1:23 / 45:00", page);
        Assert.Contains("value=\"play\"", page);
        Assert.Contains("value=\"disconnect\"", page);
        Assert.DoesNotContain(Invite, page);

        // the invite is used up
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await DownloadsPageTests.PostAsync(app, "/settings/remote", member, ("do", "claim"), ("token", Invite))).Status);
        await app.StopAsync();
    }

    [Fact]
    public async Task PlayAndSeekQueueOneCommandEachAndASilentTvShowsNoControls()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, _, member) = await StartAsync(db);
        await using var _ = app;
        await ShowInviteAsync(app, db, member);
        var location = await ClaimAsync(app, member);
        var grant = location["/settings/remote?grant=".Length..];

        var (status, _, back) = await DownloadsPageTests.PostAsync(app, location, member, ("do", "play"), ("grant", grant));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal(location, back);
        Assert.Equal(["1|play"], await db.ColumnAsync("SELECT count(*)::text || '|' || min(\"Action\") FROM \"PlaybackCompanionCommands\""));

        // one command at a time: the TV has not taken the first, so the next is refused and shown with the reason
        var (busyStatus, busy, _) = await DownloadsPageTests.PostAsync(app, location, member, ("do", "seek"), ("grant", grant), ("to", "10:00"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, busyStatus);
        Assert.Contains("noch einen Befehl", busy);
        Assert.Equal(["1"], await db.ColumnAsync("SELECT count(*)::text FROM \"PlaybackCompanionCommands\""));

        await db.ExecAsync("UPDATE \"PlaybackCompanionCommands\" SET \"FinishedAt\" = now()");
        var (badStatus, _, _) = await DownloadsPageTests.PostAsync(app, location, member, ("do", "seek"), ("grant", grant), ("to", "ten"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badStatus);
        Assert.Equal(HttpStatusCode.SeeOther, (await DownloadsPageTests.PostAsync(app, location, member, ("do", "seek"), ("grant", grant), ("to", "10:00"))).Status);
        Assert.Equal(["seek|600000"], await db.ColumnAsync("SELECT \"Action\" || '|' || \"PositionMs\" FROM \"PlaybackCompanionCommands\" WHERE \"Action\" = 'seek'"));

        await db.ExecAsync("UPDATE \"PlaybackCompanionStates\" SET \"ReportedAt\" = now() - interval '1 hour'");
        var (_, silent) = await DownloadsPageTests.GetAsync(app, location, member);
        Assert.Contains("Verbindung zum Fernseher ist weg", silent);
        Assert.DoesNotContain("value=\"pause\"", silent);
        Assert.DoesNotContain("value=\"play\"", silent);
        Assert.DoesNotContain("value=\"seek\"", silent);
        Assert.Contains("value=\"disconnect\"", silent);
        await app.StopAsync();
    }

    [Fact]
    public async Task AnotherPersonsGrantShowsNoStateAndCannotBeUsed()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, admin, member) = await StartAsync(db);
        await using var _ = app;
        await ShowInviteAsync(app, db, member);
        var location = await ClaimAsync(app, member);
        var grant = location["/settings/remote?grant=".Length..];

        var (status, body) = await DownloadsPageTests.GetAsync(app, location, admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain("1:23", body);
        Assert.DoesNotContain("value=\"play\"", body);
        Assert.Contains("beendet oder gehört nicht zu dir", body);
        Assert.Contains("Einladung vom Fernseher", body);

        var (playStatus, _, playBack) = await DownloadsPageTests.PostAsync(app, location, admin, ("do", "play"), ("grant", grant));
        Assert.Equal(HttpStatusCode.SeeOther, playStatus);
        Assert.Equal("/settings/remote", playBack);
        Assert.Equal(["0"], await db.ColumnAsync("SELECT count(*)::text FROM \"PlaybackCompanionCommands\""));
        await DownloadsPageTests.PostAsync(app, location, admin, ("do", "disconnect"), ("grant", grant));
        Assert.Equal(["0"], await db.ColumnAsync("SELECT count(*)::text FROM \"PlaybackCompanionGrants\" WHERE \"RevokedAt\" IS NOT NULL"));

        // a grant id that is no id at all is the same as a gone one
        var (junkStatus, junk) = await DownloadsPageTests.GetAsync(app, "/settings/remote?grant=nonsense", member);
        Assert.Equal(HttpStatusCode.OK, junkStatus);
        Assert.Contains("beendet oder gehört nicht zu dir", junk);
        await app.StopAsync();
    }

    [Fact]
    public async Task DisconnectRevokesTheGrantAndGoesBackToTheForm()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, _, member) = await StartAsync(db);
        await using var _ = app;
        await ShowInviteAsync(app, db, member);
        var location = await ClaimAsync(app, member);
        var grant = location["/settings/remote?grant=".Length..];

        var (status, _, back) = await DownloadsPageTests.PostAsync(app, location, member, ("do", "disconnect"), ("grant", grant));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/settings/remote", back);
        Assert.Equal(["1"], await db.ColumnAsync("SELECT count(*)::text FROM \"PlaybackCompanionGrants\" WHERE \"RevokedAt\" IS NOT NULL"));

        var (_, page) = await DownloadsPageTests.GetAsync(app, location, member);
        Assert.Contains("beendet oder gehört nicht zu dir", page);
        Assert.DoesNotContain("value=\"play\"", page);
        await app.StopAsync();
    }

    [Theory]
    [InlineData("83", 83000L)]
    [InlineData("1:23", 83000L)]
    [InlineData("1:02:03", 3723000L)]
    [InlineData(" 0:05 ", 5000L)]
    public void APositionIsSecondsOrMinutesAndSeconds(string text, long expected) => Assert.Equal(expected, Pages.RemotePage.ParsePosition(text));

    [Theory]
    [InlineData("")]
    [InlineData("a:b")]
    [InlineData("-5")]
    [InlineData("1:2:3:4")]
    [InlineData("1:")]
    [InlineData("999999")]
    public void ATextThatIsNoPositionIsRefused(string text) => Assert.Null(Pages.RemotePage.ParsePosition(text));

    [Fact]
    public void AClockShowsMinutesAndHoursOnlyWhenNeeded()
    {
        Assert.Equal("1:23", Pages.RemotePage.Clock(83000));
        Assert.Equal("45:00", Pages.RemotePage.Clock(2700000));
        Assert.Equal("1:02:03", Pages.RemotePage.Clock(3723000));
    }
}
