using System.Net;
using Microsoft.AspNetCore.Builder;

namespace Jularr.Web.Tests;

/// <summary>The audiobook page: head, chapters with the one in play, editions and details as tabs that are links, the bar of the frame, and nothing for a stranger or a recording that is not there.</summary>
public sealed class AudiobookPageTests
{
    private static async Task<(WebApplication App, string Member)> StartAsync(TestDatabase db)
    {
        await JularrSchema.InstallAsync(db);
        var app = await DownloadsPageTests.StartAsync(db);
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        await db.ExecAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = TRUE WHERE \"Key\" IN ('Library', 'Playback')");
        // one book with two recordings: the first in two parts of 100 s, heard up to 150 s by the member; made-up names
        await db.ExecAsync("""
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (10, 3, 'Das Beispielbuch');
            INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") VALUES ('test', 3, '/tmp/none', FALSE);
            INSERT INTO "LibraryRoots" ("Name", "MediaTypeId", "StorageMountId", "RelativePath") SELECT 'Books', 3, "Id", 'Books' FROM "StorageMounts";
            INSERT INTO "WorkEditions" ("Id", "WorkId", "EditionFormatId", "LanguageCode", "ReleaseYear") VALUES (100, 10, 3, 'de', 2016), (101, 10, 5, 'en', NULL);
            INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (200, 10, 100), (201, 10, 101);
            INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (300, 10, 200, 2), (301, 10, 201, 2);
            INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "DurationMs", "MediaAssetId", "PartNumber", "PartTitle")
                SELECT "Id", file.path, 5, now(), now(), 100000, file.asset, file.number, file.title FROM "LibraryRoots",
                (VALUES ('a1.mp3', 300, 1, 'Ankunft'), ('a2.mp3', 300, 2, 'Abreise'), ('b1.mp3', 301, 1, 'Arrival')) AS file(path, asset, number, title);
            INSERT INTO "People" ("Id", "Name") VALUES (900, 'Alex Autorin'), (901, 'Sam Sprecher');
            INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") VALUES (10, 900, 7, 1);
            INSERT INTO "WorkPeople" ("WorkId", "WorkEditionId", "PersonId", "PersonRoleId", "Position") VALUES (10, 100, 901, 11, 1);
            INSERT INTO "ListeningProgress" ("ProfileId", "WorkId", "WorkEditionId", "PositionMs")
                SELECT link."ProfileId", 10, 100, 150000 FROM "Accounts" account JOIN "AccountProfiles" link ON link."AccountId" = account."Id" WHERE account."Username" = 'ulrich';
            """);
        return (app, member);
    }

    [Fact]
    public async Task ThePageShowsTheHeadTheChaptersAndTheBar()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var _ = app;

        var (status, body) = await DownloadsPageTests.GetAsync(app, "/audiobooks/300", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Das Beispielbuch", body);
        // the reader stands on the second line of a wide screen only; a phone shows the author alone
        Assert.Contains("Alex Autorin<span class=\"cover-head-wide\"> · gelesen von Sam Sprecher</span>", body);
        Assert.Contains("Weiterhören · Kapitel 2", body);
        Assert.Contains("data-listen=\"300\"", body);
        Assert.Contains("Abreise", body);
        Assert.Contains("noch 0:50", body);
        Assert.Contains("data-at=\"100000\"", body);
        // nothing to read, so no key for it; the editions stand beside the chapters, with the other recording linked
        Assert.DoesNotContain("/Read/", body);
        Assert.Contains("href=\"/audiobooks/301\"", body);
        // the player stands in the frame's bar, hidden until its script shows it
        Assert.Contains("data-keep=\"frame\"", body);
        Assert.Contains("data-listen-root", body);
        Assert.DoesNotContain("<style", body);
        Assert.DoesNotContain(" style=\"", body);

        var (_, editions) = await DownloadsPageTests.GetAsync(app, "/audiobooks/300?tab=editions", member);
        Assert.Contains("Sam Sprecher", editions);
        Assert.Contains("Englisch", editions.Replace("English", "Englisch", StringComparison.Ordinal));

        var (_, details) = await DownloadsPageTests.GetAsync(app, "/audiobooks/300?tab=details", member);
        Assert.Contains("Gelesen von", details);
        Assert.Contains("3 Min.", details);

        var (_, other) = await DownloadsPageTests.GetAsync(app, "/audiobooks/301", member);
        Assert.Contains("Hörspiel", other);
        Assert.Contains("Anhören", other);
        await app.StopAsync();
    }

    [Fact]
    public async Task ARecordingThatIsNotThereIsNotFoundAndAModuleThatIsOffSaysSo()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var _ = app;

        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/audiobooks/999", member)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, "/audiobooks/nonsense", member)).Status);

        await db.ExecAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'Playback'");
        var (status, body) = await DownloadsPageTests.GetAsync(app, "/audiobooks/300", member);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Hörbücher sind aus", body);
        Assert.DoesNotContain("Das Beispielbuch", body);
        await app.StopAsync();
    }

    [Fact]
    public void AClockShowsHoursOnlyWhenThereAreSome()
    {
        Assert.Equal("17:22", Pages.AudiobookPage.Clock(1_042_900));
        Assert.Equal("1:02:03", Pages.AudiobookPage.Clock(3_723_000));
        Assert.Equal("0:00", Pages.AudiobookPage.Clock(-5));
    }
}
