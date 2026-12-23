using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.User.Game.V1;

namespace Jularr.Backend.Tests
{
    // The play sessions of a profile and the games it played last.
    public sealed partial class GameSaveTests
    {
        [TestMethod]
        public async Task Sessions_OneASitting_ANewOneAfterThePause_AndTheySumToThePlayTime()
        {
            await using var games = await Games.StartAsync();
            var (asset, work, gba, _) = await ThreeVersionsAsync(games);

            // reports at the same moment begin one session and lose no second
            await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => PlayAsync(games, asset, 10)));
            Assert.AreEqual("1:80000:80000", await TotalsAsync(games, work));

            // 14 minutes after the last report the sitting goes on, 16 minutes after it a new one begins where the reported time began
            await PauseAsync(games, 14);
            await PlayAsync(games, asset, 20);
            Assert.AreEqual("1:100000:100000", await TotalsAsync(games, work));
            await PauseAsync(games, 16);
            await PlayAsync(games, asset, 30);
            Assert.AreEqual("2:130000:130000", await TotalsAsync(games, work));
            Assert.AreEqual(true, await games.Host.ScalarAsync(
                "SELECT \"LastSeenAt\" - \"StartedAt\" = interval '30 seconds' FROM \"GamePlaySessions\" ORDER BY \"Id\" DESC LIMIT 1"));

            // another file of the game is a sitting of its own
            await PlayAsync(games, gba, 40);
            Assert.AreEqual("3:170000:170000", await TotalsAsync(games, work));

