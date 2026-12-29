using System.Net;
using Jularr.Web.Pages;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;

namespace Jularr.Web.Tests;

public sealed class ArtistPageTests
{
    private const string Release = "00000000-0000-4000-8000-000000000001";

    // the band (1) has one album here (801, with a guest on its song) and one release it lacks; its discography was read. The newcomer (3) is only a title of the catalog and was never read.
    private const string Seed = """
        UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Library', 'Playback');
        INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear") VALUES (801, 6, 'A Made-Up Harbour', 2020), (803, 6, 'A Made-Up Debut', 2024);
        INSERT INTO "MusicAlbums" ("WorkId", "AlbumKindId") VALUES (801, 1), (803, 1);
        INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number", "Title") VALUES (8011, 801, 5, 1, 'A Made-Up Song');
        INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (81, 801);
        INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (81, 801, 81);
        INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES (81, 801, 81, 8011, 2);
        INSERT INTO "StorageMounts" ("Id", "Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") OVERRIDING SYSTEM VALUE VALUES (1, 'media', 3, '/media', FALSE);
        INSERT INTO "LibraryRoots" ("Id", "Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES (1, 'Music', 6, 1, 'Music');
        INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt") VALUES (1, 'one.flac', 4, now(), 81, now());
        INSERT INTO "People" ("Id", "Name") VALUES (1, 'The Made-Up Band'), (2, 'Made-Up Guest'), (3, 'Made-Up Newcomer');
        INSERT INTO "WorkPeople" ("WorkId", "WorkUnitId", "PersonId", "PersonRoleId", "Position") VALUES (801, NULL, 1, 9, 1), (801, 8011, 1, 9, 1), (801, 8011, 2, 9, 2), (803, NULL, 3, 9, 1);
        INSERT INTO "PersonExternalIdentities" ("PersonId", "Namespace", "Value") VALUES (1, 'musicbrainz', '00000000-0000-4000-9000-000000000001'), (3, 'musicbrainz', '00000000-0000-4000-9000-000000000003');
        INSERT INTO "MusicArtists" ("PersonId", "ArtistKindId") VALUES (1, 2);
        INSERT INTO "MusicArtistReleases" ("PersonId", "ReleaseGroupId", "Title", "AlbumKindId", "FirstReleaseDate") VALUES (1, '00000000-0000-4000-8000-000000000001', 'A Made-Up Storm', 1, '2022-03-01');
        """;

