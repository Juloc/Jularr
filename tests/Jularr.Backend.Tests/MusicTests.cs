using System.Net;
using System.Net.Http.Json;
using System.Text;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Admin.Wanted.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Integrations.Logic.Common;
using Jularr.Backend.Data.System.Acquisition.V1;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Service.System.Acquisition.V1;
using Jularr.Integrations.Data.Media;
using Jularr.Integrations.Logic.Media;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Integrations.Logic.MusicBrainz;
using Jularr.Integrations.Logic.Newznab;
using Jularr.Integrations.Logic.Sabnzbd;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class MusicTests
    {
        private const string Connections = "/api/v1/admin/acquisition/connections";
        internal const string Album = "0f1e2d3c-4b5a-6978-8a9b-0c1d2e3f4a5b";

        [TestMethod]
        public async Task Music_DiscoverFilter_AsksMusicBrainzForAlbumsWithTheTagsAndYears()
        {
            var musicBrainz = new FakeMusicBrainzSearch();
            await using var host = await Host.CreateAsync(razor: true, library: true, services: services => services.AddHttpClient<MusicBrainzClient>().ConfigurePrimaryHttpMessageHandler(() => musicBrainz));
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));

            // Music offers its genres and years; a rock album of the nineties is every tag and the year range, as albums.
            using var options = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/filter-options", new ReadDiscoverFilterOptionsDataV1("music", false));
            var offered = (await options.Content.ReadFromJsonAsync<DiscoverFilterOptionsV1>())!;
            CollectionAssert.AreEquivalent(new[] { DiscoverFilter.Genre, DiscoverFilter.Year }, offered.Filters);
            using var found = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/filtered", new ReadDiscoverFilteredDataV1("music", 3, genreIds: [Genre.Rock, Genre.HipHop], yearFrom: 1990, yearTo: 1999));
            Assert.AreEqual(HttpStatusCode.OK, found.StatusCode, await found.Content.ReadAsStringAsync());
            Assert.AreEqual("Example Album", (await found.Content.ReadFromJsonAsync<DiscoverFilteredV1>())!.CatalogItems.Single().Title);
            var query = Uri.UnescapeDataString(musicBrainz.Queries.Single());
            StringAssert.Contains(query, "offset=40");
            StringAssert.Contains(query, "query=primarytype:album AND tag:\"rock\" AND tag:\"hip hop\" AND firstreleasedate:[1990 TO 1999-12-31]");

            // Music's own lists: new albums of the last weeks from MusicBrainz, the month's most played from ListenBrainz.
            using var fresh = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Music, DiscoverFeedType.New));
            Assert.AreEqual(HttpStatusCode.OK, fresh.StatusCode, await fresh.Content.ReadAsStringAsync());
            StringAssert.Contains(Uri.UnescapeDataString(musicBrainz.Queries.Last()), "primarytype:album AND status:official AND firstreleasedate:[");
            using var popular = await host.SendAsync(HttpMethod.Post, "/api/v1/discover/catalog/feed", new ReadDiscoverCatalogFeedDataV1(MediaType.Music, DiscoverFeedType.Popular));
            Assert.AreEqual(HttpStatusCode.OK, popular.StatusCode, await popular.Content.ReadAsStringAsync());
            var played = (await popular.Content.ReadFromJsonAsync<BaseDataList<DiscoverCatalogItemV1>>())!.Single();
            Assert.AreEqual("Most Played", played.Title);
            StringAssert.StartsWith(musicBrainz.Queries.Last(), "/1/stats/sitewide/release-groups?range=month&count=20&offset=0");
        }

        private sealed class FakeMusicBrainzSearch : HttpMessageHandler
        {
            public List<string> Queries { get; } = [];

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Queries.Add(request.RequestUri!.PathAndQuery);
                if (request.RequestUri.Host == "api.listenbrainz.org")
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"payload":{"release_groups":[{"release_group_mbid":"22222222-2222-3333-4444-555555555555","release_group_name":"Most Played","artist_name":"Loud Band","listen_count":900}]}}""",
                            Encoding.UTF8, "application/json")
                    });
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"release-groups":[{"id":"11111111-2222-3333-4444-555555555555","title":"Example Album","primary-type":"Album","first-release-date":"1994-05-01","artist-credit":[{"name":"Example Band","artist":{"id":"aaaaaaaa-2222-3333-4444-555555555555","name":"Example Band"}}]}]}""",
                        Encoding.UTF8, "application/json")
                });
            }
        }

        [TestMethod]
        public async Task Album_PlaysItsPresentTracksInOrderAndLeadsToTheArtist()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (10, 6, 'Album'), (20, 6, 'Other Album'), (30, 3, 'Shared Book');
                INSERT INTO "People" ("Id", "Name") VALUES (1, 'Earth, Wind & Fire'), (2, 'Ann Lee'), (3, 'Bo Ray');
                INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") VALUES (10, 1, 9, 1), (20, 1, 9, 1), (30, 2, 7, 1), (30, 3, 7, 2);
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number", "Title") VALUES (101, 10, 5, 1, 'One'), (102, 10, 5, 2, 'Two'), (103, 10, 5, 3, 'Three');
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (1, 10);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (1, 10, 1);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES (1, 10, 1, 101, 2), (2, 10, 1, 102, 2), (3, 10, 1, 103, 2);
                """);
            var mountId = await LibraryTests.CreateMountAsync(host);
            var rootId = await LibraryTests.CreateRootAsync(host, mountId, "Music", MediaType.Music);
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId", "MissingSince")
                VALUES ({rootId}, 'Album/01.flac', 1, now(), now(), 1, NULL), ({rootId}, 'Album/02.srt', 1, now(), now(), 2, NULL), ({rootId}, 'Album/03.flac', 1, now(), now(), 3, NULL);
                """);

            // A track with only a subtitle file is skipped; the first and last have one neighbour.
            using var first = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/assets/1");
            var opening = (await first.Content.ReadFromJsonAsync<Jularr.Backend.Data.User.Playback.V1.PlaybackItemV1>())!;
            Assert.AreEqual("One", opening.UnitTitle);
            Assert.IsNull(opening.PreviousMediaAssetId);
            Assert.AreEqual(3L, opening.NextMediaAssetId);
            using var last = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/assets/3");
            var closing = (await last.Content.ReadFromJsonAsync<Jularr.Backend.Data.User.Playback.V1.PlaybackItemV1>())!;
            Assert.AreEqual(1L, closing.PreviousMediaAssetId);
            Assert.IsNull(closing.NextMediaAssetId);
            using var player = await host.SendAsync(HttpMethod.Get, "/Player/1");
            var html = await player.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, player.StatusCode, html);
            StringAssert.Contains(html, "data-href=\"/Player/3\"");
            // A song shows its own title, with the artist and the album beneath.
            StringAssert.Contains(html, "player__title\">One<");

            // Each artist or author is one person, whatever their name contains, and leads to everything credited to them.
            using var details = await host.SendAsync(HttpMethod.Get, "/Details/10");
            StringAssert.Contains(await details.Content.ReadAsStringAsync(), "href=\"/People/1\">Earth, Wind &amp; Fire<");
            using var book = await host.SendAsync(HttpMethod.Get, "/Details/30");
            StringAssert.Contains(await book.Content.ReadAsStringAsync(), "href=\"/People/3\">Bo Ray<");
            using var credited = await host.SendAsync(HttpMethod.Get, "/api/v1/people/1/works");
            Assert.AreEqual(HttpStatusCode.OK, credited.StatusCode, await credited.Content.ReadAsStringAsync());
            CollectionAssert.AreEquivalent(new[] { 10L, 20L }, (await credited.Content.ReadFromJsonAsync<PageResult<Jularr.Backend.Data.User.Library.V1.LibraryItemV1>>())!.Items.Select(item => item.Id).ToArray());
            using var personPage = await host.SendAsync(HttpMethod.Get, "/People/1");
            var personHtml = await personPage.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, personPage.StatusCode, personHtml);
            StringAssert.Contains(personHtml, "Other Album");
            using var nobody = await host.SendAsync(HttpMethod.Get, "/api/v1/people/99");
            Assert.AreEqual(HttpStatusCode.NotFound, nobody.StatusCode);
        }

        [TestMethod]
        public async Task Album_ListsEveryTrackOfItsMetadata_AndTheOnesWithoutAFileAreMissing()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (10, 6, 'Album');
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number", "Title", "DiscNumber") VALUES (101, 10, 5, 1, 'Opening Song', 1), (104, 10, 5, 1001, 'Kept Song', 2), (102, 10, 5, 2, 'Lost Song', 1), (103, 10, 5, 3, 'Far Song', 2);
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (1, 10);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (1, 10, 1);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES (1, 10, 1, 101, 2);
                """);
            var mountId = await LibraryTests.CreateMountAsync(host);
            var rootId = await LibraryTests.CreateRootAsync(host, mountId, "Music", MediaType.Music);
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId", "MissingSince") VALUES ({rootId}, 'Album/01.flac', 1, now(), now(), 1, NULL);
                """);

            // The tracks the metadata names and no file is here for, in their order on the discs; a song kept behind the edition is not missing.
            using var read = await host.SendAsync(HttpMethod.Get, "/api/v1/works/10/missing-tracks");
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            var missing = (await read.Content.ReadFromJsonAsync<BaseDataList<Jularr.Backend.Data.User.Media.V1.WorkMissingTrackV1>>())!;
            CollectionAssert.AreEqual(new[] { "Lost Song", "Far Song" }, missing.Select(track => track.Title).ToArray());

            // The album page lists all three: the one with a file plays, the others are muted, marked missing and cannot be played.
            using var page = await host.SendAsync(HttpMethod.Get, "/Details/10?tab=tracks");
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            StringAssert.Contains(html, "Opening Song");
            StringAssert.Contains(html, "details-track--missing\"><span class=\"truncated\"");
            Assert.AreEqual(2, System.Text.RegularExpressions.Regex.Matches(html, "details-track--missing\"><span class=\"truncated\"").Count);
            StringAssert.Contains(html, "Far Song");
            Assert.AreEqual(2, System.Text.RegularExpressions.Regex.Matches(html, ">Missing<").Count);
            Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(html, "href=\"/Player/(?!1\")"), "only the track with a file can be played");
        }

        [TestMethod]
        public async Task Music_MusicBrainzAlbumSearchAndImport_PlacesTracksOnTheirUnits()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var sources = new FakeMusicSources();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, sources);

            // MusicBrainz names the album, its artist and the tracks of its first edition.
            using var found = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/metadata/search", new SearchMetadataDataV1(MediaType.Music, "Example Album"));
            Assert.AreEqual(HttpStatusCode.OK, found.StatusCode, await found.Content.ReadAsStringAsync());
            var result = (await found.Content.ReadFromJsonAsync<BaseDataList<MetadataSearchResultV1>>())!.Single();
            Assert.AreEqual("Example Artist", result.Author);
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new ImportMetadataWorkDataV1(MediaType.Music, result.ExternalId));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            var work = (await imported.Content.ReadFromJsonAsync<WorkDetailsV1>())!;
            Assert.AreEqual(3L, await host.ScalarAsync("SELECT count(*) FROM \"WorkUnits\" WHERE \"WorkUnitTypeId\" = 5"));
            CollectionAssert.AreEqual(new short[] { 1, 1, 2 }, (short[])(await host.ScalarAsync("SELECT array_agg(\"DiscNumber\" ORDER BY \"Number\") FROM \"WorkUnits\" WHERE \"WorkUnitTypeId\" = 5"))!);
            Assert.AreEqual("Example Artist", await host.ScalarAsync("SELECT person.\"Name\" FROM \"WorkPeople\" AS credit JOIN \"People\" AS person ON person.\"Id\" = credit.\"PersonId\" WHERE credit.\"PersonRoleId\" = 9"));
            // The album is wished for like any title.
            var locale = (long)(await host.ScalarAsync("SELECT min(\"Id\")::bigint FROM \"UiLocales\""))!;
            using var requested = await host.SendAsync(HttpMethod.Post, $"/api/v1/works/{work.Id}/requests", new CreateRequestDataV1(locale));
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            var wantedId = (long)(await host.ScalarAsync("SELECT \"Id\"::bigint FROM \"WantedItems\""))!;

            // Artist and album decide; another edition waits for a person, the best format wins.
            using var searched = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/wanted/{wantedId}/search", new SearchWantedDataV1());
            Assert.AreEqual(HttpStatusCode.OK, searched.StatusCode, await searched.Content.ReadAsStringAsync());
            var candidates = (await searched.Content.ReadFromJsonAsync<BaseDataList<WantedReleaseCandidateV1>>())!.ToArray();
            Assert.IsTrue(sources.Searches.Count > 0 && sources.Searches.All(query => query.Contains("cat=30", StringComparison.Ordinal) && !query.Contains("3030", StringComparison.Ordinal)), string.Join(" ", sources.Searches));
            Assert.AreEqual("FLAC", candidates.Single(candidate => candidate.Title == "Example Artist - Example Album (2019) [FLAC]").QualityKey);
            Assert.AreEqual("OtherEdition", candidates.Single(candidate => candidate.Title.Contains("Live", StringComparison.Ordinal)).ReasonCode);
            Assert.AreEqual(ReleaseDecisionType.Rejected, candidates.Single(candidate => candidate.Title.StartsWith("Other Artist", StringComparison.Ordinal)).ReleaseDecisionTypeId);
            Assert.AreEqual("AudiobookNotWanted", candidates.Single(candidate => candidate.Title.EndsWith("SPOKEN", StringComparison.Ordinal)).ReasonCode);
            await RunAsync<SearchDueWantedV1>(host);
            CollectionAssert.AreEqual(new[] { "https://indexer.example.test/getnzb/flac" }, sources.Grabbed);

            // Tracks keep the release's order and land on their units.
            var job = Directory.CreateDirectory(Path.Combine(downloads.Path, "Example Artist - Example Album")).FullName;
            foreach (var (name, size) in new[] { ("01 - Opening.flac", 3000), ("02. Middle Song.flac", 3100), ("03_Closing.flac", 3200), ("cover.jpg", 100) })
            {
                File.WriteAllBytes(Path.Combine(job, name), new byte[size]);
            }

            sources.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Album","status":"Completed","storage":"/downloads/Example Artist - Example Album"}]}}""";
            await RunAsync<MonitorDownloadsV1>(host);
            var folder = Path.Combine(storage.Path, "1", "Music", "Example Artist", "Example Album (2019) {mbid-" + Album + "}");
            CollectionAssert.AreEquivalent(new[] { "01-01 - Opening {mbid-" + Album + "}.flac", "01-02 - Middle Song {mbid-" + Album + "}.flac", "02-01 - Closing {mbid-" + Album + "}.flac" }, Directory.GetFiles(folder).Select(Path.GetFileName).ToArray());
            Assert.AreEqual(3L, await host.ScalarAsync("SELECT count(*) FROM \"MediaAssets\" WHERE \"WorkUnitId\" IS NOT NULL AND \"MediaAssetTypeId\" = 2"));
            Assert.AreEqual((short)6, await host.ScalarAsync("SELECT \"AcquisitionRequestStatusTypeId\" FROM \"AcquisitionRequests\""));
        }

        [TestMethod]
        public async Task Music_AnImportedAlbum_IsJudgedByItsFiles_AndIsNotWantedAgain()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var sources = new FakeMusicSources();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, sources);
            await host.Fixture.RunSqlAsync("""UPDATE "AcquisitionProfiles" SET "Definition" = "Definition" || '{"UpgradeAllowed":true,"UpgradeCutoffQuality":"FLAC"}' WHERE "Name" = 'Music'""");
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new ImportMetadataWorkDataV1(MediaType.Music, Album));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            var workId = (await imported.Content.ReadFromJsonAsync<WorkDetailsV1>())!.Id;
            var locale = (long)(await host.ScalarAsync("SELECT min(\"Id\")::bigint FROM \"UiLocales\""))!;
            using var requested = await host.SendAsync(HttpMethod.Post, $"/api/v1/works/{workId}/requests", new CreateRequestDataV1(locale));
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(1, sources.Grabbed.Count);

            var job = Directory.CreateDirectory(Path.Combine(downloads.Path, "Example Artist - Example Album")).FullName;
            foreach (var (name, title, track) in new[] { ("01.flac", "Opening", 1u), ("02.flac", "Middle Song", 2u), ("03.flac", "Closing", 3u) })
            {
                WriteTaggedFlac(Path.Combine(job, name), title, track, Album);
            }

            sources.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Album","status":"Completed","storage":"/downloads/Example Artist - Example Album"}]}}""";
            await RunAsync<MonitorDownloadsV1>(host);
            await LibraryTests.ScanAsync(host, (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"LibraryRoots\""))!);
            const string Qualities = """SELECT string_agg(coalesce("AudioCodec", '-') || ' ' || "QualityKey", ', ') FROM "StoredFiles" """;
            Assert.AreEqual("flac FLAC, flac FLAC, flac FLAC", await host.ScalarAsync(Qualities));
            const string Wanted = """SELECT count(*) FROM "WantedBelowCutoff" """;
            const string Due = """UPDATE "WantedItems" SET "NextSearchAt" = NULL, "PeriodicSearchAt" = NULL""";
            Assert.AreEqual(0L, await host.ScalarAsync(Wanted));
            await host.Fixture.RunSqlAsync(Due);
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(1, sources.Grabbed.Count);

            // Asking for more than the files have wants the album, but never the release they came from.
            await host.Fixture.RunSqlAsync("""UPDATE "AcquisitionProfiles" SET "Definition" = "Definition" || '{"UpgradeCutoffQuality":"FLAC-24"}' WHERE "Name" = 'Music'""");
            Assert.AreNotEqual(0L, await host.ScalarAsync(Wanted));
            await host.Fixture.RunSqlAsync(Due);
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(1, sources.Grabbed.Count);
        }

        [TestMethod]
        public async Task Music_Import_DoesNotExpectASongKeptBehindTheEdition()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var sources = new FakeMusicSources();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, sources);
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new ImportMetadataWorkDataV1(MediaType.Music, Album));
            var work = (await imported.Content.ReadFromJsonAsync<WorkDetailsV1>())!;
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number", "Title", "DiscNumber") VALUES (900, {work.Id}, 5, 1001, 'Kept', 2);
                INSERT INTO "MusicLikes" ("ProfileId", "WorkId", "WorkUnitId") SELECT "Id", {work.Id}, 900 FROM "Profiles" LIMIT 1;
                """);
            var locale = (long)(await host.ScalarAsync("SELECT min(\"Id\")::bigint FROM \"UiLocales\""))!;
            using var requested = await host.SendAsync(HttpMethod.Post, $"/api/v1/works/{work.Id}/requests", new CreateRequestDataV1(locale));
            Assert.AreEqual(HttpStatusCode.OK, requested.StatusCode, await requested.Content.ReadAsStringAsync());
            await RunAsync<SearchDueWantedV1>(host);

            // Files that name no song are the edition's songs in order: as many as the edition has, without the kept one.
            var job = Directory.CreateDirectory(Path.Combine(downloads.Path, "Example Artist - Example Album")).FullName;
            foreach (var (name, size) in new[] { ("x.flac", 3000), ("y.flac", 3100), ("z.flac", 3200) })
            {
                File.WriteAllBytes(Path.Combine(job, name), new byte[size]);
            }

            sources.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Album","status":"Completed","storage":"/downloads/Example Artist - Example Album"}]}}""";
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual(3L, await host.ScalarAsync("SELECT count(*) FROM \"MediaAssets\" WHERE \"WorkUnitId\" IS NOT NULL AND \"WorkUnitId\" <> 900"));
            Assert.AreEqual((short)6, await host.ScalarAsync("SELECT \"AcquisitionRequestStatusTypeId\" FROM \"AcquisitionRequests\""));
            Assert.AreEqual((short)1, await host.ScalarAsync($"SELECT \"WorkListStatusId\" FROM \"WorkListEntries\" WHERE \"Id\" = {work.Id}"));
        }

        [TestMethod]
        [DataRow("Metallica", "Metallica", "Metallica - Metallica (1991) [FLAC]", "Matches")]
        [DataRow("Metallica", "Metallica", "Metallica - Load (1996) [FLAC]", "WrongTitle")]
        [DataRow("Led Zeppelin", "Led Zeppelin", "Led_Zeppelin-Led_Zeppelin_III-REMASTERED-WEB-FLAC-2014-GRP", "AmbiguousTitle")]
        [DataRow("Now Hits", "Various Artists", "VA - Now Hits (2020) [MP3 320]", "Matches")]
        [DataRow("Don't Stop", "Beyoncé", "Beyonce-Dont_Stop-WEB-2019-GRP", "Matches")]
        [DataRow("Back in Black", "AC/DC", "ACDC - Back in Black (1980) [FLAC]", "Matches")]
        [DataRow("The Wall", "Pink Floyd", "Pink Floyd - The Wall (1979) [FLAC]", "Matches")]
        [DataRow("Alive", "Live", "Live - Alive (1999) [FLAC]", "Matches")]
        public void Music_ArtistAndAlbum_AreSeparateRuns(string album, string artist, string release, string expected) =>
            Assert.AreEqual(expected, MusicReleaseJudge.Judge([album], artist,
                new ReleaseOffer(release, 1, "Indexer", 25, "guid", new Uri("https://indexer.example.test/guid"), null, 1_000_000, DateTimeOffset.UtcNow, ["title"])).Match.ToString());

        [TestMethod]
        public void Music_Placement_KeepsNaturalOrderAndTiesTheTracksThatNameASong()
        {
            var files = new[] { "10 - Ten.flac", "2 - Two.flac", "1 - One.flac" }.Select(name => new Jularr.Integrations.Data.Storage.StorageFile(name, 1000, DateTime.UtcNow)).ToArray();
            TargetUnit[] songs = [new(0, 1, 1, false, title: "One"), new(0, 1, 2, false, title: "Two"), new(0, 2, 3, false, title: "Three"), new(0, 2, 4, false, title: "Ten")];
            var placed = ImportPlacementLogic.Plan(MediaType.Music, null, "Album", 2019, "FLAC", files, NamingPatternTests.DefaultSet, null, author: "Artist", episodes: songs);

            // The album lacks a song; each file takes its song's number on the song's disc.
            CollectionAssert.AreEqual(new[] { "Artist/Album (2019)/01 - One", "Artist/Album (2019)/02 - Two", "Artist/Album (2019)/02 - Ten" }, placed.Select(placement => placement.TargetStem).ToArray());
            CollectionAssert.AreEqual(new decimal?[] { 1, 2, 4 }, placed.Select(placement => (decimal?)placement.UnitNumber).ToArray());
        }

        [TestMethod]
        public void Music_AudiobookCategoryAndM4b_AreNoMusic()
        {
            var offer = new ReleaseOffer("Metallica - Metallica (1991) [FLAC]", 1, "Indexer", 25, "guid", new Uri("https://indexer.example.test/guid"), null, 1_000_000, DateTimeOffset.UtcNow, ["title"]) { IsAudiobook = true };
            Assert.AreEqual("AudiobookNotWanted", MusicReleaseJudge.Judge(["Metallica"], "Metallica", offer).Rejection?.Code);
            CollectionAssert.AreEqual(new[] { MediaType.Book }, FeedMatcher.ReadMediaTypes(new FeedEntry("Metallica - Metallica [FLAC]", 3030, null, null, null), ReleaseParser.Parse("Metallica - Metallica [FLAC]")));
            CollectionAssert.AreEqual(new[] { 3040 }, AcquisitionSelectionLogic.ReadCategories(AcquisitionKind.Music, [3030, 3040], null));
            CollectionAssert.AreEqual(new[] { 3000 }, AcquisitionSelectionLogic.ReadCategories(AcquisitionKind.Music, [3030], null));
            Assert.IsFalse(LibraryFileTypes.GetImportExtensions(MediaType.Music, null)!.Contains(".m4b"));
            Assert.IsTrue(LibraryFileTypes.GetImportExtensions(MediaType.Book, null)!.Contains(".m4b"));
            var files = new[] { "1 - One.flac", "2 - Two.m4b" }.Select(name => new Jularr.Integrations.Data.Storage.StorageFile(name, 1000, DateTime.UtcNow)).ToArray();
            var placed = ImportPlacementLogic.Plan(MediaType.Music, null, "Album", 2019, "FLAC", files, NamingPatternTests.DefaultSet, null, author: "Artist", trackCount: 2);
            CollectionAssert.AreEqual(new[] { "1 - One.flac" }, placed.Select(placement => placement.SourcePath).ToArray());
        }

        [TestMethod]
        public async Task Music_LibraryScan_KeepsAnM4bItHad_AndTakesNoNewOne()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeMusicSources());
            var mountId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StorageMounts\""))!;
            var rootId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"LibraryRoots\""))!;
            var folder = Directory.CreateDirectory(Path.Combine(storage.Path, mountId.ToString(System.Globalization.CultureInfo.InvariantCulture), "Music", "Unsorted")).FullName;
            File.WriteAllBytes(Path.Combine(folder, "old.m4b"), new byte[100]);
            File.WriteAllBytes(Path.Combine(folder, "new.m4b"), new byte[100]);
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (10, 6, 'Album');
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number", "Title") VALUES (101, 10, 5, 1, 'One');
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (1, 10);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (1, 10, 1);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES (1, 10, 1, 101, 2);
                INSERT INTO "StoredFiles" ("LibraryRootId", "MediaAssetId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt") VALUES ({rootId}, 1, 'Unsorted/old.m4b', 100, now(), now() - interval '1 day')
                """);

            await LibraryTests.ScanAsync(host, rootId);
            Assert.AreEqual("Unsorted/old.m4b=present", await host.ScalarAsync("""
                SELECT string_agg("RelativePath" || CASE WHEN "MissingSince" IS NULL THEN '=present' ELSE '=missing' END, ' ') FROM "StoredFiles"
                """));
        }

        [TestMethod]
        public void Music_Placement_FollowsTagsOverNames()
        {
            var files = new[] { "a.flac", "b.flac", "c.flac" }.Select(name => new Jularr.Integrations.Data.Storage.StorageFile(name, 1000, DateTime.UtcNow)).ToArray();
            var tags = new Dictionary<string, AudioTags> { ["a.flac"] = new("Closing", 2, 1, null), ["b.flac"] = new("Opening", 1, 1, null), ["c.flac"] = new("Middle Song", 1, 2, null) };
            var placed = ImportPlacementLogic.Plan(MediaType.Music, null, "Album", 2019, "FLAC", files, NamingPatternTests.DefaultSet, null, author: "Artist", trackCount: 3, tags: tags);
            CollectionAssert.AreEqual(new[] { "Artist/Album (2019)/01 - Opening", "Artist/Album (2019)/02 - Middle Song", "Artist/Album (2019)/01 - Closing" },
                placed.Select(placement => placement.TargetStem).ToArray());
            CollectionAssert.AreEqual(new[] { "b.flac", "c.flac", "a.flac" }, placed.Select(placement => placement.SourcePath).ToArray());
        }

        [TestMethod]
        public async Task Music_LibraryScan_AssignsFilesTaggedWithTheirAlbumInTagOrder()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeMusicSources());
            var mountId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StorageMounts\""))!;
            var rootId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"LibraryRoots\""))!;

            // Files named in no order carry the album's MusicBrainz release group and their disc and track; an untagged file stays for a person.
            var folder = Directory.CreateDirectory(Path.Combine(storage.Path, mountId.ToString(System.Globalization.CultureInfo.InvariantCulture), "Music", "Unsorted")).FullName;
            foreach (var (name, title, track) in new[] { ("b.flac", "Opening", 1u), ("a.flac", "Closing", 3u), ("c.flac", "Middle Song", 2u) })
            {
                WriteTaggedFlac(Path.Combine(folder, name), title, track, Album);
            }

            File.WriteAllBytes(Path.Combine(folder, "loose.flac"), new byte[100]);
            Assert.AreEqual("Middle Song", AudioTagReader.Read(Path.Combine(folder, "c.flac"))?.Title);
            await LibraryTests.ScanAsync(host, rootId);
            Assert.AreEqual("Unsorted/b.flac=1 Unsorted/c.flac=2 Unsorted/a.flac=3", await host.ScalarAsync("""
                SELECT string_agg(file."RelativePath" || '=' || unit."Number"::integer, ' ' ORDER BY unit."Number")
                FROM "StoredFiles" AS file JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId" JOIN "WorkUnits" AS unit ON unit."Id" = asset."WorkUnitId"
                """));
            Assert.AreEqual("Example Album", await host.ScalarAsync("SELECT \"CanonicalTitle\" FROM \"Works\""));
            Assert.AreEqual(DBNull.Value, await host.ScalarAsync("SELECT \"MediaAssetId\" FROM \"StoredFiles\" WHERE \"RelativePath\" = 'Unsorted/loose.flac'"));
        }

        [TestMethod]
        public async Task Music_LibraryScan_BindsAnIncompleteAlbum_AndTriesFilesWithoutASongAgain()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeMusicSources());
            var mountId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StorageMounts\""))!;
            var rootId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"LibraryRoots\""))!;
            var folder = Directory.CreateDirectory(Path.Combine(storage.Path, mountId.ToString(System.Globalization.CultureInfo.InvariantCulture), "Music", "Unsorted")).FullName;
            foreach (var (name, title, track) in new[] { ("a.flac", "Opening", 1u), ("b.flac", "Closing", 3u), ("c.flac", "Bonus", 2u), ("d.flac", "Extra", 4u) })
            {
                WriteTaggedFlac(Path.Combine(folder, name), title, track, Album);
            }

            const string Bound = """
                SELECT string_agg(file."RelativePath" || '=' || COALESCE(unit."Number"::integer::text, '-'), ' ' ORDER BY file."RelativePath")
                FROM "StoredFiles" AS file JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId" LEFT JOIN "WorkUnits" AS unit ON unit."Id" = asset."WorkUnitId"
                """;
            await LibraryTests.ScanAsync(host, rootId);
            Assert.AreEqual("Unsorted/a.flac=1 Unsorted/b.flac=3 Unsorted/c.flac=- Unsorted/d.flac=-", await host.ScalarAsync(Bound));
            using var read = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + await host.ScalarAsync("SELECT \"Id\" FROM \"Works\"") + "/missing-tracks");
            var missing = (await read.Content.ReadFromJsonAsync<BaseDataList<Jularr.Backend.Data.User.Media.V1.WorkMissingTrackV1>>())!;
            Assert.AreEqual("Middle Song", missing.Single().Title);

            // Both extras now name the missing song; the one a person assigned is left as it is.
            await host.Fixture.RunSqlAsync("UPDATE \"MediaAssets\" SET \"IsProtected\" = TRUE WHERE \"Id\" = (SELECT \"MediaAssetId\" FROM \"StoredFiles\" WHERE \"RelativePath\" = 'Unsorted/d.flac')");
            WriteTaggedFlac(Path.Combine(folder, "c.flac"), "Middle Song", 2, Album);
            WriteTaggedFlac(Path.Combine(folder, "d.flac"), "Middle Song", 2, Album);
            await LibraryTests.ScanAsync(host, rootId);
            Assert.AreEqual("Unsorted/a.flac=1 Unsorted/b.flac=3 Unsorted/c.flac=2 Unsorted/d.flac=-", await host.ScalarAsync(Bound));
        }

        [TestMethod]
        public void Music_Fingerprints_NameTheAlbumEveryFileOfAFolderMatches()
        {
            var answer = System.Text.Json.JsonDocument.Parse($$"""
                {"status":"ok","results":[
                  {"score":0.95,"recordings":[{"id":"r1","releasegroups":[{"id":"{{Album}}"},{"id":"11111111-2222-3333-4444-555555555555"}]}]},
                  {"score":0.4,"recordings":[{"id":"r2","releasegroups":[{"id":"99999999-2222-3333-4444-555555555555"}]}]}]}
                """);
            var groups = Jularr.Integrations.Logic.AcoustId.AcoustIdClient.Parse(answer.RootElement);
            CollectionAssert.AreEqual(new[] { Album, "11111111-2222-3333-4444-555555555555" }, groups.ToArray());
            Assert.AreEqual(Album, MusicFingerprintLogic.Album([groups, [Album, "aaaaaaaa-2222-3333-4444-555555555555"]]));
            Assert.IsNull(MusicFingerprintLogic.Album([groups, groups]));
            Assert.IsNull(MusicFingerprintLogic.Album([groups, []]));
            var fingerprint = AudioFingerprinter.Parse("""{"duration": 183.47, "fingerprint": "AQADtE"}""");
            Assert.AreEqual((183, "AQADtE"), (fingerprint.DurationSeconds, fingerprint.Value));
        }

        [TestMethod]
        public async Task MusicBrainz_Album_GivesKindsTheMostVotedGenresAndEachSongsLengthAndRecording()
        {
            var sources = new FakeMusicSources
            {
                Group = $$"""
                    {"id":"{{Album}}","title":"Example Album","primary-type":"EP","secondary-types":["Live","Demo"],
                     "genres":[{"name":"one","count":1},{"name":"six","count":0},{"name":"rock","count":9},{"name":"pop","count":5},{"name":"folk","count":3},{"name":"jazz","count":2}]}
                    """,
                Edition = """
                    {"media":[{"position":1,"tracks":[
                      {"title":"Own length","length":61000,"recording":{"id":"11111111-0000-0000-0000-000000000001","length":59000}},
                      {"title":"Recording's length","length":null,"recording":{"id":"11111111-0000-0000-0000-000000000002","length":62000}},
                      {"title":"Nothing"}]}]}
                    """
            };
            var client = new MusicBrainzClient(new HttpClient(sources) { BaseAddress = new Uri("https://musicbrainz.org/ws/2/") }, new RequestPace<MusicBrainzClient>(TimeSpan.Zero));

            var details = await client.ReadAsync(Album, CancellationToken.None);
            Assert.AreEqual("EP", details.Album.PrimaryType);
            CollectionAssert.AreEqual(new[] { "Live", "Demo" }, details.Album.SecondaryTypes!.ToArray());
            CollectionAssert.AreEqual(new[] { "rock", "pop", "folk", "jazz", "one" }, details.Album.Genres.ToArray());
            CollectionAssert.AreEqual(new long?[] { 61000, 62000, null }, details.Tracks.Select(track => track.DurationMs).ToArray());
            CollectionAssert.AreEqual(new[] { "11111111-0000-0000-0000-000000000001", "11111111-0000-0000-0000-000000000002", null }, details.Tracks.Select(track => track.RecordingId).ToArray());

            sources.Group = $$"""{"id":"{{Album}}","title":"Example Album"}""";
            var bare = await client.ReadAsync(Album, CancellationToken.None);
            Assert.IsNull(bare.Album.PrimaryType);
            Assert.IsNull(bare.Album.SecondaryTypes);
            Assert.AreEqual(0, bare.Album.Genres.Count);
        }

        [TestMethod]
        public async Task Album_FactsAreSaved_ShownInTheDetails_AndARefreshKeepsWhatItNoLongerNamesAndOwnValues()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var sources = new FakeMusicSources
            {
                Group = $$"""{"id":"{{Album}}","title":"Example Album","primary-type":"Album","secondary-types":["Compilation"],"genres":[{"name":"rock","count":2},{"name":"pop","count":1}]}""",
                Edition = """{"media":[{"position":1,"tracks":[{"title":"Opening","length":61000,"recording":{"id":"11111111-0000-0000-0000-000000000001"}}]}]}"""
            };
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, sources);
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new ImportMetadataWorkDataV1(MediaType.Music, Album));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            var workId = (await imported.Content.ReadFromJsonAsync<WorkDetailsV1>())!.Id;

            var details = await ReadDetailsAsync(host, workId);
            Assert.AreEqual(AlbumKind.Album, details.AlbumKindId);
            CollectionAssert.AreEqual(new[] { AlbumSecondaryKind.Compilation }, details.AlbumSecondaryKindIds);
            Assert.AreEqual("rock, pop", details.Genres);
            using var missing = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + workId + "/missing-tracks");
            Assert.AreEqual(61000L, (await missing.Content.ReadFromJsonAsync<BaseDataList<Jularr.Backend.Data.User.Media.V1.WorkMissingTrackV1>>())!.Single().DurationMs);

            // The next answer names none of it.
            sources.Group = $$"""{"id":"{{Album}}","title":"Example Album"}""";
            sources.Edition = """{"media":[{"position":1,"tracks":[{"title":"Opening"}]}]}""";
            await RefreshAsync(host, workId);
            details = await ReadDetailsAsync(host, workId);
            Assert.AreEqual(AlbumKind.Album, details.AlbumKindId);
            CollectionAssert.AreEqual(new[] { AlbumSecondaryKind.Compilation }, details.AlbumSecondaryKindIds);
            Assert.AreEqual("rock, pop", details.Genres);
            Assert.AreEqual(61000L, await host.ScalarAsync("SELECT \"DurationMs\" FROM \"WorkUnits\""));
            Assert.AreEqual("11111111-0000-0000-0000-000000000001", await host.ScalarAsync("SELECT \"RecordingId\" FROM \"WorkUnits\""));

            // A person's own genres stay over newer ones.
            await host.Fixture.RunSqlAsync($"""INSERT INTO "WorkMetadataFacts" ("WorkId", "FactKey", "Value", "IsManual") VALUES ({workId}, 'Genres', 'My Genre', TRUE)""");
            sources.Group = $$"""{"id":"{{Album}}","title":"Example Album","genres":[{"name":"jazz","count":1}]}""";
            await RefreshAsync(host, workId);
            Assert.AreEqual("My Genre", (await ReadDetailsAsync(host, workId)).Genres);
            Assert.AreEqual("jazz", await host.ScalarAsync("SELECT \"Value\" FROM \"WorkMetadataFacts\" WHERE \"FactKey\" = 'Genres' AND NOT \"IsManual\""));
        }

        [TestMethod]
        public async Task Fill_AlbumImportedBeforeItsFactsWereStored_IsReadOnceMore()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var sources = new FakeMusicSources();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, sources);
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new ImportMetadataWorkDataV1(MediaType.Music, Album));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            await host.Fixture.RunSqlAsync("DELETE FROM \"MusicAlbums\"");
            sources.Edition = """{"media":[{"position":1,"tracks":[{"title":"Opening","length":61000}]}]}""";

            await using (var scope = host.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<Service.System.Media.V1.FillWorkMetadataV1>().ExecuteAsync<UpdateResult>(new Data.System.Media.V1.CoverParametersV1(), default);
            }

            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"MusicAlbums\""));
            Assert.AreEqual(61000L, await host.ScalarAsync("SELECT \"DurationMs\" FROM \"WorkUnits\" WHERE \"Number\" = 1"));
        }

        private static async Task<Jularr.Backend.Data.User.Media.V1.WorkDetailsV1> ReadDetailsAsync(Host host, long workId)
        {
            using var read = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + workId);
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            return (await read.Content.ReadFromJsonAsync<Jularr.Backend.Data.User.Media.V1.WorkDetailsV1>())!;
        }

        private static async Task RefreshAsync(Host host, long workId)
        {
            using var refreshed = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/" + workId + "/metadata");
            Assert.AreEqual(HttpStatusCode.OK, refreshed.StatusCode, await refreshed.Content.ReadAsStringAsync());
        }

        // A FLAC stream header without audio, tagged as Picard tags an album's track.
        private static void WriteTaggedFlac(string path, string title, uint track, string releaseGroup)
        {
            var info = new byte[34];
            info[0] = 0x10;
            info[2] = 0x10;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(info.AsSpan(10), (44100UL << 44) | (1UL << 41) | (15UL << 36));
            File.WriteAllBytes(path, [.. "fLaC"u8, 0x80, 0, 0, 34, .. info, .. new byte[64]]);
            using var file = TagLib.File.Create(path);
            file.Tag.Title = title;
            file.Tag.Disc = 1;
            file.Tag.Track = track;
            file.Tag.MusicBrainzReleaseGroupId = releaseGroup;
            file.Save();
        }

        [TestMethod]
        [DataRow("Example Artist - Example Album (2019) [FLAC 24bit]", "FLAC-24")]
        [DataRow("Example Artist - Example Album (2019) [FLAC 24-96]", "FLAC-24")]
        [DataRow("Example Artist - Example Album (2019) [Hi-Res FLAC]", "FLAC-24")]
        [DataRow("Example Artist - Example Album (2019) MP3 320kbps", "MP3-320")]
        [DataRow("Example_Artist-Example_Album-WEB-2019-GRP", "AUDIO")]
        [DataRow("Example Artist - Example Album (2019) MP3 320", "MP3-320")]
        [DataRow("Example Artist - Example Album (2019) [MP3 V0]", "MP3-V0")]
        public void Music_ReleaseNames_NameTheirFormat(string title, string quality) =>
            Assert.AreEqual(quality, ReleaseQuality.GetKey(MusicReleaseJudge.Parse(title)));

        private static async Task<Host> CreateHostAsync(string storage, string downloads, FakeMusicSources sources)
        {
            var host = await LibraryTests.CreateHostAsync(storage, services: services =>
            {
                services.AddHttpClient<MusicBrainzClient>().ConfigurePrimaryHttpMessageHandler(() => sources);
                services.AddHttpClient<NewznabClient>().ConfigurePrimaryHttpMessageHandler(() => sources);
                services.AddHttpClient<SabnzbdClient>().ConfigurePrimaryHttpMessageHandler(() => sources);
            });

            // A writable music library, one indexer and one client.
            var mountId = await LibraryTests.CreateMountAsync(host);
            await host.Fixture.RunSqlAsync("UPDATE \"StorageMounts\" SET \"IsReadOnly\" = FALSE");
            Directory.CreateDirectory(Path.Combine(storage, mountId.ToString(System.Globalization.CultureInfo.InvariantCulture), "Music"));
            await LibraryTests.CreateRootAsync(host, mountId, "Music", MediaType.Music);
            foreach (var data in new[]
            {
                new SaveAcquisitionConnectionDataV1("Indexer", AcquisitionConnectionType.Newznab, "https://indexer.example.test/", "indexer-key", true, 10, [3040], null, null, null),
                new SaveAcquisitionConnectionDataV1("SAB", AcquisitionConnectionType.Sabnzbd, "https://sab.example.test", "client-key", true, 10, [], "music", "/downloads", downloads)
            })
            {
                using var created = await host.SendAsync(HttpMethod.Post, Connections, data);
                Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            }

            return host;
        }

        private static async Task RunAsync<TService>(Host host) where TService : Service.Core.SystemService<AcquisitionCycleParametersV1, NoData>
        {
            await using var scope = host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<TService>().ExecuteAsync<UpdateResult>(new AcquisitionCycleParametersV1(), default);
        }

        internal sealed class FakeMusicSources : HttpMessageHandler
        {
            public string Group { get; set; } = $$"""{"id":"{{Album}}","title":"Example Album","primary-type":"Album","first-release-date":"2019-05-03","artist-credit":[{"name":"Example Artist","joinphrase":""}]}""";
            public string Edition { get; set; } = """{"media":[{"position":2,"tracks":[{"title":"Closing"}]},{"position":1,"tracks":[{"title":"Opening"},{"title":"Middle Song"}]}]}""";

            public List<string> Grabbed { get; } = [];
            public List<string> Searches { get; } = [];
            public string History { get; set; } = """{"history":{"slots":[]}}""";

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var uri = request.RequestUri!;
                switch (uri.Host)
                {
                    case "musicbrainz.org" when uri.AbsolutePath == "/ws/2/release-group":
                        return Json("{\"release-groups\":[" + Group + "]}");
                    case "musicbrainz.org" when uri.AbsolutePath == "/ws/2/release-group/" + Album:
                        return Json(Group);
                    case "musicbrainz.org" when uri.AbsolutePath == "/ws/2/release":
                        return Json("""{"releases":[{"id":"bbbbbbbb-0000-0000-0000-000000000002","date":"2020-01-01"},{"id":"aaaaaaaa-0000-0000-0000-000000000001","date":"2019-05-03"}]}""");
                    case "musicbrainz.org" when uri.AbsolutePath == "/ws/2/release/aaaaaaaa-0000-0000-0000-000000000001":
                        return Json(Edition);
                    case "indexer.example.test" when uri.Query.Contains("t=caps", StringComparison.Ordinal):
                        return Xml("""
                            <caps><limits max="100" default="100" /><searching><search available="yes" supportedParams="q" /></searching>
                              <categories><category id="3000" name="Audio"><subcat id="3040" name="Lossless" /></category></categories></caps>
                            """);
                    case "indexer.example.test":
                        Searches.Add(uri.Query);
                        return Xml("""
                            <rss xmlns:newznab="http://www.newznab.com/DTD/2010/feeds/attributes/"><channel>
                              <item><title>Example Artist - Example Album (2019) [FLAC] SPOKEN</title><guid>spoken</guid><link>https://indexer.example.test/getnzb/spoken</link><size>300000000</size><newznab:attr name="category" value="3000" /><newznab:attr name="category" value="3030" /></item>
                              <item><title>Example Artist - Example Album (2019) [FLAC]</title><guid>flac</guid><link>https://indexer.example.test/getnzb/flac</link><size>300000000</size></item>
                              <item><title>Example Artist - Example Album (2019) MP3 320</title><guid>mp3</guid><link>https://indexer.example.test/getnzb/mp3</link><size>100000000</size></item>
                              <item><title>Example Artist - Example Album Live (2020) [FLAC]</title><guid>live</guid><link>https://indexer.example.test/getnzb/live</link><size>300000000</size></item>
                              <item><title>Other Artist - Example Album (2019) [FLAC]</title><guid>other</guid><link>https://indexer.example.test/getnzb/other</link><size>300000000</size></item>
                            </channel></rss>
                            """);
                    default:
                        var form = System.Web.HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync(cancellationToken));
                        switch (form["mode"])
                        {
                            case "addurl":
                                Grabbed.Add(form["name"]!);
                                return Json($$"""{"status":true,"nzo_ids":["SABnzbd_nzo_{{Grabbed.Count}}"]}""");
                            case "queue":
                                return Json("""{"queue":{"paused":false,"slots":[]}}""");
                            case "history":
                                return Json(History);
                            default:
                                return Json("""{"version":"4.5.0"}""");
                        }
                }
            }

            private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

            private static HttpResponseMessage Xml(string xml) => new(HttpStatusCode.OK) { Content = new StringContent(xml, Encoding.UTF8, "application/rss+xml") };
        }
    }
}
