using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Playback.V1;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class ProgressTests
    {
        [TestMethod]
        public async Task Progress_EpisodesSeasonsAndSeries_AreMarkedAndClearedForTheProfileOnly()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (show, unit) = await CreateSeriesAsync(host);

            // An episode alone.
            await ChangeAsync(host, show, ProgressAction.Watched, unit["1x2"]);
            Assert.AreEqual(1L, await CountAsync(host, "\"IsCompleted\" AND \"PositionMs\" = 0 AND \"ProgressPositionTypeId\" = 1 AND \"WorkUnitId\" = " + unit["1x2"]));

            // A season marks its aired episodes, keeps a begun one's start, leaves the unaired and the other seasons alone, and creates no row for the season itself.
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "DurationMs")
                SELECT {ProfileSql}, {show}, {unit["1x1"]}, 1, 5000, 60000;
                INSERT INTO "Profiles" ("Id", "OwnerAccountId", "DisplayName", "UiLocaleId") SELECT 77, "OwnerAccountId", 'Other', "UiLocaleId" FROM "Profiles" LIMIT 1;
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") SELECT "OwnerAccountId", 77 FROM "Profiles" WHERE "Id" = 77;
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs") VALUES (77, {show}, {unit["1x1"]}, 1, 7000);
                """);
            var completedAt = await host.ScalarAsync($"SELECT \"CompletedAt\" FROM \"MediaProgress\" WHERE \"WorkUnitId\" = {unit["1x2"]} AND \"ProfileId\" = {ProfileSql}");
            await ChangeAsync(host, show, ProgressAction.Watched, unit["season1"]);
            Assert.AreEqual(2L, await CountAsync(host, $"\"IsCompleted\" AND \"ProfileId\" = {ProfileSql}"));
            Assert.AreEqual(0L, await host.ScalarAsync($"SELECT \"PositionMs\" FROM \"MediaProgress\" WHERE \"WorkUnitId\" = {unit["1x1"]} AND \"ProfileId\" = {ProfileSql}"));
            Assert.AreEqual(completedAt, await host.ScalarAsync($"SELECT \"CompletedAt\" FROM \"MediaProgress\" WHERE \"WorkUnitId\" = {unit["1x2"]} AND \"ProfileId\" = {ProfileSql}"));
            Assert.AreEqual(0L, await CountAsync(host, $"\"WorkUnitId\" IN ({unit["1x3"]}, {unit["season1"]}, {unit["2x1"]})"));

            // The whole series reaches every aired episode, specials too, but no row for the title itself.
            await ChangeAsync(host, show, ProgressAction.Watched, null);
            Assert.AreEqual(4L, await CountAsync(host, $"\"IsCompleted\" AND \"ProfileId\" = {ProfileSql}"));
            Assert.AreEqual(0L, await CountAsync(host, "\"WorkUnitId\" IS NULL"));
            Assert.AreEqual(0L, await CountAsync(host, $"\"WorkUnitId\" = {unit["1x3"]}"));

            // Unwatched takes a season's marks away; everything of the series with the series.
            await ChangeAsync(host, show, ProgressAction.Unwatched, unit["season1"]);
            Assert.AreEqual(2L, await CountAsync(host, $"\"ProfileId\" = {ProfileSql}"));
            await ChangeAsync(host, show, ProgressAction.Unwatched, null);
            Assert.AreEqual(0L, await CountAsync(host, $"\"ProfileId\" = {ProfileSql}"));

            // Another profile's progress is never touched, and a title or unit it does not belong to is not found.
            Assert.AreEqual(1L, await CountAsync(host, "\"ProfileId\" = 77"));
            await ChangeAsync(host, show, ProgressAction.Watched, null);
            Assert.AreEqual(7000L, await host.ScalarAsync("SELECT \"PositionMs\" FROM \"MediaProgress\" WHERE \"ProfileId\" = 77"));
            using var foreignUnit = await host.SendAsync(HttpMethod.Put, "/api/v1/works/" + show + "/progress", new UpdateWorkProgressDataV1(ProgressAction.Watched, (long)(await host.ScalarAsync("SELECT max(\"Id\") + 1000 FROM \"WorkUnits\""))!));
            Assert.AreEqual(HttpStatusCode.NotFound, foreignUnit.StatusCode);
            using var unknown = await host.SendAsync(HttpMethod.Put, "/api/v1/works/987654/progress", new UpdateWorkProgressDataV1(ProgressAction.Watched));
            Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);
        }

        [TestMethod]
        public async Task Marks_UpToAnEpisode_FinishThoseBeforeItAndAreTakenBackAlone()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (show, unit) = await CreateSeriesAsync(host);
            async Task<WorkMarkV1> MarkAsync(long? unitId, bool isUpTo)
            {
                using var marked = await host.SendAsync(HttpMethod.Put, "/api/v1/works/" + show + "/marks", new MarkWorkDataV1(unitId, isUpTo));
                Assert.AreEqual(HttpStatusCode.OK, marked.StatusCode, await marked.Content.ReadAsStringAsync());
                return (await marked.Content.ReadFromJsonAsync<WorkMarkV1>())!;
            }

            // The first was finished long ago, the second is in the middle; "up to" the first of season 2 takes season 1's aired episodes with it, not the specials and not the unaired one.
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "DurationMs", "IsCompleted", "CompletedAt")
                SELECT {ProfileSql}, {show}, entry.* FROM (VALUES ({unit["1x1"]}::bigint, 1, 0, 60000, TRUE, now() - interval '9 days'), ({unit["1x2"]}, 1, 5000, 60000, FALSE, NULL)) AS entry;
                """);
            var mark = await MarkAsync(unit["2x1"], true);
            Assert.IsTrue(mark.HadStarted);
            Assert.AreEqual((unit["1x2"], 5000L), (mark.StartedUnitId!.Value, mark.StartedPositionMs!.Value));
            Assert.AreEqual(3L, await CountAsync(host, $"\"IsCompleted\" AND \"WorkUnitId\" IN ({unit["1x1"]}, {unit["1x2"]}, {unit["2x1"]})"));
            Assert.AreEqual(3L, await CountAsync(host, $"\"WorkId\" = {show}"));

            // Taken back: what was finished before stays, the place in the second returns, the third is open.
            using var undone = await host.SendAsync(HttpMethod.Put, "/api/v1/works/" + show + "/marks/undo",
                new UndoWorkMarkDataV1(mark.MarkedAt, mark.HadStarted, mark.StartedUnitId, mark.StartedPositionMs, mark.StartedProgression));
            Assert.AreEqual(HttpStatusCode.OK, undone.StatusCode, await undone.Content.ReadAsStringAsync());
            Assert.AreEqual(1L, await CountAsync(host, "\"IsCompleted\" AND \"WorkUnitId\" = " + unit["1x1"]));
            Assert.AreEqual(1L, await CountAsync(host, "NOT \"IsCompleted\" AND \"PositionMs\" = 5000 AND \"WorkUnitId\" = " + unit["1x2"]));
            Assert.AreEqual(2L, await CountAsync(host, $"\"WorkId\" = {show}"));

            // A volume is read without a page of it opened here; a film is the title itself; a unit of another title is not found.
            var book = await CreateWorkAsync(host, MediaType.Book, "Book");
            await host.Fixture.RunSqlAsync($"""INSERT INTO "WorkUnits" ("WorkId", "WorkUnitTypeId", "Number") VALUES ({book}, 3, 1), ({book}, 3, 2), ({book}, 3, 3);""");
            var second = (long)(await host.ScalarAsync($"SELECT \"Id\" FROM \"WorkUnits\" WHERE \"WorkId\" = {book} AND \"Number\" = 2"))!;
            using var foreign = await host.SendAsync(HttpMethod.Put, "/api/v1/works/" + show + "/marks", new MarkWorkDataV1(second));
            Assert.AreEqual(HttpStatusCode.NotFound, foreign.StatusCode);
            (show, _) = (book, unit);
            Assert.IsFalse((await MarkAsync(second, false)).HadStarted);
            Assert.AreEqual(1L, await CountAsync(host, $"\"IsCompleted\" AND \"ProgressPositionTypeId\" = 2 AND \"Progression\" = 1 AND \"WorkUnitId\" = {second}"));
            show = await CreateWorkAsync(host, MediaType.Movie, "Film");
            await MarkAsync(null, false);
            Assert.AreEqual(1L, await CountAsync(host, $"\"IsCompleted\" AND \"WorkUnitId\" IS NULL AND \"WorkId\" = {show}"));
        }

        [TestMethod]
        public async Task Progress_FilmsBooksAndGames_FollowTheirOwnRules()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);

            // A film has its own progress: it completes without a file, once, and clears.
            var film = await CreateWorkAsync(host, MediaType.Movie, "Film");
            await ChangeAsync(host, film, ProgressAction.Watched, null);
            await ChangeAsync(host, film, ProgressAction.Watched, null);
            Assert.AreEqual(1L, await CountAsync(host, "\"WorkUnitId\" IS NULL AND \"IsCompleted\" AND \"PositionMs\" = 0"));
            await ChangeAsync(host, film, ProgressAction.Unwatched, null);
            Assert.AreEqual(0L, await CountAsync(host, "TRUE"));

            // A book's volumes complete only where the profile has progress; a volume without one stays without, and unread removes it.
            var book = await CreateWorkAsync(host, MediaType.Book, "Book");
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WorkUnits" ("WorkId", "WorkUnitTypeId", "Number") VALUES ({book}, 3, 1), ({book}, 3, 2);
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "Locator", "Progression")
                SELECT {ProfileSql}, {book}, unit."Id", 2, 'p12', 0.4 FROM "WorkUnits" AS unit WHERE unit."WorkId" = {book} AND unit."Number" = 1;
                """);
            await ChangeAsync(host, book, ProgressAction.Watched, null);
            Assert.AreEqual(1L, await CountAsync(host, "\"IsCompleted\" AND \"Progression\" = 1 AND \"Locator\" = 'p12'"));
            Assert.AreEqual(1L, await CountAsync(host, "TRUE"));
            await ChangeAsync(host, book, ProgressAction.Unwatched, null);
            Assert.AreEqual(0L, await CountAsync(host, "TRUE"));

            // The time played in a game is no watching.
            var game = await CreateWorkAsync(host, MediaType.Game, "Game");
            await host.Fixture.RunSqlAsync($"INSERT INTO \"MediaProgress\" (\"ProfileId\", \"WorkId\", \"ProgressPositionTypeId\", \"PositionMs\") VALUES ({ProfileSql}, {game}, 3, 90000)");
            await ChangeAsync(host, game, ProgressAction.Watched, null);
            await ChangeAsync(host, game, ProgressAction.Unwatched, null);
            Assert.AreEqual(90000L, await host.ScalarAsync("SELECT \"PositionMs\" FROM \"MediaProgress\""));
            Assert.AreEqual(false, await host.ScalarAsync("SELECT \"IsCompleted\" FROM \"MediaProgress\""));
        }

        [TestMethod]
        public async Task Progress_AFinishedGame_IsMarkedOnTheRowOfItsPlayTime()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            const string row = "SELECT concat_ws(' ', \"IsCompleted\"::text, (\"CompletedAt\" IS NOT NULL)::text, \"ProgressPositionTypeId\"::text, \"PositionMs\"::text) FROM \"MediaProgress\"";

            // Played: the mark is set and taken away, the play time and the last play stay as they were.
            var played = await CreateWorkAsync(host, MediaType.Game, "Played");
            await host.Fixture.RunSqlAsync($"INSERT INTO \"MediaProgress\" (\"ProfileId\", \"WorkId\", \"ProgressPositionTypeId\", \"PositionMs\", \"UpdatedAt\") VALUES ({ProfileSql}, {played}, 3, 90000, TIMESTAMPTZ '2026-01-02 10:00:00+00')");
            var playedAt = await host.ScalarAsync("SELECT \"UpdatedAt\" FROM \"MediaProgress\"");
            await ChangeAsync(host, played, ProgressAction.Watched, null);
            Assert.AreEqual("true true 3 90000", await host.ScalarAsync(row));
            Assert.AreEqual(playedAt, await host.ScalarAsync("SELECT \"UpdatedAt\" FROM \"MediaProgress\""));
            await ChangeAsync(host, played, ProgressAction.Unwatched, null);
            Assert.AreEqual("false false 3 90000", await host.ScalarAsync(row));
            Assert.AreEqual(playedAt, await host.ScalarAsync("SELECT \"UpdatedAt\" FROM \"MediaProgress\""));

            // Never played: the mark makes the row, without play time.
            await host.Fixture.RunSqlAsync("DELETE FROM \"MediaProgress\"");
            var fresh = await CreateWorkAsync(host, MediaType.Game, "Fresh");
            await ChangeAsync(host, fresh, ProgressAction.Watched, null);
            Assert.AreEqual("true true 3 0", await host.ScalarAsync(row));
            await ChangeAsync(host, fresh, ProgressAction.Unwatched, null);
            Assert.AreEqual("false false 3 0", await host.ScalarAsync(row));
        }

        [TestMethod]
        public async Task Continue_SeveralStartedEpisodes_ListsTheTitleOnceWithTheLastTouched()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (show, unit) = await CreateSeriesAsync(host);

            // Three begun episodes with the profile's last touch on the third, which has no file; the second has the newest one with a file.
            await host.Fixture.RunSqlAsync($"""
                DO $$
                DECLARE mount bigint; root bigint; edition bigint; version bigint; asset bigint; episode record;
                BEGIN
                    INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") VALUES ('Continue', 3, 'C:\continue', FALSE) RETURNING "Id" INTO mount;
                    INSERT INTO "LibraryRoots" ("Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES ('Continue', 2, mount, 'series') RETURNING "Id" INTO root;
                    INSERT INTO "WorkEditions" ("WorkId", "LanguageCode") VALUES ({show}, 'en') RETURNING "Id" INTO edition;
                    INSERT INTO "WorkVersions" ("WorkId", "WorkEditionId") VALUES ({show}, edition) RETURNING "Id" INTO version;
                    FOR episode IN SELECT * FROM (VALUES ({unit["1x1"]}, 3), ({unit["1x2"]}, 2), ({unit["1x3"]}, 1)) AS episodes ("Id", "HoursAgo") LOOP
                        IF episode."Id" <> {unit["1x3"]} THEN
                            INSERT INTO "MediaAssets" ("WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES ({show}, version, episode."Id", 1) RETURNING "Id" INTO asset;
                            INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt")
                            VALUES (root, 'continue/' || episode."Id" || '.mkv', 1000, now(), asset, now());
                        END IF;
                        INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "DurationMs", "UpdatedAt")
                        VALUES ({ProfileSql}, {show}, episode."Id", 1, 500, 1000, now() - episode."HoursAgo" * interval '1 hour');
                    END LOOP;
                END $$;
                """);
            var secondAsset = (long)(await host.ScalarAsync($"SELECT \"Id\" FROM \"MediaAssets\" WHERE \"WorkUnitId\" = {unit["1x2"]}"))!;

            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/continue");
            var shelf = (await response.Content.ReadFromJsonAsync<BaseDataList<ContinueItemV1>>())!;
            Assert.AreEqual(secondAsset, shelf.Single(item => item.WorkId == show).MediaAssetId);

            // the row of one medium alone
            foreach (var (query, found) in new[] { ("mediaTypeIds=2", 1), ("mediaTypeIds=1", 0), ("mediaSubtypeIds=1", 0) })
            {
                using var one = await host.SendAsync(HttpMethod.Get, "/api/v1/continue?" + query);
                Assert.AreEqual(found, (await one.Content.ReadFromJsonAsync<BaseDataList<ContinueItemV1>>())!.Count(item => item.WorkId == show), query);
            }
        }

        [TestMethod]
        public async Task Continue_AFinishedEpisodeWithALaterOne_ShowsTheNextEpisodeUntilNoneIsLeft()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (show, unit) = await CreateSeriesAsync(host);
            await AddFilesAsync(host, show, unit["1x1"], unit["1x2"]);

            // Nothing is started yet.
            Assert.IsNull(await ContinueAsync(host, show));

            // The first episode is finished and the second has a file: it is next, with its season.
            await FinishAsync(host, show, unit["1x1"], 3);
            var next = await ContinueAsync(host, show);
            Assert.AreEqual((unit["1x2"], WorkUnitType.Episode, 2m, 1m, 0L), (next!.WorkUnitId, next.WorkUnitTypeId, next.UnitNumber, next.ParentUnitNumber, next.PositionMs));

            // The last episode with a file is finished: nothing is left to continue.
            await FinishAsync(host, show, unit["1x2"], 2);
            Assert.IsNull(await ContinueAsync(host, show));

            // A file for the next episode arrives later (it airs only in 20 days): the title returns at that episode.
            await AddFilesAsync(host, show, unit["1x3"]);
            Assert.AreEqual(unit["1x3"], (await ContinueAsync(host, show))!.WorkUnitId);

            // Finished, the title leaves again; the series with no further episode is not offered.
            await FinishAsync(host, show, unit["1x3"], 1);
            Assert.IsNull(await ContinueAsync(host, show));
        }

        [TestMethod]
        public async Task Continue_TheNextEpisodeInTheNextSeason_ShowsAheadOfAnOlderTitleAndSkipsSpecials()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (show, unit) = await CreateSeriesAsync(host);
            var (other, otherUnit) = await CreateSeriesAsync(host);
            await AddFilesAsync(host, show, unit["0x1"], unit["1x3"], unit["2x1"]);
            await AddFilesAsync(host, other, otherUnit["1x1"], otherUnit["1x2"]);

            // The last episode of season one is finished (the special has a file too); the profile finished another title's first episode a day earlier.
            await FinishAsync(host, other, otherUnit["1x1"], 24);
            await FinishAsync(host, show, unit["1x2"], 2);
            await FinishAsync(host, show, unit["1x3"], 1);
            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/continue");
            var shelf = (await response.Content.ReadFromJsonAsync<BaseDataList<ContinueItemV1>>())!;
            CollectionAssert.AreEqual(new[] { (show, unit["2x1"], 1m, 2m), (other, otherUnit["1x2"], 2m, 1m) },
                shelf.Select(item => (item.WorkId, item.WorkUnitId!.Value, item.UnitNumber!.Value, item.ParentUnitNumber!.Value)).ToArray());
        }

        [TestMethod]
        public async Task Continue_SomeEpisodesWatchedWithGaps_ShowsTheFirstUnwatchedOneAfterTheLastWatched()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (show, unit) = await CreateSeriesAsync(host);
            await AddFilesAsync(host, show, unit["1x1"], unit["1x2"], unit["1x3"], unit["2x1"]);

            // Episodes one and three are watched, two is not; three was watched last, so season two follows.
            await FinishAsync(host, show, unit["1x1"], 3);
            await FinishAsync(host, show, unit["1x3"], 1);
            Assert.AreEqual(unit["2x1"], (await ContinueAsync(host, show))!.WorkUnitId);

            // Watched last, episode one is followed by the gap.
            await host.Fixture.RunSqlAsync($"UPDATE \"MediaProgress\" SET \"UpdatedAt\" = now() WHERE \"WorkUnitId\" = {unit["1x1"]}");
            Assert.AreEqual(unit["1x2"], (await ContinueAsync(host, show))!.WorkUnitId);

            // A title taken out of the row stays out until the next progress.
            using var removed = await host.SendAsync(HttpMethod.Delete, "/api/v1/continue/" + show);
            Assert.AreEqual(HttpStatusCode.OK, removed.StatusCode);
            Assert.IsNull(await ContinueAsync(host, show));
        }

        [TestMethod]
        public async Task Continue_ARemovedTitle_LeavesTheRowKeepsItsProgressAndReturnsWithNewProgress()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (show, unit) = await CreateSeriesAsync(host);
            await host.Fixture.RunSqlAsync($"""
                DO $$
                DECLARE mount bigint; root bigint; edition bigint; version bigint; asset bigint;
                BEGIN
                    INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") VALUES ('Continue', 3, 'C:\continue', FALSE) RETURNING "Id" INTO mount;
                    INSERT INTO "LibraryRoots" ("Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES ('Continue', 2, mount, 'series') RETURNING "Id" INTO root;
                    INSERT INTO "WorkEditions" ("WorkId", "LanguageCode") VALUES ({show}, 'en') RETURNING "Id" INTO edition;
                    INSERT INTO "WorkVersions" ("WorkId", "WorkEditionId") VALUES ({show}, edition) RETURNING "Id" INTO version;
                    INSERT INTO "MediaAssets" ("WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES ({show}, version, {unit["1x2"]}, 1) RETURNING "Id" INTO asset;
                    INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt") VALUES (root, 'continue/e2.mkv', 1000, now(), asset, now());
                    INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "DurationMs", "UpdatedAt")
                    VALUES ({ProfileSql}, {show}, {unit["1x2"]}, 1, 500, 1000, now() - interval '1 hour');
                END $$;
                """);

            async Task<ContinueItemV1?> ShelfAsync()
            {
                using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/continue");
                return (await response.Content.ReadFromJsonAsync<BaseDataList<ContinueItemV1>>())!.FirstOrDefault(item => item.WorkId == show);
            }

            // The row knows the episode it stands at and whether the title is a favorite.
            var item = await ShelfAsync();
            Assert.AreEqual((unit["1x2"], false), (item!.WorkUnitId, item.IsWatchlisted));
            using var favorite = await host.SendAsync(HttpMethod.Put, "/api/v1/watchlist/" + show, new UpdateWatchlistDataV1(true));
            Assert.AreEqual(HttpStatusCode.OK, favorite.StatusCode);
            Assert.IsTrue((await ShelfAsync())!.IsWatchlisted);

            // Removed: the row leaves at once, the progress stays, an unknown title is refused.
            using var removed = await host.SendAsync(HttpMethod.Delete, "/api/v1/continue/" + show);
            Assert.AreEqual(HttpStatusCode.OK, removed.StatusCode, await removed.Content.ReadAsStringAsync());
            Assert.IsNull(await ShelfAsync());
            Assert.AreEqual(1L, await CountAsync(host, "\"PositionMs\" = 500 AND NOT \"IsCompleted\""));
            using var unknown = await host.SendAsync(HttpMethod.Delete, "/api/v1/continue/987654");
            Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);

            // Watching again (any progress write) brings the title back.
            await host.Fixture.RunSqlAsync("UPDATE \"MediaProgress\" SET \"PositionMs\" = 600, \"UpdatedAt\" = now() + interval '1 second'");
            Assert.IsNotNull(await ShelfAsync());

            // Marked watched or unwatched from the row, the episode leaves the row too.
            await ChangeAsync(host, show, ProgressAction.Watched, unit["1x2"]);
            Assert.IsNull(await ShelfAsync());
            await ChangeAsync(host, show, ProgressAction.Unwatched, unit["1x2"]);
            Assert.AreEqual(0L, await CountAsync(host, "\"WorkUnitId\" = " + unit["1x2"]));
        }

        [TestMethod]
        public async Task Home_ContinueCard_OffersItsMenuAsFormsThatWorkWithoutScript()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true);
            var (show, unit) = await CreateSeriesAsync(host);
            await host.Fixture.RunSqlAsync($"""
                DO $$
                DECLARE mount bigint; root bigint; edition bigint; version bigint; asset bigint;
                BEGIN
                    INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") VALUES ('Menu', 3, 'C:\menu', FALSE) RETURNING "Id" INTO mount;
                    INSERT INTO "LibraryRoots" ("Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES ('Menu', 2, mount, 'series') RETURNING "Id" INTO root;
                    INSERT INTO "WorkEditions" ("WorkId", "LanguageCode") VALUES ({show}, 'en') RETURNING "Id" INTO edition;
                    INSERT INTO "WorkVersions" ("WorkId", "WorkEditionId") VALUES ({show}, edition) RETURNING "Id" INTO version;
                    INSERT INTO "MediaAssets" ("WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES ({show}, version, {unit["1x2"]}, 1) RETURNING "Id" INTO asset;
                    INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt") VALUES (root, 'menu/e2.mkv', 1000, now(), asset, now());
                    INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "DurationMs") VALUES ({ProfileSql}, {show}, {unit["1x2"]}, 1, 500, 1000);
                END $$;
                """);

            // The card carries the five entries; the episode it stands at goes into the watched and unwatched forms.
            var html = await GetAsync(host, "/");
            foreach (var kind in new[] { "remove", "watched", "unwatched", "favorite" })
            {
                StringAssert.Contains(html, "data-card-menu=\"" + kind + "\"");
            }

            StringAssert.Contains(html, "/Details/" + show + "?handler=HideContinue");
            StringAssert.Contains(html, "name=\"unitId\" value=\"" + unit["1x2"] + "\"");
            StringAssert.Contains(html, "Remove from Continue");
            StringAssert.Contains(html, "Open details");

            // Without script the form posts and returns to the page, and the row is gone.
            using var removed = await host.SendAsync(HttpMethod.Post, "/Details/" + show + "?handler=HideContinue",
                new Dictionary<string, string> { ["__RequestVerificationToken"] = LibraryTests.Token(html), ["returnUrl"] = "/" });
            Assert.AreEqual(HttpStatusCode.Redirect, removed.StatusCode, await removed.Content.ReadAsStringAsync());
            Assert.AreEqual("/", removed.Headers.Location?.OriginalString);
            Assert.IsFalse((await GetAsync(host, "/")).Contains("data-card-menu=\"remove\"", StringComparison.Ordinal));
        }

        [TestMethod]
        public async Task Details_ShowsWatchedStateAndChangesItFromItsRows()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true);
            var (show, unit) = await CreateSeriesAsync(host);

            // Nothing watched: every episode offers to mark it; the season and the series offer their buttons.
            var html = await GetAsync(host, "/Details/" + show + "?tab=episodes&season=1");
            StringAssert.Contains(html, "handler=Progress");
            StringAssert.Contains(html, "Mark season watched");
            StringAssert.Contains(html, "Mark series watched");
            Assert.IsFalse(html.Contains("Start season over", StringComparison.Ordinal));
            Assert.IsFalse(html.Contains("state-chip--success", StringComparison.Ordinal));

            // One episode: its row shows Watched and offers the opposite and starting over; the season counts it.
            using var marked = await PostAsync(host, html, show, ProgressAction.Watched, unit["1x1"]);
            Assert.AreEqual(HttpStatusCode.Redirect, marked.StatusCode, await marked.Content.ReadAsStringAsync());
            html = await GetAsync(host, "/Details/" + show + "?tab=episodes&season=1");
            Assert.AreEqual(1, System.Text.RegularExpressions.Regex.Matches(html, "state-chip--success").Count);
            StringAssert.Contains(html, "Mark unwatched");
            StringAssert.Contains(html, "1 watched");

            // Marking the season, then unmarking the series.
            using var season = await PostAsync(host, html, show, ProgressAction.Watched, unit["season1"]);
            Assert.AreEqual(HttpStatusCode.Redirect, season.StatusCode);
            html = await GetAsync(host, "/Details/" + show + "?tab=episodes&season=1");
            Assert.AreEqual(2, System.Text.RegularExpressions.Regex.Matches(html, "state-chip--success").Count);
            StringAssert.Contains(html, "2 watched");
            using var cleared = await PostAsync(host, html, show, ProgressAction.Unwatched, null);
            Assert.AreEqual(HttpStatusCode.Redirect, cleared.StatusCode);
            Assert.AreEqual(0L, await CountAsync(host, "TRUE"));

            // Starting over opens the player at the start; an address that is not the player's own is ignored.
            using var restarted = await PostAsync(host, html, show, ProgressAction.Unwatched, unit["1x1"], "/Player/5");
            Assert.AreEqual("/Player/5", restarted.Headers.Location!.OriginalString);
            using var foreign = await PostAsync(host, html, show, ProgressAction.Unwatched, unit["1x1"], "https://other.example/Player/5");
            Assert.AreEqual("/Details/" + show, foreign.Headers.Location!.OriginalString);
            using var elsewhere = await PostAsync(host, html, show, ProgressAction.Unwatched, unit["1x1"], "/Admin/Works");
            Assert.AreEqual("/Details/" + show, elsewhere.Headers.Location!.OriginalString);

            // The season list reads the same state.
            using var seasons = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + show + "/seasons");
            var list = (await seasons.Content.ReadFromJsonAsync<BaseDataList<WorkSeasonV1>>())!;
            Assert.AreEqual(unit["season1"], list.Single(item => item.SeasonNumber == 1).Id);
            Assert.AreEqual(0, list.Single(item => item.SeasonNumber == 1).WatchedCount);
        }

        [TestMethod]
        public async Task SeveralFiles_OfAnEpisode_ThePreferredAudioLanguageIsPlayed()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (show, unit) = await CreateSeriesAsync(host);
            await AddFilesAsync(host, show, unit["1x1"]);
            var (oldest, _, german) = await AddThreeFilesAsync(host, show, unit["1x2"]);
            await AddFilesAsync(host, show, unit["1x3"]);
            var first = (long)(await host.ScalarAsync($"SELECT \"Id\" FROM \"MediaAssets\" WHERE \"WorkUnitId\" = {unit["1x1"]}"))!;
            var last = (long)(await host.ScalarAsync($"SELECT \"Id\" FROM \"MediaAssets\" WHERE \"WorkUnitId\" = {unit["1x3"]}"))!;
            await FinishAsync(host, show, unit["1x1"], 1);

            // Without a preference the oldest file stays the one.
            Assert.AreEqual((oldest, oldest, oldest, oldest), await ChosenAsync(host, show, unit["1x2"], first, last));

            // The files spell German "ger", the preference "de": the newest file has it.
            await host.Fixture.RunSqlAsync($"INSERT INTO \"ProfilePlaybackPreferences\" (\"ProfileId\", \"AudioLanguage\") SELECT {ProfileSql}, 'de'");
            Assert.AreEqual((german, german, german, german), await ChosenAsync(host, show, unit["1x2"], first, last));
        }

        [TestMethod]
        public async Task SeveralFiles_OfAnEpisode_WithoutAPreferredAudioTheContentLanguagesChoose_SoundBeforeSubtitles()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (show, unit) = await CreateSeriesAsync(host);
            await AddFilesAsync(host, show, unit["1x1"]);
            var (oldest, middle, german) = await AddThreeFilesAsync(host, show, unit["1x2"]);
            await AddFilesAsync(host, show, unit["1x3"]);
            var first = (long)(await host.ScalarAsync($"SELECT \"Id\" FROM \"MediaAssets\" WHERE \"WorkUnitId\" = {unit["1x1"]}"))!;
            var last = (long)(await host.ScalarAsync($"SELECT \"Id\" FROM \"MediaAssets\" WHERE \"WorkUnitId\" = {unit["1x3"]}"))!;
            await FinishAsync(host, show, unit["1x1"], 1);

            // A forced subtitle file does not count, the other one beside the middle (Japanese only) file does.
            await AddSubtitleFileAsync(host, show, oldest, "continue/oldest.id.forced.srt");
            await AddSubtitleFileAsync(host, show, middle, "continue/middle.id.srt");

            await SetContentLanguagesAsync(host, "de", null);
            Assert.AreEqual((german, german, german, german), await ChosenAsync(host, show, unit["1x2"], first, last), "German sound");
            await SetContentLanguagesAsync(host, "id", null);
            Assert.AreEqual((middle, middle, middle, middle), await ChosenAsync(host, show, unit["1x2"], first, last), "Indonesian subtitle file");
            await SetContentLanguagesAsync(host, "id", "de");
            Assert.AreEqual((german, german, german, german), await ChosenAsync(host, show, unit["1x2"], first, last), "sound in the second language before subtitles");

            // The preferred audio of the player comes before the content languages.
            await SetContentLanguagesAsync(host, "de", null);
            await host.Fixture.RunSqlAsync($"INSERT INTO \"ProfilePlaybackPreferences\" (\"ProfileId\", \"AudioLanguage\") SELECT {ProfileSql}, 'fr'");
            Assert.AreEqual((oldest, oldest, oldest, oldest), await ChosenAsync(host, show, unit["1x2"], first, last), "preferred audio");

            // An embedded track counts like a file beside it, a forced one does not.
            await host.Fixture.RunSqlAsync("DELETE FROM \"ProfilePlaybackPreferences\"");
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Language", "IsDefault", "IsForced")
                SELECT "Id", 8, 3, 'tha', FALSE, "MediaAssetId" = {middle} FROM "StoredFiles" WHERE "MediaAssetId" IN ({middle}, {german}) AND "RelativePath" LIKE '%.mkv'
                """);
            await SetContentLanguagesAsync(host, "th", null);
            Assert.AreEqual((german, german, german, german), await ChosenAsync(host, show, unit["1x2"], first, last), "embedded subtitles");
        }

        [TestMethod]
        public async Task NextAndPrevious_FollowTheLanguagesBeforeTheWatchedVersion_AndKeepItWhereBothHaveThem()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (show, unit) = await CreateSeriesAsync(host);

            // Episode two also exists in a German version; its file is the older one, so only the watched version puts the Japanese one first.
            await AddFilesAsync(host, show, unit["1x1"]);
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WorkVersions" ("WorkId", "WorkEditionId") SELECT "WorkId", "Id" FROM "WorkEditions" WHERE "WorkId" = {show};
                INSERT INTO "MediaAssets" ("WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId")
                SELECT {show}, max("Id"), {unit["1x2"]}, 1 FROM "WorkVersions" WHERE "WorkId" = {show};
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt")
                SELECT root."Id", 'continue/german.mkv', 1000, now(), asset."Id", now()
                FROM "LibraryRoots" AS root, "MediaAssets" AS asset WHERE root."Name" = 'Continue {show}' AND asset."WorkUnitId" = {unit["1x2"]};
                """);
            var german = (long)(await host.ScalarAsync($"SELECT \"Id\" FROM \"MediaAssets\" WHERE \"WorkUnitId\" = {unit["1x2"]}"))!;
            await AddFilesAsync(host, show, unit["1x2"], unit["1x3"]);
            var watched = (long)(await host.ScalarAsync($"SELECT max(\"Id\") FROM \"MediaAssets\" WHERE \"WorkUnitId\" = {unit["1x2"]}"))!;
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Language", "IsDefault", "IsForced")
                SELECT "Id", 0, 2, CASE WHEN "MediaAssetId" = {german} THEN 'ger' ELSE 'jpn' END, TRUE, FALSE FROM "StoredFiles";
                """);
            var first = (long)(await host.ScalarAsync($"SELECT \"Id\" FROM \"MediaAssets\" WHERE \"WorkUnitId\" = {unit["1x1"]}"))!;
            var last = (long)(await host.ScalarAsync($"SELECT \"Id\" FROM \"MediaAssets\" WHERE \"WorkUnitId\" = {unit["1x3"]}"))!;

            Assert.AreEqual((watched, watched), await AroundAsync(host, first, last), "no language set");
            await SetContentLanguagesAsync(host, "de", null);
            Assert.AreEqual((german, german), await AroundAsync(host, first, last), "German sound");
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Language", "IsDefault", "IsForced")
                SELECT "Id", 1, 2, 'ger', FALSE, FALSE FROM "StoredFiles" WHERE "MediaAssetId" = {watched};
                """);
            Assert.AreEqual((watched, watched), await AroundAsync(host, first, last), "both German");
        }

        // The next episode after one asset and the previous one before another, as the player names them.
        private static async Task<(long Next, long Previous)> AroundAsync(Host host, long assetBefore, long assetAfter)
        {
            var before = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/assets/" + assetBefore);
            var after = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/assets/" + assetAfter);
            using (before)
            using (after)
            {
                return ((await before.Content.ReadFromJsonAsync<PlaybackItemV1>())!.NextMediaAssetId!.Value,
                    (await after.Content.ReadFromJsonAsync<PlaybackItemV1>())!.PreviousMediaAssetId!.Value);
            }
        }

        private static Task SetContentLanguagesAsync(Host host, string first, string? second) => host.Fixture.RunSqlAsync(
            $"UPDATE \"Profiles\" SET \"FirstContentLanguage\" = '{first}', \"SecondContentLanguage\" = {(second is null ? "NULL" : "'" + second + "'")} WHERE \"Id\" = {ProfileSql}");

        private static Task AddSubtitleFileAsync(Host host, long show, long assetId, string path) => host.Fixture.RunSqlAsync($"""
            INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt")
            SELECT "Id", '{path}', 10, now(), {assetId}, now() FROM "LibraryRoots" WHERE "Name" = 'Continue {show}'
            """);

        // The file of an episode as the episode list, the continue row and the player's next and previous episode name it.
        private static async Task<(long Listed, long Continued, long Next, long Previous)> ChosenAsync(Host host, long show, long unitId, long assetBefore, long assetAfter)
        {
            using var listed = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + show + "/seasons/1/episodes");
            var episodes = (await listed.Content.ReadFromJsonAsync<BaseDataList<WorkEpisodeV1>>())!;
            var before = await PlayedAsync(assetBefore);
            var after = await PlayedAsync(assetAfter);
            return (episodes.Single(episode => episode.Id == unitId).MediaAssetId!.Value, (await ContinueAsync(host, show))!.MediaAssetId, before.NextMediaAssetId!.Value,
                after.PreviousMediaAssetId!.Value);

            async Task<PlaybackItemV1> PlayedAsync(long assetId)
            {
                using var played = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/assets/" + assetId);
                return (await played.Content.ReadFromJsonAsync<PlaybackItemV1>())!;
            }
        }

        // Three files of one episode, each a version of its own: Japanese and French (the oldest), Japanese, then Japanese, German and English.
        private static async Task<(long Oldest, long Middle, long German)> AddThreeFilesAsync(Host host, long show, long unitId)
        {
            await host.Fixture.RunSqlAsync($"""
                DO $$
                DECLARE root bigint; edition bigint; version bigint; asset bigint; stored bigint; languages text;
                BEGIN
                    SELECT "Id" INTO root FROM "LibraryRoots" WHERE "Name" = 'Continue {show}';
                    SELECT "Id" INTO edition FROM "WorkEditions" WHERE "WorkId" = {show};
                    FOREACH languages IN ARRAY ARRAY['jpn,fre', 'jpn', 'jpn,ger,eng'] LOOP
                        INSERT INTO "WorkVersions" ("WorkId", "WorkEditionId") VALUES ({show}, edition) RETURNING "Id" INTO version;
                        INSERT INTO "MediaAssets" ("WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES ({show}, version, {unitId}, 1) RETURNING "Id" INTO asset;
                        INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt")
                        VALUES (root, 'continue/' || languages || '.mkv', 1000, now(), asset, now()) RETURNING "Id" INTO stored;
                        INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Language", "IsDefault", "IsForced")
                        SELECT stored, track.number::integer, 2, track.code, track.number = 1, FALSE
                        FROM unnest(string_to_array(languages, ',')) WITH ORDINALITY AS track (code, number);
                    END LOOP;
                END $$;
                """);
            var ids = new long[3];
            for (var index = 0; index < ids.Length; index++)
            {
                ids[index] = (long)(await host.ScalarAsync($"SELECT \"Id\" FROM \"MediaAssets\" WHERE \"WorkUnitId\" = {unitId} ORDER BY \"Id\" OFFSET {index} LIMIT 1"))!;
            }

            return (ids[0], ids[1], ids[2]);
        }

        private static string ProfileSql => "(SELECT \"ActiveProfileId\" FROM \"AccountSessions\" WHERE \"ActiveProfileId\" IS NOT NULL ORDER BY \"CreatedAt\" DESC LIMIT 1)";

        private static async Task<long> CreateWorkAsync(Host host, MediaType type, string title)
        {
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(type, title));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            return (await created.Content.ReadFromJsonAsync<Jularr.Backend.Data.Admin.Media.V1.WorkDetailsV1>())!.Id;
        }

        // A special, season one with two aired episodes and one to come, and a second season.
        private static async Task<(long WorkId, Dictionary<string, long> Units)> CreateSeriesAsync(Host host)
        {
            var show = await CreateWorkAsync(host, MediaType.Series, "Show");
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WorkUnits" ("WorkId", "WorkUnitTypeId", "Number") VALUES ({show}, 1, 0), ({show}, 1, 1), ({show}, 1, 2);
                INSERT INTO "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "ReleasedOn")
                SELECT {show}, season."Id", 2, episode."Number", episode."ReleasedOn"
                FROM (VALUES (0, 1, current_date - 100), (1, 1, current_date - 30), (1, 2, current_date - 20), (1, 3, current_date + 20), (2, 1, current_date - 5))
                    AS episode ("Season", "Number", "ReleasedOn")
                    JOIN "WorkUnits" AS season ON season."WorkId" = {show} AND season."WorkUnitTypeId" = 1 AND season."Number" = episode."Season";
                """);
            var units = new Dictionary<string, long>();
            foreach (var season in new[] { 0, 1, 2 })
            {
                units["season" + season] = (long)(await host.ScalarAsync($"SELECT \"Id\" FROM \"WorkUnits\" WHERE \"WorkId\" = {show} AND \"WorkUnitTypeId\" = 1 AND \"Number\" = {season}"))!;
            }

            foreach (var (season, number) in new[] { (0, 1), (1, 1), (1, 2), (1, 3), (2, 1) })
            {
                units[season + "x" + number] = (long)(await host.ScalarAsync($"""
                    SELECT episode."Id" FROM "WorkUnits" AS episode JOIN "WorkUnits" AS season ON season."Id" = episode."ParentWorkUnitId"
                    WHERE episode."WorkId" = {show} AND season."Number" = {season} AND episode."Number" = {number}
                    """))!;
            }

            return (show, units);
        }

        private static async Task<ContinueItemV1?> ContinueAsync(Host host, long show)
        {
            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/continue");
            return (await response.Content.ReadFromJsonAsync<BaseDataList<ContinueItemV1>>())!.FirstOrDefault(item => item.WorkId == show);
        }

        // A finished episode of the profile, finished this many hours ago.
        private static Task FinishAsync(Host host, long show, long unitId, int hoursAgo) => host.Fixture.RunSqlAsync($"""
            INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "IsCompleted", "CompletedAt", "UpdatedAt")
            VALUES ({ProfileSql}, {show}, {unitId}, 1, 0, TRUE, now() - {hoursAgo} * interval '1 hour', now() - {hoursAgo} * interval '1 hour');
            """);

        // A playable file for each unit.
        private static Task AddFilesAsync(Host host, long show, params long[] unitIds) => host.Fixture.RunSqlAsync($"""
            DO $$
            DECLARE mount bigint; root bigint; edition bigint; version bigint; asset bigint; unit bigint;
            BEGIN
                SELECT "Id" INTO root FROM "LibraryRoots" WHERE "Name" = 'Continue {show}';
                IF root IS NULL THEN
                    INSERT INTO "StorageMounts" ("Name", "StorageProtocolTypeId", "SharePath", "IsReadOnly") VALUES ('Continue {show}', 3, 'C:\continue{show}', FALSE) RETURNING "Id" INTO mount;
                    INSERT INTO "LibraryRoots" ("Name", "MediaTypeId", "StorageMountId", "RelativePath") VALUES ('Continue {show}', 2, mount, 'series') RETURNING "Id" INTO root;
                END IF;
                SELECT "Id" INTO edition FROM "WorkEditions" WHERE "WorkId" = {show};
                IF edition IS NULL THEN INSERT INTO "WorkEditions" ("WorkId", "LanguageCode") VALUES ({show}, 'en') RETURNING "Id" INTO edition; END IF;
                SELECT "Id" INTO version FROM "WorkVersions" WHERE "WorkId" = {show};
                IF version IS NULL THEN INSERT INTO "WorkVersions" ("WorkId", "WorkEditionId") VALUES ({show}, edition) RETURNING "Id" INTO version; END IF;
                FOREACH unit IN ARRAY ARRAY[{string.Join(", ", unitIds)}]::bigint[] LOOP
                    INSERT INTO "MediaAssets" ("WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES ({show}, version, unit, 1) RETURNING "Id" INTO asset;
                    INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt") VALUES (root, 'continue/' || unit || '.mkv', 1000, now(), asset, now());
                END LOOP;
            END $$;
            """);

        private static async Task ChangeAsync(Host host, long workId, ProgressAction action, long? unitId)
        {
            using var changed = await host.SendAsync(HttpMethod.Put, "/api/v1/works/" + workId + "/progress", new UpdateWorkProgressDataV1(action, unitId));
            Assert.AreEqual(HttpStatusCode.OK, changed.StatusCode, await changed.Content.ReadAsStringAsync());
        }

        private static async Task<long> CountAsync(Host host, string where) => (long)(await host.ScalarAsync("SELECT count(*) FROM \"MediaProgress\" WHERE " + where))!;

        private static async Task<string> GetAsync(Host host, string path)
        {
            using var page = await host.SendAsync(HttpMethod.Get, path);
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            return html;
        }

        private static Task<HttpResponseMessage> PostAsync(Host host, string html, long workId, ProgressAction action, long? unitId, string? playHref = null)
        {
            var form = new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = LibraryTests.Token(html),
                ["action"] = ((byte)action).ToString(),
                ["returnUrl"] = "/Details/" + workId
            };
            if (unitId is { } unit) form["unitId"] = unit.ToString();
            if (playHref is not null) form["playHref"] = playHref;
            return host.SendAsync(HttpMethod.Post, "/Details/" + workId + "?handler=Progress", form);
        }
    }
}
