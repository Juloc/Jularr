using System.Net;
using Base.Accounts;
using Base.Service;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Tests;

public sealed class TitlePageTests
{
    // a made-up series: season 1 with three episodes (1 finished, 2 in the middle, 3 without a file); a film that is here, and one that is not
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Library';
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear", "RuntimeMinutes") VALUES
            (501, 2, 'A Made-Up Series', 2020, NULL), (502, 1, 'A Made-Up Film', 2021, 101), (503, 1, 'Another Made-Up Film', 2022, 60);
        INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") VALUES (9001, 501, 1, 1);
        INSERT INTO "WorkUnits" ("Id", "WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "Title", "ReleasedOn") VALUES
            (9011, 501, 9001, 2, 1, 'Made-Up Pilot', DATE '2020-01-01'), (9012, 501, 9001, 2, 2, 'Made-Up Middle', DATE '2020-01-08'), (9013, 501, 9001, 2, 3, 'Made-Up Finale', DATE '2020-01-15');
        INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (1, 501), (2, 502);
        INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (1, 501, 1), (2, 502, 2);
        INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES (71, 501, 1, 9011, 1), (72, 501, 1, 9012, 1), (73, 502, 2, NULL, 1);
        INSERT INTO "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") OVERRIDING SYSTEM VALUE VALUES (1, 'media', 3, '/media', FALSE);
        INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES (1, 'Series', 2, 1, 'Series');
        INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "DurationMs") VALUES
            (1, 'one.mkv', 4, now(), 71, now(), 1440000), (1, 'two.mkv', 4, now(), 72, now(), 1440000), (1, 'film.mkv', 4, now(), 73, now(), 6060000);
        """;

    private const string Progress = """
        INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "DurationMs", "IsCompleted", "CompletedAt")
        SELECT profile."ProfileId", entry.* FROM "AccountProfiles" AS profile JOIN "Accounts" AS account ON account."Id" = profile."AccountId" AND account."Username" = 'ulrich'
            CROSS JOIN (VALUES (501::bigint, 9011::bigint, 1::smallint, 1440000::bigint, 1440000::bigint, TRUE, now()), (501, 9012, 1, 540000, 1440000, FALSE, NULL)) AS entry;
        """;

    [Fact]
    public async Task AMemberSeesTheHeadOfATitleWithTheButtonForWhatComesNext()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        await db.ExecAsync(Progress);

        // the series: the episode in the middle of which the person is
        var (status, body) = await DownloadsPageTests.GetAsync(app, "/title/501?from=%2Flibrary", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("A Made-Up Series", body);
        Assert.Contains("href=\"/Player/72\"", body);
        Assert.Contains("Weiterschauen · S1 F2", WebUtility.HtmlDecode(body));
        Assert.Contains("1 von 3 Folgen gesehen", body);
        Assert.Contains("noch 15 Min.", body);
        Assert.Contains("href=\"/library\"", body);
        Assert.Contains("href=\"/Details/501\"", body);
        Assert.DoesNotContain("<style", body);

        // another person has not started it: plain play from the first episode, no progress; an address of another host is not the way back
        var (_, fresh) = await DownloadsPageTests.GetAsync(app, "/title/501?from=https%3A%2F%2Fexample.com", admin);
        Assert.Contains("href=\"/Player/71\"", fresh);
        Assert.DoesNotContain("Weiterschauen", fresh);
        Assert.DoesNotContain("Folgen gesehen", fresh);
        Assert.DoesNotContain("example.com", fresh);

        // a film: its length, no unit
        var (_, film) = await DownloadsPageTests.GetAsync(app, "/title/502", member);
        Assert.Contains("1 Std. 41 Min.", film);
        Assert.Contains("href=\"/Player/73\"", film);
        // one that is not here has nothing to play
        var (missingStatus, missing) = await DownloadsPageTests.GetAsync(app, "/title/503", member);
        Assert.Equal(HttpStatusCode.OK, missingStatus);
        Assert.DoesNotContain("/Player/", missing);
        await app.StopAsync();
    }

    [Fact]
    public async Task ATitleThePersonMayNotSeeIsNotFoundAndNobodyWithoutAnAccountSeesOne()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        // films are blocked for the member
        await db.ExecAsync("""
            INSERT INTO "ProfileMediaRules" ("ProfileId", "MediaTypeId", "IsBlocked")
            SELECT profile."ProfileId", 1, TRUE FROM "AccountProfiles" AS profile JOIN "Accounts" AS account ON account."Id" = profile."AccountId" WHERE account."Username" = 'ulrich'
            """);

        foreach (var path in new[] { "/title/502", "/title/999999", "/title/nonsense", "/title/0" })
        {
            var (status, body) = await DownloadsPageTests.GetAsync(app, path, member);
            Assert.Equal(HttpStatusCode.NotFound, status);
            Assert.DoesNotContain("A Made-Up Film", body);
        }

        var users = app.Services.GetRequiredService<UserStore>();
        var stranger = await users.CreateAsync("stranger", "", "made-up-secret", true, [], ["member"], false, noTotp: true);
        var token = await app.Services.GetRequiredService<SessionStore>().CreateAsync(stranger.Id, "192.0.2.7", "test");
        var (strangerStatus, strangerBody) = await DownloadsPageTests.GetAsync(app, "/title/501", token);
        Assert.NotEqual(HttpStatusCode.OK, strangerStatus);
        Assert.DoesNotContain("A Made-Up Series", strangerBody);
        await app.StopAsync();
    }
}
