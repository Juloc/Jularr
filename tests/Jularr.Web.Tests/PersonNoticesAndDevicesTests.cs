using System.Net;

namespace Jularr.Web.Tests;

/// <summary>
/// What a person had on the old pages and keeps on the new ones: Jularr's notices reach base's bell once, in their language, unless the kind is muted (the switches of /settings/notices),
/// and the paired TVs and apps on /settings/devices are renamed and taken away, asking first.
/// </summary>
public sealed class PersonNoticesAndDevicesTests
{
    private static async Task<string> FormTokenAsync(Browser browser, string path) =>
        System.Text.RegularExpressions.Regex.Match((await browser.GetAsync(path)).Body, "name=\"_token\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;

    private static async Task<HttpResponseMessage> PostAsync(Browser browser, string path, params (string Name, string Value)[] fields) =>
        await browser.SendAsync(HttpMethod.Post, path, new FormUrlEncodedContent([new("_token", await FormTokenAsync(browser, path)), .. fields.Select(field => new KeyValuePair<string, string>(field.Name, field.Value))]),
            ("Origin", "http://localhost"));

    private static Task RequestAsync(Install install, long work, long request) => install.Db.ExecAsync($"""
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES ({work}, 1, 'Made-up film {work}');
        INSERT INTO "AcquisitionRequests" ("Id", "WorkId", "RequestedByProfileId", "RequestedByAccountId", "UiLocaleId")
        SELECT {request}, {work}, "ProfileId", "AccountId", (SELECT min("Id") FROM "UiLocales") FROM "AccountProfiles" WHERE "AccountId" = {install.Member}
        """);

    private static async Task ApproveAsync(Browser owner, long request)
    {
        using var decided = await owner.ApiAsync(HttpMethod.Put, "/api/v1/admin/requests/" + request, new { acquisitionRequestStatusTypeId = 2, version = 1 });
        Assert.True(decided.StatusCode == HttpStatusCode.OK, await decided.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ADecisionReachesTheBellOnceInThePersonsLanguageAndAMutedKindDoesNot()
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync(null);
        await install.Db.ExecAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = TRUE WHERE \"Key\" IN ('Library', 'Requests', 'Acquisition', 'Notifications')");
        var owner = await program.SignedInAsync("olivia", Install.OwnerPassword);
        var member = await program.SignedInAsync("ulrich", Install.MemberPassword);
        var person = await install.PersonAsync(install.Member);
        var mine = $"SELECT coalesce(string_agg(kind || '|' || key || '|' || title || '|' || body || '|' || link, ';' ORDER BY id), '') FROM base.notifications WHERE user_id = '{person}'";

        await RequestAsync(install, 500, 900);
        await ApproveAsync(owner, 900);
        // the bell is told after the write, so the answer of the approval may come first
        var told = await install.ScalarAsync(mine);
        for (var waited = 0; told.Length == 0 && waited < 100; waited++)
        {
            await Task.Delay(100);
            told = await install.ScalarAsync(mine);
        }
        Assert.Matches("^jularr\\.approved\\|work-500\\|[^|]+\\|Made-up film 500\\|/title/500$", told);

        // the person mutes the kind on the new page: what was muted stays muted, for the bell and for Jularr's own list
        var (status, _, body) = await member.GetAsync("/settings/notices");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("kind1", body);
        Assert.DoesNotContain("kind5", body);
        using (var saved = await PostAsync(member, "/settings/notices", ("kind2", "1"), ("kind3", "1"))) Assert.Equal(HttpStatusCode.SeeOther, saved.StatusCode);
        Assert.Equal("1", await install.ScalarAsync("SELECT string_agg(\"NotificationTypeId\"::text, ',') FROM \"MutedNotificationTypes\""));
        await RequestAsync(install, 501, 901);
        await ApproveAsync(owner, 901);
        Assert.Equal(told, await install.ScalarAsync(mine));
    }

    [Fact]
    public async Task APairedDeviceIsListedRenamedAndTakenAwayOnlyByItsOwnPerson()
    {
        await using var install = await Install.ExistingAsync();
        await using var program = await install.StartAsync(null);
        await install.Db.ExecAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = TRUE WHERE \"Key\" = 'Devices'");
        var member = await program.SignedInAsync("ulrich", Install.MemberPassword);
        var owner = await program.SignedInAsync("olivia", Install.OwnerPassword);
        var id = await install.ScalarAsync($"""
            INSERT INTO "AccountSessions" ("AccountId", "ActiveProfileId", "TokenHash", "ExpiresAt", "DeviceName", "DevicePlatform")
            SELECT "AccountId", "ProfileId", sha256('made-up'), now() + interval '30 days', 'Living room', 'Android TV' FROM "AccountProfiles" WHERE "AccountId" = {install.Member}
            RETURNING "PublicId"::text
            """);

        // more browser sign-ins after it than one page of sessions holds: the paired device is still found
        await install.Db.ExecAsync($"""
            INSERT INTO "AccountSessions" ("AccountId", "ActiveProfileId", "TokenHash", "CreatedAt", "ExpiresAt")
            SELECT "AccountId", "ProfileId", sha256(('browser-' || n)::bytea), now() + interval '1 minute', now() + interval '30 days'
            FROM "AccountProfiles", generate_series(1, 130) AS n WHERE "AccountId" = {install.Member}
            """);

        Assert.Contains("Living room", (await member.GetAsync("/settings/devices")).Body);
        Assert.DoesNotContain("Living room", (await owner.GetAsync("/settings/devices")).Body);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/settings/devices/" + id)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/settings/devices/" + id + "/remove")).Status);

        using (var saved = await PostAsync(member, "/settings/devices/" + id, ("name", "Kitchen"), ("quality", "3"))) Assert.Equal(HttpStatusCode.SeeOther, saved.StatusCode);
        Assert.Equal("Kitchen|3", await install.ScalarAsync($"SELECT \"DeviceName\" || '|' || \"PlaybackQuality\" FROM \"AccountSessions\" WHERE \"PublicId\" = '{id}'"));

        // asking is not taking away
        Assert.Contains("Kitchen", (await member.GetAsync("/settings/devices/" + id + "/remove")).Body);
        var revoked = $"SELECT (\"RevokedAt\" IS NOT NULL)::text FROM \"AccountSessions\" WHERE \"PublicId\" = '{id}'";
        Assert.Equal("false", await install.ScalarAsync(revoked));
        using (var removed = await member.ConfirmBaseAsync("/settings/devices/" + id + "/remove", "devices.remove")) Assert.True((int)removed.StatusCode < 400, removed.StatusCode.ToString());
        Assert.Equal("true", await install.ScalarAsync(revoked));
        Assert.DoesNotContain("Kitchen", (await member.GetAsync("/settings/devices")).Body);
    }
}