    // MusicBrainz does not answer, and only once the test lets it
    private sealed class Away(Task open) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await open.WaitAsync(cancellationToken);
            throw new HttpRequestException("made-up outage");
        }
    }

    // MusicBrainz's three answers about one made-up record
    private sealed class Songs : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = path.Contains("/release-group/", StringComparison.Ordinal) ? "{\"id\":\"" + Release + "\",\"title\":\"A Made-Up Storm\",\"primary-type\":\"Album\"}"
                : path.EndsWith("/release", StringComparison.Ordinal) ? """{"releases":[{"id":"00000000-0000-4000-8000-0000000000aa","date":"2022-03-01"}]}"""
                : """{"media":[{"position":1,"tracks":[{"title":"A Made-Up Gust","length":151000},{"title":"A Made-Up Calm","length":62000}]}]}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
        }
    }

    // after every client's own registration, so no request leaves this machine
    private sealed class NoCatalog(Task open, HttpMessageHandler? answers) : IHttpMessageHandlerBuilderFilter
    {
        public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => builder =>
        {
            next(builder);
            builder.PrimaryHandler = answers ?? new Away(open);
        };
    }

    private static async Task<(WebApplication App, string Member)> StartAsync(TestDatabase db, Task? catalog = null, HttpMessageHandler? answers = null)
    {
        await JularrSchema.InstallAsync(db);
        await db.ExecAsync(Seed);
        var app = await DownloadsPageTests.StartAsync(db, b => b.Services.AddSingleton<IHttpMessageHandlerBuilderFilter>(new NoCatalog(catalog ?? Task.CompletedTask, answers)));
        var (_, member) = await DownloadsPageTests.PeopleAsync(app, db);
        await JularrSchema.ProfilesAsync(db);
        return (app, member);
    }

    private static async Task<string> PageAsync(WebApplication app, string path, string token)
    {
        var (status, body) = await DownloadsPageTests.GetAsync(app, path, token);
        Assert.Equal(HttpStatusCode.OK, status);
        return WebUtility.HtmlDecode(body);
    }

    [Fact]
    public async Task AnArtistHasOnePageWhereAMissingAlbumIsSaidToBeMissingAndASectionWithoutContentIsNotThere()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var _ = app;

        var page = await PageAsync(app, "/person/1", member);
        Assert.Contains("A Made-Up Harbour", page);
        Assert.Contains("A Made-Up Storm", page);
        // what is not here is paler and leads, by its name and its picture, to a page of its own; no word says it
        Assert.DoesNotContain("fehlt", page);
        Assert.Contains("class=\"media-link\" href=\"/person/1/release/" + Release, page);
        Assert.Contains("class=\"media-cover\" href=\"/person/1/release/" + Release, page);
        Assert.Contains("show=albums", page);
        Assert.Contains("action=\"" + PersonWishPage.Door(1) + "\"", page);
        Assert.Contains("1 von 2 Alben", page);
        Assert.Contains("action=\"" + PersonPlayPage.Door(1) + "\"", page);
        foreach (var absent in new[] { "Meistgehört", "Singles und EPs", "Sammlungen", "Außerdem dabei", "Diskografie wird" }) Assert.DoesNotContain(absent, page);

        // the songs played make the first section, with the guest as a way of its own
        await db.ExecAsync("""INSERT INTO "MusicPlays" ("ProfileId", "WorkId", "WorkUnitId", "SourceId") SELECT "ProfileId", 801, 8011, 1 FROM "AccountProfiles" """);
        page = await PageAsync(app, "/person/1", member);
        Assert.Contains("Meistgehört", page);
        Assert.Contains("A Made-Up Song", page);
        Assert.Contains("href=\"/person/2?from=", page);
        Assert.Contains("Zu Made-Up Guest", page);

        // the album: every artist is a link, a track's own too, and there is no tab "More by"
        var album = await PageAsync(app, "/title/801", member);
        Assert.Contains("href=\"/person/1?from=%2Ftitle%2F801", album);
        Assert.Contains("href=\"/person/2?from=%2Ftitle%2F801", album);
        Assert.DoesNotContain("tab=more", album);

        // a profile that may not see music gets no artist page
        await db.ExecAsync("""INSERT INTO "ProfileMediaRules" ("ProfileId", "MediaTypeId", "IsBlocked") SELECT "ProfileId", 6, TRUE FROM "AccountProfiles" """);
        var blocked = await PageAsync(app, "/person/1", member);
        Assert.DoesNotContain("A Made-Up Harbour", blocked);
        Assert.DoesNotContain("A Made-Up Storm", blocked);
        await app.StopAsync();
    }

    [Fact]
    public async Task ARecordThatIsNotHereHasAPageThatWritesNothingAndRequestAsksForIt()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var _ = app;
        const string Titles = "SELECT count(*)::text FROM \"Works\"";
        var before = (await db.ColumnAsync(Titles)).Single();

        var page = await PageAsync(app, "/person/1/release/" + Release, member);
        Assert.Contains("A Made-Up Storm", page);
        Assert.Contains("The Made-Up Band", page);
        Assert.Contains("Anfragen", page);
        Assert.Equal(before, (await db.ColumnAsync(Titles)).Single());
        foreach (var unknown in new[] { "/person/1/release/00000000-0000-4000-8000-000000000009", "/person/1/release/nothing", "/person/2/release/" + Release })
            Assert.Equal(HttpStatusCode.NotFound, (await DownloadsPageTests.GetAsync(app, unknown, member)).Status);

        var all = await PageAsync(app, "/person/1?show=albums", member);
        Assert.Contains("media-wrap", all);
        Assert.Contains("A Made-Up Storm", all);

        var (status, _, title) = await DownloadsPageTests.PostAsync(app, PersonWishPage.Door(1), member, ("release", Release), ("back", "/person/1"), (PersonWishPage.Ask, "1"));
        Assert.Equal(HttpStatusCode.SeeOther, status);
        Assert.StartsWith("/title/", title);
        Assert.Equal("1", (await db.ColumnAsync("SELECT count(*)::text FROM \"AcquisitionRequests\"")).Single());
        // it has a title now: the record's page leads there
        var (again, _) = await DownloadsPageTests.GetAsync(app, "/person/1/release/" + Release, member);
        Assert.Equal(HttpStatusCode.SeeOther, again);
        await app.StopAsync();
    }

    [Fact]
    public async Task TheSongsOfARecordThatIsNotHereAreReadBesideItsPage()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db, answers: new Songs());
        await using var _ = app;

        var page = await PageAsync(app, "/person/1/release/" + Release, member);
        for (var i = 0; i < 100 && !page.Contains("A Made-Up Gust", StringComparison.Ordinal); i++)
        {
            await Task.Delay(100);
            page = await PageAsync(app, "/person/1/release/" + Release, member);
        }

        Assert.Contains("A Made-Up Calm", page);
        Assert.Contains("2:31", page);
        await app.StopAsync();
    }

    [Fact]
    public async Task FollowTheSwitchAndUnfollowAreKeptAndNeedTheToken()
    {
        await using var db = await TestDatabase.CreateAsync();
        var (app, member) = await StartAsync(db);
        await using var _ = app;
        var door = PersonFollowPage.Door(1);
        const string State = """SELECT coalesce((SELECT concat_ws('|', ("LoadsAtOnceSince" IS NOT NULL)::text, "IsAlbumIncluded"::text) FROM "PersonFollows" WHERE "PersonId" = 1 AND "PersonRoleId" = 9), 'none')""";
        async Task<string> Stored() => (await db.ColumnAsync(State)).Single();

        var (refused, _, _) = await RequestRulesPageTests.PostAsync(app, door, member, false, ("do", "follow"));
        Assert.NotEqual(HttpStatusCode.SeeOther, refused);
        Assert.Equal("none", await Stored());

        var (followed, _, location) = await DownloadsPageTests.PostAsync(app, door, member, ("do", "follow"), ("back", "/person/1"));
        Assert.Equal(HttpStatusCode.SeeOther, followed);
        Assert.StartsWith("/person/1", location);
        Assert.Equal("false|true", await Stored());
        Assert.Contains("Folge ich", await PageAsync(app, "/person/1", member));

        await DownloadsPageTests.PostAsync(app, door, member, ("do", "load"));
        Assert.Equal("true|true", await Stored());
        await DownloadsPageTests.PostAsync(app, door, member, ("do", "propose"));
        Assert.Equal("false|true", await Stored());
        await DownloadsPageTests.PostAsync(app, door, member, ("do", "unfollow"));
        Assert.Equal("none", await Stored());

        // asking for the missing album makes it a title once and opens it
        var (first, _, title) = await DownloadsPageTests.PostAsync(app, PersonWishPage.Door(1), member, ("release", Release), ("back", "/person/1"));
        Assert.Equal(HttpStatusCode.SeeOther, first);
        Assert.StartsWith("/title/", title);
        await DownloadsPageTests.PostAsync(app, PersonWishPage.Door(1), member, ("release", Release));
        Assert.Equal("1", (await db.ColumnAsync($"""SELECT count(*)::text FROM "WorkExternalIdentities" WHERE "Value" = '{Release}'""")).Single());
        await app.StopAsync();
    }

    [Fact]
    public async Task AnArtistOfWhomNothingIsHereHasThePageAtOnceAndACatalogThatDoesNotAnswerIsSaidWithAWayToAskAgain()
    {
        await using var db = await TestDatabase.CreateAsync();
        var open = new TaskCompletionSource();
        var (app, member) = await StartAsync(db, open.Task);
        await using var _ = app;

        // the catalog has not answered anything yet: the page is there with what is known
        var page = await PageAsync(app, "/person/3", member);
        Assert.Contains("A Made-Up Debut", page);
        Assert.Contains("Diskografie wird von MusicBrainz geladen", page);
        Assert.Contains("data-region=\"artist\"", page);
        Assert.DoesNotContain("action=\"" + PersonPlayPage.Door(3) + "\"", page);

        open.SetResult();
        var part = "";
        for (var i = 0; i < 100 && !part.Contains("MusicBrainz antwortet nicht", StringComparison.Ordinal); i++)
        {
            await Task.Delay(100);
            part = await PageAsync(app, "/person-part/3", member);
        }

        Assert.Contains("MusicBrainz antwortet nicht", part);
        Assert.Contains("retry=1", part);
        Assert.Contains("A Made-Up Debut", part);
        Assert.Contains("Folgen", part);
        await app.StopAsync();
    }
}
