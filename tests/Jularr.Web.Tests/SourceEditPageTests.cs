using System.Net;
using Microsoft.AspNetCore.Builder;

namespace Jularr.Web.Tests;

public sealed class SourceEditPageTests
{
    // one made-up indexer with a stored (made-up) key, one subtitle provider, one download client that this page does not edit
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Acquisition';
        INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl", "ProtectedApiKey", "Priority") VALUES (10, 'Made-up indexer', 1, 'https://indexer.example.com', '\x6d6164652d75702d6b6579', 25);
        INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl", "ProtectedApiKey", "Priority") VALUES (11, 'Made-up subtitles', 8, 'https://api.example.com', '\x6d6164652d75702d6b6579', 50);
        INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl", "ProtectedApiKey", "Priority") VALUES (12, 'Made-up client', 2, 'https://client.example.com', '\x6d6164652d75702d6b6579', 50);
        """;

    private const string Stored = """SELECT encode("ProtectedApiKey", 'hex') FROM "AcquisitionConnections" WHERE "Id" = 10""";

    private static async Task<string> OneAsync(TestDatabase db, string sql) => (await db.ColumnAsync(sql)).Single();

    private static (string, string)[] Fields(string name, string key, params (string, string)[] more) =>
        [("name", name), ("url", "https://indexer.example.com"), ("key", key), ("priority", "25"), ("enabled", "1"), ("categories", "5030, 5040"), ("auto", "1"), ("interactive", "1"), ("interval", "168"), .. more];

    [Fact]
    public async Task AnotherServerAsksForTheKeyAgainAtItsFieldAndKeepsWhatWasTyped()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var keyHex = await OneAsync(db, Stored);
        (string, string)[] Moved(string key) => [("name", "Moved indexer"), ("url", "https://moved.example.com"), ("key", key), ("priority", "25"), ("enabled", "1"), ("auto", "1"), ("interval", "168")];

        var (status, body, _) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/10", admin, true, Moved(""));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Contains("value=\"Moved indexer\"", body);
        Assert.Contains("value=\"https://moved.example.com\"", body);
        Assert.Matches("name=\"key\"[^>]*aria-invalid", body);
        Assert.Equal("https://indexer.example.com", await OneAsync(db, """SELECT "BaseUrl" FROM "AcquisitionConnections" WHERE "Id" = 10"""));
        Assert.Equal(keyHex, await OneAsync(db, Stored));

        var (saved, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/10", admin, true, Moved("typed-new-key"));
        Assert.Equal(HttpStatusCode.SeeOther, saved);
        Assert.NotEqual(keyHex, await OneAsync(db, Stored));
        await app.StopAsync();
    }

    [Fact]
    public async Task AdminEditsAnIndexerAndAnEmptyKeyKeepsTheStoredOneAndNoKeyIsEverWritten()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        var keyHex = await OneAsync(db, Stored);

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/admin/sources/10", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("value=\"Made-up indexer\"", body);
        Assert.Contains("Ein Schlüssel ist gespeichert", body);
        Assert.DoesNotContain("made-up-key", body);
        Assert.DoesNotContain("6d6164652d75702d6b6579", body);
        Assert.DoesNotContain("<style", body);
        Assert.Contains("href=\"/admin/sources/10/delete\"", body);
        // the test button is in the one form, so it posts the typed fields with it
        Assert.Contains("name=\"do\"", body);

        // the list and the catalogue lead here
        var (_, list) = await DownloadsPageTests.GetAsync(app, "/admin/sources", admin);
        Assert.Contains("href=\"/admin/sources/10\"", list);
        Assert.DoesNotContain("AcquisitionConnectionId=", list);

        // a member gets neither the page nor a save
        var (memberStatus, memberBody) = await DownloadsPageTests.GetAsync(app, "/admin/sources/10", member);
        Assert.NotEqual(HttpStatusCode.OK, memberStatus);
        Assert.DoesNotContain("Made-up indexer", memberBody);
        var (memberPost, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/10", member, true, Fields("Hacked", ""));
        Assert.NotEqual(HttpStatusCode.SeeOther, memberPost);

        // without the token nothing is saved
        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/10", admin, false, Fields("Renamed without token", ""));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("Made-up indexer", await OneAsync(db, """SELECT "Name" FROM "AcquisitionConnections" WHERE "Id" = 10"""));

        // the name changes, the key field is empty: the stored secret stays as it was
        var (saved, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/10", admin, true, Fields("Made-up renamed", ""));
        Assert.Equal(HttpStatusCode.SeeOther, saved);
        Assert.Equal("/admin/sources", location);
        Assert.Equal("Made-up renamed", await OneAsync(db, """SELECT "Name" FROM "AcquisitionConnections" WHERE "Id" = 10"""));
        Assert.Equal("{5030,5040}", await OneAsync(db, """SELECT "Categories"::text FROM "AcquisitionConnections" WHERE "Id" = 10"""));
        Assert.Equal(keyHex, await OneAsync(db, Stored));
        await app.StopAsync();
    }

    [Fact]
    public async Task AFailedSaveShowsTheTypedValuesButNeverTheKeyAndATypedKeyReplacesTheStoredOne()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        var keyHex = await OneAsync(db, Stored);

        var (status, body, _) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/10", admin, true,
            [("name", "Typed indexer name"), ("url", "https://typed.example.com"), ("key", "typed-secret-key-value"), ("priority", "500"), ("categories", "5030"), ("auto", "1"), ("interval", "168")]);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Contains("value=\"Typed indexer name\"", body);
        Assert.Contains("value=\"https://typed.example.com\"", body);
        Assert.Contains("value=\"500\"", body);
        Assert.DoesNotContain("typed-secret-key-value", body);
        Assert.DoesNotContain("made-up-key", body);
        Assert.Equal(keyHex, await OneAsync(db, Stored));
        Assert.Equal("Made-up indexer", await OneAsync(db, """SELECT "Name" FROM "AcquisitionConnections" WHERE "Id" = 10"""));

        var (saved, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/10", admin, true, Fields("Made-up indexer", "typed-secret-key-value"));
        Assert.Equal(HttpStatusCode.SeeOther, saved);
        Assert.NotEqual(keyHex, await OneAsync(db, Stored));
        await app.StopAsync();
    }

    [Fact]
    public async Task ANewSourceIsCreatedFromTheCataloguesAddressAndADownloadClientIsNotEditedHere()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);

        var (formStatus, form) = await DownloadsPageTests.GetAsync(app, "/admin/sources/new?type=Newznab&name=Made-up%20new&url=https%3A%2F%2Fnew.example.com", admin);
        Assert.Equal(HttpStatusCode.OK, formStatus);
        Assert.Contains("value=\"Made-up new\"", form);
        Assert.Contains("value=\"https://new.example.com\"", form);
        Assert.DoesNotContain("name=\"do\"", form);

        var (created, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/new?type=Newznab", admin, true, Fields("Made-up new", "made-up-new-key"));
        Assert.Equal(HttpStatusCode.SeeOther, created);
        Assert.Equal("/admin/sources", location);
        Assert.Equal("1", await OneAsync(db, """SELECT count(*)::text FROM "AcquisitionConnections" WHERE "Name" = 'Made-up new' AND "ProtectedApiKey" IS NOT NULL"""));

        var (clientStatus, _) = await DownloadsPageTests.GetAsync(app, "/admin/sources/12", admin);
        Assert.Equal(HttpStatusCode.NotFound, clientStatus);
        var (kindStatus, _) = await DownloadsPageTests.GetAsync(app, "/admin/sources/new?type=Sabnzbd", admin);
        Assert.Equal(HttpStatusCode.NotFound, kindStatus);
        await app.StopAsync();
    }

    [Fact]
    public async Task DeleteAsksFirstAndDeletesOnlyWithTheTokenAndTheVersion()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        var version = await OneAsync(db, """SELECT "Version"::text FROM "AcquisitionConnections" WHERE "Id" = 10""");

        var (askStatus, ask) = await DownloadsPageTests.GetAsync(app, "/admin/sources/10/delete", admin);
        Assert.Equal(HttpStatusCode.OK, askStatus);
        Assert.Contains("Made-up indexer", ask);
        Assert.Contains("confirm-form", ask);
        Assert.Equal("1", await OneAsync(db, """SELECT count(*)::text FROM "AcquisitionConnections" WHERE "Id" = 10"""));
        var (memberAsk, _) = await DownloadsPageTests.GetAsync(app, "/admin/sources/10/delete", member);
        Assert.NotEqual(HttpStatusCode.OK, memberAsk);

        var (noToken, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/10/delete", admin, false, ("version", version));
        Assert.NotEqual(HttpStatusCode.SeeOther, noToken);
        var (memberPost, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/10/delete", member, true, ("version", version));
        Assert.NotEqual(HttpStatusCode.SeeOther, memberPost);
        var (client, _, _) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/12/delete", admin, true, ("version", "1"));
        Assert.NotEqual(HttpStatusCode.SeeOther, client);
        Assert.Equal("2", await OneAsync(db, """SELECT count(*)::text FROM "AcquisitionConnections" WHERE "Id" IN (10, 12)"""));

        var (status, _, location) = await RequestRulesPageTests.PostAsync(app, "/admin/sources/10/delete", admin, true, ("version", version));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.Equal("/admin/sources", location);
        Assert.Equal("0", await OneAsync(db, """SELECT count(*)::text FROM "AcquisitionConnections" WHERE "Id" = 10"""));
        await app.StopAsync();
    }
}
