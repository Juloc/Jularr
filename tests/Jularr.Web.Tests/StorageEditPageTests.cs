using System.Net;

namespace Jularr.Web.Tests;

public sealed class StorageEditPageTests
{
    // one made-up SMB connection with a stored (made-up) password, as bytes (it cannot be decrypted, so nothing may check it), and one without a password (the test may check it)
    private const string Seed = """
        INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "Host", "SharePath", "ProtocolVersion", "Username", "ProtectedPassword", "IsReadOnly") VALUES ('Made-up Open NAS', 1, 'open.example.com', '/open', '3.1.1', 'made-up-user', NULL, TRUE), ('Made-up NAS', 1, 'nas.example.com', '/media', '3.1.1', 'made-up-user', '\x6d6164652d75702d736563726574', TRUE);
        """;

    private const string Stored = """SELECT encode("ProtectedPassword", 'hex') FROM "StorageMounts" WHERE "Name" LIKE 'Made-up NAS%'""";

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    // the fields of the form; a later pair of the same name replaces the earlier one
    private static (string, string)[] Fields(string name, string password, params (string, string)[] more)
    {
        var all = new Dictionary<string, string> { ["name"] = name, ["host"] = "nas.example.com", ["share_path"] = "/media", ["version"] = "3.1.1", ["username"] = "made-up-user", ["domain"] = "", ["password"] = password, ["reach"] = "0", ["access"] = "1", ["wake_mac"] = "", ["wake_broadcast"] = "", ["wake_policy"] = "0" };
        foreach (var (key, value) in more) all[key] = value;
        return [.. all.Select(x => (x.Key, x.Value))];
    }

    [Fact]
    public async Task AnotherHostAsksForThePasswordAgainAtItsFieldAndKeepsWhatWasTyped()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var id = await OneAsync(db, """SELECT "Id"::text FROM "StorageMounts" WHERE "Name" = 'Made-up NAS'""");
        var secretHex = await OneAsync(db, Stored);

