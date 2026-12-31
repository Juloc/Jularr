using System.Net;
using Base.Accounts;
using Base.Service;
using Jularr.Web.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

public sealed class UserSettingsPageTests
{
    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    private static async Task<(TestDatabase Db, Microsoft.AspNetCore.Builder.WebApplication App, string Member)> StartAsync()
    {
        var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync("""UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'Playback')""");
        var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        return (db, app, member);
    }

    [Fact]
    public async Task AMemberOpensPlaybackAndSavesItAndAWrongSpeedShowsTheFormAgain()
    {
        var (db, app, member) = await StartAsync();
        await using var _ = db;
        await using var __ = app;
        var (status, body) = await DownloadsPageTests.GetAsync(app, PlaybackSettingsPage.Path, member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Sprache des Tons", body);
        Assert.Contains("Tempo", body);
        Assert.DoesNotContain("<style", body);

        (string, string)[] Fields(string speed) =>
            [("audio", "de"), ("subtitle_mode", "3"), ("subtitles", "en"), ("subtitles2", ""), ("speed", speed), ("autoplay", "1"), ("intro", "3"), ("outro", "1"), ("screen", "1")];
        var (wrongStatus, wrongBody, _) = await DownloadsPageTests.PostAsync(app, PlaybackSettingsPage.Path, member, Fields("9.00"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrongStatus);
        Assert.Contains("Sprache des Tons", wrongBody);
        Assert.Equal("0", await OneAsync(db, """SELECT count(*)::text FROM "ProfilePlaybackPreferences" WHERE "Speed" = 9"""));

        var (saved, _, location) = await DownloadsPageTests.PostAsync(app, PlaybackSettingsPage.Path, member, Fields("1.50"));
        Assert.True(saved is HttpStatusCode.Redirect or HttpStatusCode.SeeOther, saved.ToString());
        Assert.Equal(PlaybackSettingsPage.Path, location);
        Assert.Equal("1", await OneAsync(db, """SELECT count(*)::text FROM "ProfilePlaybackPreferences" WHERE "AudioLanguage" = 'de' AND "SubtitleLanguage" = 'en' AND "Speed" = 1.5 AND "SubtitleModeTypeId" = 3 AND "IntroSkipModeTypeId" = 3 AND "OutroSkipModeTypeId" = 1 AND NOT "AutoplayPreviews" """));
        var (_, again) = await DownloadsPageTests.GetAsync(app, PlaybackSettingsPage.Path, member);
        Assert.Contains("1.50", again);
        await app.StopAsync();
    }

    [Fact]
    public async Task AMemberChangesTheNameAndTheColourOfTheSignAndTheLanguagesStay()
    {
        var (db, app, member) = await StartAsync();
        await using var _ = db;
        await using var __ = app;
        const string Mine = "FROM \"Profiles\" WHERE \"DisplayName\" = 'Mika B.'";
        await DownloadsPageTests.PostAsync(app, LanguageSettingsPage.Path, member, ("first", "de"), ("second", "en"), ("original", "1"));
        var (status, body) = await DownloadsPageTests.GetAsync(app, NameSettingsPage.Path, member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Farbe des App-Symbols", body);
        Assert.Contains("data-apart", body);

        (string, string)[] Fields(string name, string colour) => [("name", name), ("accent", colour), ("accent_custom", "#888888"), ("accent_custom_was", "#888888")];
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await DownloadsPageTests.PostAsync(app, NameSettingsPage.Path, member, Fields("  ", "#2e7d32"))).Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await DownloadsPageTests.PostAsync(app, NameSettingsPage.Path, member, Fields(new string('x', 101), "#2e7d32"))).Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await DownloadsPageTests.PostAsync(app, NameSettingsPage.Path, member, Fields("Mika B.", "red"))).Status);
        Assert.Equal("0", await OneAsync(db, "SELECT count(*)::text " + Mine));

        var (saved, _, location) = await DownloadsPageTests.PostAsync(app, NameSettingsPage.Path, member, Fields("Mika B.", "#2e7d32"));
        Assert.True(saved is HttpStatusCode.Redirect or HttpStatusCode.SeeOther, saved.ToString());
        Assert.Equal(NameSettingsPage.Path, location);
        Assert.Equal("#2e7d32 de en true", await OneAsync(db, "SELECT \"AccentHex\" || ' ' || \"FirstContentLanguage\" || ' ' || \"SecondContentLanguage\" || ' ' || \"LanguageUsesOriginal\"::text " + Mine));
        // the first swatch is Jularr's own colour
        await DownloadsPageTests.PostAsync(app, NameSettingsPage.Path, member, Fields("Mika B.", ""));
        Assert.Equal("#8040f7", await OneAsync(db, "SELECT \"AccentHex\" " + Mine));
        await app.StopAsync();
    }

    [Fact]
    public async Task AMemberOpensLanguagesAndSavesAndAStrangerGetsNoAccount()
    {
        var (db, app, member) = await StartAsync();
        await using var _ = db;
        await using var __ = app;
        var (status, body) = await DownloadsPageTests.GetAsync(app, LanguageSettingsPage.Path, member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Erste Inhaltssprache", body);
        Assert.Contains("Zuletzt die Originalsprache", body);
        Assert.DoesNotContain("<style", body);

        var (saved, _, location) = await DownloadsPageTests.PostAsync(app, LanguageSettingsPage.Path, member, ("first", "fr"), ("second", "de"), ("hidden", "Music"), ("has_media", "1"));
        Assert.True(saved is HttpStatusCode.Redirect or HttpStatusCode.SeeOther, saved.ToString());
        Assert.Equal(LanguageSettingsPage.Path, location);
        // "uses original" was not ticked, so it is off now; the name stays as it was
        Assert.Equal("1", await OneAsync(db, """SELECT count(*)::text FROM "Profiles" WHERE "FirstContentLanguage" = 'fr' AND "SecondContentLanguage" = 'de' AND NOT "LanguageUsesOriginal" AND "DisplayName" = 'p' """));

        var users = app.Services.GetRequiredService<UserStore>();
        var stranger = await users.CreateAsync("stranger", "", "made-up-secret", true, [], ["member"], false, noTotp: true);
        var token = await app.Services.GetRequiredService<SessionStore>().CreateAsync(stranger.Id, "192.0.2.7", "test");
        foreach (var path in new[] { PlaybackSettingsPage.Path, LanguageSettingsPage.Path })
        {
            var (strangerStatus, strangerBody) = await DownloadsPageTests.GetAsync(app, path, token);
            Assert.Equal(HttpStatusCode.Forbidden, strangerStatus);
            Assert.DoesNotContain("Sprache", strangerBody);
        }

        await app.StopAsync();
    }
}