            var sessions = await SessionsAsync(games, work, "?pageSize=2");
            CollectionAssert.AreEqual(new long[] { 40000, 30000 }, sessions.Select(session => session.PlayedMs).ToArray());
            CollectionAssert.AreEqual(new[] { "Game Boy Advance", "Super Nintendo" }, sessions.Select(session => session.System).ToArray());
            CollectionAssert.AreEqual(new long[] { 100000 }, (await SessionsAsync(games, work, "?pageSize=2&page=2")).Select(session => session.PlayedMs).ToArray());
        }

        [TestMethod]
        public async Task Recent_GoesOnWithTheLastFile_ElseTheNewestSave_ElseTheFirstOne()
        {
            await using var games = await Games.StartAsync();
            var (asset, work, gba, disc) = await ThreeVersionsAsync(games);
            // the third file is played by the browser too
            await games.Host.Fixture.RunSqlAsync($"UPDATE \"GameReleases\" SET \"GamePlatformId\" = (SELECT \"Id\" FROM \"GamePlatforms\" WHERE \"IgdbId\" = 19) WHERE \"WorkVersionId\" = (SELECT \"WorkVersionId\" FROM \"MediaAssets\" WHERE \"Id\" = {disc})");

            // played before sessions were kept: the play time alone lists the game, at its first file
            await PlayAsync(games, asset, 90);
            await games.Host.Fixture.RunSqlAsync("DELETE FROM \"GamePlaySessions\"");
            var game = (await RecentAsync(games)).Single();
            Assert.IsTrue(game is { PlayedMs: 90000, IsFinished: false, StateEntryId: null, HasStatePicture: null });
            Assert.AreEqual(asset, game.MediaAssetId);
            Assert.AreEqual(work, game.WorkId);

            // the last session's file counts more than a newer save of another one
            await PlayAsync(games, gba, 30);
            await games.SaveAsync(disc, Memory);
            using (var state = await games.Host.SendAsync(HttpMethod.Put, "/api/v1/games/assets/" + disc + "/saves/State", new UpdateGameSaveDataV1(Memory)))
            {
                Assert.AreEqual(HttpStatusCode.OK, state.StatusCode, await state.Content.ReadAsStringAsync());
            }

            game = (await RecentAsync(games)).Single();
            Assert.AreEqual((gba, "Game Boy Advance", 120000L), (game.MediaAssetId, game.System, game.PlayedMs));
            Assert.IsNull(game.StateEntryId);

            // the last file is gone: the one with the newest save, with its newest state
            await games.Host.Fixture.RunSqlAsync("UPDATE \"StoredFiles\" SET \"MissingSince\" = now() WHERE \"MediaAssetId\" = " + gba);
            game = (await RecentAsync(games)).Single();
            Assert.AreEqual(disc, game.MediaAssetId);
            Assert.AreEqual(await games.Host.ScalarAsync("SELECT \"Id\" FROM \"GameSaveEntries\" WHERE \"GameSaveTypeId\" = 2"), game.StateEntryId);
            Assert.AreEqual(false, game.HasStatePicture);

            // without a save the first file
            await games.Host.Fixture.RunSqlAsync("DELETE FROM \"GameSaves\"");
            Assert.AreEqual(asset, (await RecentAsync(games)).Single().MediaAssetId);

            // no file of the game is left that the browser plays: it is not listed
            await games.Host.Fixture.RunSqlAsync($"UPDATE \"StoredFiles\" SET \"MissingSince\" = now() WHERE \"MediaAssetId\" IN ({asset}, {disc})");
            Assert.AreEqual(0, (await RecentAsync(games)).Length);
        }

        [TestMethod]
        public async Task Recent_Unfinished_LeavesOutFinishedAndHiddenOnes_AndOthersSeeNothing()
        {
            await using var games = await Games.StartAsync();
            var (asset, work, _, _) = await ThreeVersionsAsync(games);
            await PlayAsync(games, asset, 30);

            await games.Host.Fixture.RunSqlAsync("UPDATE \"MediaProgress\" SET \"IsCompleted\" = TRUE, \"CompletedAt\" = now()");
            Assert.AreEqual(0, (await RecentAsync(games, "?unfinished=true")).Length);
            Assert.IsTrue((await RecentAsync(games)).Single().IsFinished);

            await games.Host.Fixture.RunSqlAsync("UPDATE \"MediaProgress\" SET \"IsCompleted\" = FALSE, \"CompletedAt\" = NULL, \"ContinueHiddenAt\" = now()");
            Assert.AreEqual(0, (await RecentAsync(games, "?unfinished=true")).Length);
            Assert.AreEqual(1, (await RecentAsync(games)).Length);
            await PlayAsync(games, asset, 30);
            Assert.AreEqual(1, (await RecentAsync(games, "?unfinished=true")).Length);

            using var tooMany = await games.Host.SendAsync(HttpMethod.Get, "/api/v1/games/recent?limit=51");
            Assert.AreEqual(HttpStatusCode.BadRequest, tooMany.StatusCode);

            // a category the profile hides leaves its lists, a blocked one is not opened at all
            await games.Host.Fixture.RunSqlAsync("INSERT INTO \"ProfileMediaRules\" (\"ProfileId\", \"MediaTypeId\", \"IsHidden\") SELECT \"Id\", 7, TRUE FROM \"Profiles\"");
            Assert.AreEqual(0, (await RecentAsync(games)).Length);
            await games.Host.Fixture.RunSqlAsync("UPDATE \"ProfileMediaRules\" SET \"IsHidden\" = FALSE, \"IsBlocked\" = TRUE");
            Assert.AreEqual(0, (await RecentAsync(games)).Length);
            Assert.AreEqual(0, (await SessionsAsync(games, work)).Length);
            await games.Host.Fixture.RunSqlAsync("DELETE FROM \"ProfileMediaRules\"");
            Assert.AreEqual(1, (await SessionsAsync(games, work)).Length);

            // another profile's play time and sessions are not the person's
            const string other = "(SELECT profile.\"Id\" FROM \"Profiles\" AS profile WHERE profile.\"Id\" <> @Old ORDER BY profile.\"Id\" LIMIT 1)";
            await games.Host.Fixture.RunSqlAsync("UPDATE \"GamePlaySessions\" SET \"ProfileId\" = " + other.Replace("@Old", "\"GamePlaySessions\".\"ProfileId\""));
            await games.Host.Fixture.RunSqlAsync("UPDATE \"MediaProgress\" SET \"ProfileId\" = " + other.Replace("@Old", "\"MediaProgress\".\"ProfileId\""));
            Assert.AreEqual(0, (await RecentAsync(games)).Length);
            Assert.AreEqual(0, (await SessionsAsync(games, work)).Length);
        }

        private static async Task PlayAsync(Games games, long asset, int seconds)
        {
            using var played = await games.Host.SendAsync(HttpMethod.Post, "/api/v1/games/assets/" + asset + "/play-time", new RecordGamePlayDataV1(seconds));
            Assert.AreEqual(HttpStatusCode.OK, played.StatusCode, await played.Content.ReadAsStringAsync());
        }

        private static Task PauseAsync(Games games, int minutes) => games.Host.Fixture.RunSqlAsync(
            $"UPDATE \"GamePlaySessions\" SET \"StartedAt\" = \"StartedAt\" - interval '{minutes} minutes', \"LastSeenAt\" = \"LastSeenAt\" - interval '{minutes} minutes'");

        // Sessions of the game, their sum and the play time of its progress.
        private static async Task<string> TotalsAsync(Games games, long work) => (string)(await games.Host.ScalarAsync(
            $"SELECT count(*) || ':' || sum(\"PlayedMs\") || ':' || (SELECT sum(\"PositionMs\") FROM \"MediaProgress\" WHERE \"WorkId\" = {work}) FROM \"GamePlaySessions\" WHERE \"WorkId\" = {work}"))!;

        private static async Task<RecentGameV1[]> RecentAsync(Games games, string query = "")
        {
            using var response = await games.Host.SendAsync(HttpMethod.Get, "/api/v1/games/recent" + query);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return [.. (await response.Content.ReadFromJsonAsync<BaseDataList<RecentGameV1>>())!];
        }

        private static async Task<GameSessionV1[]> SessionsAsync(Games games, long work, string query = "")
        {
            using var response = await games.Host.SendAsync(HttpMethod.Get, "/api/v1/games/works/" + work + "/sessions" + query);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return [.. (await response.Content.ReadFromJsonAsync<PageResult<GameSessionV1>>())!.Items];
        }
    }
}
