using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace Jularr.Web.Tests;

public sealed class BackupPageTests : IDisposable
{
    private const string Path = "/admin/system/backup";
    private const string OldName = "jularr-20260101-000000";

    // a folder of backups of its own and a folder next to it that must never be touched
    private readonly string _root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "jularr-backup-test-" + Guid.NewGuid().ToString("N"));
    private string Folder => System.IO.Path.Combine(_root, "backups");
    private string Victim => System.IO.Path.Combine(_root, "victim");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    // one backup without a manifest (so one made by another version: it cannot be restored), the folder named in the settings, and a few settings that are not the defaults
    private async Task<TestDatabase> SeedAsync()
    {
        foreach (var dir in new[] { System.IO.Path.Combine(Folder, OldName), Victim })
        {
            Directory.CreateDirectory(dir);
            await File.WriteAllTextAsync(System.IO.Path.Combine(dir, "database.dump"), "made-up dump");
        }

        var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync($"""
            UPDATE "InstanceSettings" SET "Name" = 'Made-up home', "BackupPath" = '{Folder}', "BackupIntervalHours" = 24, "BackupKeep" = 7,
                "LibraryScanIntervalHours" = 5, "HistoryRetentionDays" = 77, "CollectionLimit" = 123, "PublicUrl" = 'https://jularr.example.com/' WHERE "Id" = 1;
            """);
        return db;
    }

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    // the instance settings other than the backup ones, as one text
    private static Task<string> OthersAsync(TestDatabase db) => OneAsync(db, """
        SELECT concat_ws('|', "Name", "UiLocaleId", "ReadingCacheBytes", "ReadingCacheWorks", "UsersConfirmSources", "LibraryScanIntervalHours", "HistoryRetentionDays", "HistoryMegabytes",
            "CollectionLimit", "UnitGroupLimit", "SubtitleLanguages", "PublicUrl", "TrustedProxies", "ProviderSyncIntervalMinutes", "WantedSearchIntervalMinutes") FROM "InstanceSettings" WHERE "Id" = 1
        """);

    private static async Task<string> BackupSettingsAsync(TestDatabase db) => await OneAsync(db, """SELECT concat_ws('|', "BackupIntervalHours", "BackupKeep", "BackupPath") FROM "InstanceSettings" WHERE "Id" = 1""");

    // a post with or without the form's token (the session's, sent as the header)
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

    private static (string, string)[] Settings(string interval, string keep, string folder, string version) => [("interval", interval), ("keep", keep), ("folder", folder), ("version", version)];

    // the version the settings form is shown with
    private static Task<string> VersionAsync(TestDatabase db) => OneAsync(db, """SELECT "Version"::text FROM "InstanceSettings" WHERE "Id" = 1""");

    [Fact]
    public async Task AdminSeesTheListWithTheReasonAndTheSettingsAndAMemberIsRefused()
    {
        await using var db = await SeedAsync();
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, Path, admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Sicherungen", body);
        // the backup of the folder: its kind, why it cannot be restored (so no link to a restore), the link to the question before a delete
        Assert.Contains("automatisch", body);
        Assert.Contains("von einer anderen Jularr-Version erstellt", body);
        Assert.DoesNotContain("/restore\"", body);
        Assert.Contains("href=\"" + Path + "/" + OldName + "/delete\"", body);
        // the settings card carries what is stored, the tab row is the entry's
        Assert.Contains("value=\"24\"", body);
        Assert.Contains("value=\"7\"", body);
        Assert.Contains("value=\"" + Folder + "\"", body);
        Assert.Contains("href=\"/admin/system\"", body);
        Assert.DoesNotContain("<style", body);

        foreach (var path in new[] { Path, Path + "/" + OldName + "/restore", Path + "/" + OldName + "/delete" })
        {
            var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, path, member);
            Assert.NotEqual(HttpStatusCode.OK, memberStatus);
            Assert.DoesNotContain(OldName, memberBody);
        }

        await app.StopAsync();
    }

    [Fact]
    public async Task CreateNeedsTheTokenAndAnAdmin()
    {
        await using var db = await SeedAsync();
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        var before = await OneAsync(db, """SELECT count(*)::text FROM "Operations" WHERE "OperationTypeId" = 3""");

        var (noToken, _, _) = await PostAsync(app, Path + "/create", admin, false);
        Assert.NotEqual(HttpStatusCode.SeeOther, noToken);
        var (byMember, _, _) = await PostAsync(app, Path + "/create", member, true);
        Assert.NotEqual(HttpStatusCode.SeeOther, byMember);
        Assert.Equal(before, await OneAsync(db, """SELECT count(*)::text FROM "Operations" WHERE "OperationTypeId" = 3"""));

        // the admin is sent back to the page (a machine without the database tools is told so in the hint instead of queueing)
        var (status, _, location) = await PostAsync(app, Path + "/create", admin, true);
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal(Path, location);
        var (get, _) = await DownloadsPageTests.GetAsync(app, Path + "/create", admin);
        Assert.NotEqual(HttpStatusCode.OK, get);
        await app.StopAsync();
    }

    [Fact]
    public async Task DeleteAsksFirstAndOnlyTheConfirmedPostOfAnAdminDeletes()
    {
        await using var db = await SeedAsync();
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        var folder = System.IO.Path.Combine(Folder, OldName);

        // a visit to the question deletes nothing and says it cannot be undone
        var (askStatus, ask) = await DownloadsPageTests.GetAsync(app, Path + "/" + OldName + "/delete", admin);
        Assert.Equal(HttpStatusCode.OK, askStatus);
        Assert.Contains("Diese Sicherung löschen?", ask);
        Assert.Contains("lässt sich nicht rückgängig machen", ask);
        Assert.Contains("confirm-form", ask);
        Assert.True(Directory.Exists(folder));

        var (noToken, _, _) = await PostAsync(app, Path + "/" + OldName + "/delete", admin, false);
        Assert.NotEqual(HttpStatusCode.SeeOther, noToken);
        var (byMember, _, _) = await PostAsync(app, Path + "/" + OldName + "/delete", member, true);
        Assert.NotEqual(HttpStatusCode.SeeOther, byMember);
        Assert.True(Directory.Exists(folder));

        var (status, _, location) = await PostAsync(app, Path + "/" + OldName + "/delete", admin, true);
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal(Path, location);
        Assert.False(Directory.Exists(folder));
        Assert.True(Directory.Exists(Victim));
        await app.StopAsync();
    }

    [Fact]
    public async Task ARestoreQuestionForABackupThatCannotBeRestoredSaysWhyAndAPostChangesNothing()
    {
        await using var db = await SeedAsync();
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        var folder = System.IO.Path.Combine(Folder, OldName);
        var settings = await BackupSettingsAsync(db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, Path + "/" + OldName + "/restore", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("von einer anderen Jularr-Version erstellt", body);
        Assert.DoesNotContain("confirm-form", body);

        var (noToken, _, _) = await PostAsync(app, Path + "/" + OldName + "/restore", admin, false);
        Assert.NotEqual(HttpStatusCode.SeeOther, noToken);
        var (byMember, _, _) = await PostAsync(app, Path + "/" + OldName + "/restore", member, true);
        Assert.NotEqual(HttpStatusCode.SeeOther, byMember);
        // the backend refuses it too (another version, or setup is over): the question's problem, nothing restored, nothing deleted, nothing saved
        var (refused, refusedBody, _) = await PostAsync(app, Path + "/" + OldName + "/restore", admin, true);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused);
        Assert.Contains("wiederhergestellt werden", refusedBody);
        Assert.True(Directory.Exists(folder));
        Assert.Equal(settings, await BackupSettingsAsync(db));
        await app.StopAsync();
    }

    [Fact]
    public async Task ANameWithPathPartsIsRefusedAndNothingOutsideTheFolderIsTouched()
    {
        await using var db = await SeedAsync();
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        string[] names = ["..%2Fvictim", "..%2F..%2Fvictim", "%2E%2E%2Fvictim", "victim", "..", "jularr-20260101-000000%2F..%2F..%2Fvictim", "jularr-20260101-000000x", "jularr-2026-01-01", "jularr-20260101-000000..%5Cvictim"];
        foreach (var name in names)
        {
            foreach (var action in new[] { "delete", "restore" })
            {
                var (get, _) = await DownloadsPageTests.GetAsync(app, Path + "/" + name + "/" + action, admin);
                Assert.NotEqual(HttpStatusCode.OK, get);
                var (post, _, _) = await PostAsync(app, Path + "/" + name + "/" + action, admin, true);
                Assert.NotEqual(HttpStatusCode.SeeOther, post);
            }
        }

        Assert.True(Directory.Exists(Victim));
        Assert.True(File.Exists(System.IO.Path.Combine(Victim, "database.dump")));
        Assert.True(Directory.Exists(System.IO.Path.Combine(Folder, OldName)));
        await app.StopAsync();
    }

    [Fact]
    public async Task SavingTheSettingsKeepsEveryOtherInstanceSettingAndNeedsTheTokenAndAnAdmin()
    {
        await using var db = await SeedAsync();
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        var others = await OthersAsync(db);
        var backup = await BackupSettingsAsync(db);
        Assert.Contains("Made-up home", others);
        var newFolder = System.IO.Path.Combine(_root, "elsewhere");
        Directory.CreateDirectory(newFolder);

        // no token, a member: nothing changes
        var (noToken, _, _) = await PostAsync(app, Path, admin, false, Settings("6", "3", newFolder, await VersionAsync(db)));
        Assert.NotEqual(HttpStatusCode.SeeOther, noToken);
        var (byMember, _, _) = await PostAsync(app, Path, member, true, Settings("6", "3", newFolder, await VersionAsync(db)));
        Assert.NotEqual(HttpStatusCode.SeeOther, byMember);
        Assert.Equal(backup, await BackupSettingsAsync(db));
        Assert.Equal(others, await OthersAsync(db));

        // wrong values show the typed text again and change nothing
        var (invalid, invalidBody, _) = await PostAsync(app, Path, admin, true, Settings("721", "0", "relative/path", await VersionAsync(db)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid);
        Assert.Contains("value=\"721\"", invalidBody);
        Assert.Contains("value=\"relative/path\"", invalidBody);
        Assert.Contains("Außerhalb des erlaubten Bereichs", invalidBody);
        Assert.Contains("vollständigen Pfad", invalidBody);
        var (unusable, unusableBody, _) = await PostAsync(app, Path, admin, true, Settings("6", "3", System.IO.Path.Combine(_root, "does-not-exist"), await VersionAsync(db)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unusable);
        Assert.Contains("nicht beschreibbar", unusableBody);
        Assert.Equal(backup, await BackupSettingsAsync(db));
        Assert.Equal(others, await OthersAsync(db));

        // another admin saved in between: the old version is refused and nothing changes
        var stale = await VersionAsync(db);
        await db.ExecAsync("""UPDATE "InstanceSettings" SET "Version" = "Version" + 1 WHERE "Id" = 1""");
        var (refused, _, _) = await PostAsync(app, Path, admin, true, Settings("6", "3", newFolder, stale));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal(backup, await BackupSettingsAsync(db));

        // one save changes the three backup settings and nothing else
        var (status, _, location) = await PostAsync(app, Path, admin, true, Settings("6", "3", newFolder, await VersionAsync(db)));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal(Path, location);
        Assert.Equal("6|3|" + newFolder, await BackupSettingsAsync(db));
        Assert.Equal(others, await OthersAsync(db));
        Assert.Equal("Made-up home", await OneAsync(db, """SELECT "Name" FROM "InstanceSettings" WHERE "Id" = 1"""));

        // an empty folder goes back to the default
        var (cleared, _, _) = await PostAsync(app, Path, admin, true, Settings("6", "3", "", await VersionAsync(db)));
        Assert.Equal(HttpStatusCode.SeeOther, cleared);
        Assert.Equal("6|3", await BackupSettingsAsync(db));
        Assert.Equal(others, await OthersAsync(db));
        await app.StopAsync();
    }
}