        var (status, body, _) = await RequestRulesPageTests.PostAsync(app, "/admin/storage/" + id, admin, true, Fields("Moved NAS", "", ("host", "moved.example.com")));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Contains("value=\"Moved NAS\"", body);
        Assert.Contains("value=\"moved.example.com\"", body);
        Assert.Matches("name=\"password\"[^>]*aria-invalid", body);
        Assert.Equal("nas.example.com", await OneAsync(db, """SELECT "Host" FROM "StorageMounts" WHERE "Name" = 'Made-up NAS'"""));
        Assert.Equal(secretHex, await OneAsync(db, Stored));
        await app.StopAsync();
    }

    [Fact]
    public async Task AdminEditsAConnectionAndAnEmptyPasswordKeepsTheStoredOneAndNoPasswordIsEverWritten()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        var id = await OneAsync(db, """SELECT "Id"::text FROM "StorageMounts" WHERE "Name" = 'Made-up NAS'""");
        var secretHex = await OneAsync(db, Stored);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/storage/" + id, admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("value=\"Made-up NAS\"", body);
        Assert.Contains("value=\"nas.example.com\"", body);
        Assert.Contains("Ein Passwort ist gespeichert", body);
        Assert.DoesNotContain("made-up-secret", body);
        Assert.DoesNotContain("6d6164652d75702d736563726574", body);
        Assert.DoesNotContain("<style", body);
        Assert.Contains("href=\"/admin/storage/" + id + "/delete\"", body);
        // the test button is in the one form, so it posts the typed fields with it
        Assert.Contains("name=\"do\"", body);

        // the list leads here
        var (_, list) = await DownloadsPageTests.GetAsync(app, "/admin/storage", admin);
        Assert.Contains("href=\"/admin/storage/" + id + "\"", list);
        Assert.Contains("href=\"/admin/storage/new?protocol=smb\"", list);

        // a member gets neither the page nor a save
        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/storage/" + id, member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Made-up NAS", memberBody);
        var (memberPost, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/storage/" + id, member, true, Fields("Hacked", ""));
        Assert.NotEqual(HttpStatusCode.SeeOther, memberPost);

        // without the token nothing is saved
        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/storage/" + id, admin, false, Fields("Renamed without token", ""));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("Made-up NAS", await OneAsync(db, """SELECT "Name" FROM "StorageMounts" WHERE "Name" LIKE 'Made-up NAS%'"""));

        // a save with an empty password changes the name and keeps the stored password
        var (saved, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/storage/" + id, admin, true, Fields("Made-up NAS renamed", ""));
        Assert.Equal(HttpStatusCode.SeeOther, saved);
        Assert.StartsWith("/admin/storage", location);
        Assert.Equal("Made-up NAS renamed", await OneAsync(db, """SELECT "Name" FROM "StorageMounts" WHERE "Name" LIKE 'Made-up NAS%'"""));
        Assert.Equal(secretHex, await OneAsync(db, Stored));

        // a failed save shows what was typed (not the password) and saves nothing
        var (failed, failedBody, _) = await RequestRulesPageTests.PostAsync(app, "/admin/storage/" + id, admin, true, Fields("", "typed-new-secret", ("host", "typed-host.example.com")));
        Assert.NotEqual(HttpStatusCode.SeeOther, failed);
        Assert.Contains("typed-host.example.com", failedBody);
        Assert.DoesNotContain("typed-new-secret", failedBody);
        Assert.Equal("Made-up NAS renamed", await OneAsync(db, """SELECT "Name" FROM "StorageMounts" WHERE "Name" LIKE 'Made-up NAS%'"""));
        Assert.Equal(secretHex, await OneAsync(db, Stored));

        // a typed password replaces the stored one
        var (replaced, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/storage/" + id, admin, true, Fields("Made-up NAS renamed", "typed-new-secret"));
        Assert.Equal(HttpStatusCode.SeeOther, replaced);
        Assert.NotEqual(secretHex, await OneAsync(db, Stored));
        await app.StopAsync();
    }

    [Fact]
    public async Task TheTestChecksTheSavedConnectionKeepsTheTypedFieldsAndSavesNothing()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var id = await OneAsync(db, """SELECT "Id"::text FROM "StorageMounts" WHERE "Name" = 'Made-up Open NAS'""");

        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/storage/" + id, admin, false, Fields("Typed only", "", ("do", "test"), ("host", "open.example.com"), ("share_path", "/open")));
        Assert.NotEqual(HttpStatusCode.OK, refused);
        var (_, body, _) = await RequestRulesPageTests.PostAsync(app, "/admin/storage/" + id, admin, true, Fields("Typed only", "typed-secret-value", ("do", "test"), ("host", "open.example.com"), ("share_path", "/open")));
        Assert.Contains("gespeicherte Verbindung", body);
        Assert.Contains("value=\"Typed only\"", body);
        Assert.DoesNotContain("typed-secret-value", body);
        Assert.Equal("0", await OneAsync(db, """SELECT count(*)::text FROM "StorageMounts" WHERE "Name" = 'Typed only'"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task AdminAddsAConnectionAndTheNewPageNeedsTheTokenAndAnAdmin()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/storage/new?protocol=smb", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("name=\"password\"", body);
        Assert.DoesNotContain("<style", body);
        var (nfsStatus, nfs) = await DownloadsPageTests.GetAsync(app, "/admin/storage/new?protocol=nfs", admin);
        Assert.Equal(HttpStatusCode.OK, nfsStatus);
        Assert.DoesNotContain("name=\"password\"", nfs);
        var (unknown, _) = await DownloadsPageTests.GetAsync(app, "/admin/storage/new?protocol=floppy", admin);
        Assert.NotEqual(HttpStatusCode.OK, unknown);
        var (memberStatus, _) = await DownloadsPageTests.GetAsync(app, "/admin/storage/new?protocol=smb", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);

        var (memberPost, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/storage/new?protocol=smb", member, true, Fields("Made-up new", "x"));
        Assert.NotEqual(HttpStatusCode.SeeOther, memberPost);
        var (noToken, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/storage/new?protocol=smb", admin, false, Fields("Made-up new", "x"));
        Assert.NotEqual(HttpStatusCode.SeeOther, noToken);
        Assert.Equal("0", await OneAsync(db, """SELECT count(*)::text FROM "StorageMounts" """));

        var (created, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/storage/new?protocol=smb", admin, true, Fields("Made-up new", "made-up-password"));
        Assert.Equal(HttpStatusCode.SeeOther, created);
        Assert.StartsWith("/admin/storage", location);
        Assert.Equal("1", await OneAsync(db, """SELECT count(*)::text FROM "StorageMounts" WHERE "Name" = 'Made-up new' AND "ProtectedPassword" IS NOT NULL"""));
        await app.StopAsync();
    }

    [Fact]
    public async Task ASaveWithoutTheFieldsThatWereNotShownKeepsWhatIsStored()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await db.ExecAsync("""UPDATE "StorageMounts" SET "IsVolume" = TRUE, "IsReadOnly" = FALSE, "WakeOnDemand" = TRUE, "WakeMacAddress" = 'AA:BB:CC:DD:EE:FF' WHERE "Name" = 'Made-up Open NAS'""");
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var id = await OneAsync(db, """SELECT "Id"::text FROM "StorageMounts" WHERE "Name" = 'Made-up Open NAS'""");

        // the version, the reach, the access and the wake policy were not on the form: they are not posted
        var (saved, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/storage/" + id, admin, true, ("name", "Made-up Open NAS"), ("host", "open.example.com"), ("share_path", "/open"), ("username", "made-up-user"), ("domain", ""),
            ("password", ""), ("wake_mac", "AA:BB:CC:DD:EE:FF"), ("wake_broadcast", ""));
        Assert.Equal(HttpStatusCode.SeeOther, saved);
        Assert.Equal("3.1.1|true|false|true", await OneAsync(db, """SELECT "ProtocolVersion" || '|' || "IsVolume"::text || '|' || "IsReadOnly"::text || '|' || "WakeOnDemand"::text FROM "StorageMounts" WHERE "Name" = 'Made-up Open NAS'"""));
        await app.StopAsync();
    }
}
