using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Admin.Provider.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.System.Media.V1;
using Jularr.Backend.Service.System.Media.V1;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Backend.Tests
{
    // A game the scan named by its file finds its IGDB entry, or hands its files to the game that holds it.
    public sealed partial class GameSaveTests
    {
        [TestMethod]
        public async Task Match_AClearHit_FillsTheDetails_KeepsFileAndSave_AndAMissIsNotAskedAgainAtOnce()
        {
            var igdb = new SearchedIgdb { ["Example Quest"] = [Entry(100, "Example Quest")] };
            await using var games = await MatchingAsync(igdb);
            var asset = await AddRomAsync(games, "Example Quest.sfc");
            var work = await games.WorkAsync(asset);
            await games.SaveAsync(asset, Memory);

            Assert.IsTrue(await MatchGamesAsync(games));

            Assert.AreEqual("100", await games.Host.ScalarAsync("SELECT \"Value\" FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'igdb' AND \"WorkId\" = " + work));
            Assert.AreEqual((short)1, await StatusAsync(games, work));
            Assert.AreEqual("Poster,Overview".Length, ((string)(await games.Host.ScalarAsync("SELECT string_agg(\"FactKey\", ',') FROM \"WorkMetadataFacts\" WHERE \"WorkId\" = " + work))!).Length);
            Assert.AreEqual((short)1991, await games.Host.ScalarAsync("SELECT \"ReleaseYear\" FROM \"Works\" WHERE \"Id\" = " + work));
            Assert.AreEqual(work, await games.WorkAsync(asset));
            CollectionAssert.AreEqual(Memory, await games.ReadSaveAsync(asset));

            // eq.sfc found nothing: it is asked again only after 30 days
            var eq = await games.WorkAsync(await games.AssetAsync("Retro/eq.sfc"));
            Assert.AreEqual((short)3, await StatusAsync(games, eq));
            var searches = igdb.Searches;
            Assert.IsFalse(await MatchGamesAsync(games));
            Assert.AreEqual(searches, igdb.Searches);
            await games.Host.Fixture.RunSqlAsync("UPDATE \"WorkIdentityMatches\" SET \"CheckedAt\" = now() - interval '31 days'");
            Assert.IsTrue(await MatchGamesAsync(games));
            Assert.AreEqual(searches + 1, igdb.Searches);
        }

        [TestMethod]
        public async Task Match_AnEntryAnotherGameHolds_GivesItTheFilesSavesAndPlayTime_AlsoForALaterFile()
        {
            var igdb = new SearchedIgdb { ["Exámple Quest"] = [Entry(100, "Example Quest")] };
            igdb.ById[100] = Entry(100, "Example Quest");
            await using var games = await MatchingAsync(igdb);
            using var imported = await games.Host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new ImportMetadataWorkDataV1(MediaType.Game, "100"));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            var holder = (await imported.Content.ReadFromJsonAsync<WorkDetailsV1>())!.Id;
            var asset = await AddRomAsync(games, "Exámple Quest.sfc");
            var named = await games.WorkAsync(asset);
            Assert.AreNotEqual(holder, named);
            await games.SaveAsync(asset, Memory);
            const string profile = "(SELECT \"ProfileId\" FROM \"GameSaves\" LIMIT 1)";
            await games.Host.Fixture.RunSqlAsync($"""
                INSERT INTO "MediaProgress" ("ProfileId", "WorkId", "ProgressPositionTypeId", "PositionMs", "IsCompleted", "CompletedAt", "UpdatedAt")
                VALUES ({profile}, {holder}, 3, 1000, FALSE, NULL, '2026-01-01Z'), ({profile}, {named}, 3, 500, TRUE, '2026-02-01Z', '2026-03-01Z');
                INSERT INTO "WatchlistEntries" ("ProfileId", "WorkId") VALUES ({profile}, {named});
                INSERT INTO "GamePlaySessions" ("ProfileId", "WorkId", "MediaAssetId", "StartedAt", "LastSeenAt", "PlayedMs") VALUES ({profile}, {named}, {asset}, now(), now(), 500);
                """);

            Assert.IsTrue(await MatchGamesAsync(games));

            Assert.AreEqual(holder, await games.WorkAsync(asset));
            Assert.AreEqual(0L, await games.Host.ScalarAsync("SELECT count(*) FROM \"Works\" WHERE \"Id\" = " + named));
            CollectionAssert.AreEqual(Memory, await games.ReadSaveAsync(asset));
            Assert.AreEqual(holder, await games.Host.ScalarAsync("SELECT \"WorkId\" FROM \"GameSaves\""));
            Assert.AreEqual(holder, await games.Host.ScalarAsync("SELECT \"WorkId\" FROM \"GamePlaySessions\""));
            Assert.AreEqual("1500:true:2026-03-01", await games.Host.ScalarAsync(
                "SELECT string_agg(concat_ws(':', \"PositionMs\", \"IsCompleted\"::text, to_char(\"UpdatedAt\" AT TIME ZONE 'UTC', 'YYYY-MM-DD')), ',') FROM \"MediaProgress\""));
            Assert.AreEqual(holder, await games.Host.ScalarAsync("SELECT \"WorkId\" FROM \"WatchlistEntries\""));
            Assert.AreEqual(19, await games.Host.ScalarAsync("""
                SELECT platform."IgdbId" FROM "MediaAssets" AS asset JOIN "GameReleases" AS release ON release."WorkVersionId" = asset."WorkVersionId"
                JOIN "GamePlatforms" AS platform ON platform."Id" = release."GamePlatformId"
                """));

            // the same title again, another release: a game of its file first, then the same game
            var europe = await AddRomAsync(games, "Exámple Quest (Europe).sfc");
            Assert.AreNotEqual(holder, await games.WorkAsync(europe));
            Assert.IsTrue(await MatchGamesAsync(games));
            Assert.AreEqual(holder, await games.WorkAsync(europe));
            Assert.AreEqual(2L, await games.Host.ScalarAsync("SELECT count(*) FROM \"MediaAssets\" WHERE \"WorkId\" = " + holder));
            CollectionAssert.AreEqual(Memory, await games.ReadSaveAsync(asset));
        }

        [TestMethod]
        public async Task Match_AGameWithSomethingTheOtherCannotTake_WaitsForAPerson()
        {
            var igdb = new SearchedIgdb { ["Exámple Quest"] = [Entry(100, "Example Quest")] };
            igdb.ById[100] = Entry(100, "Example Quest");
            await using var games = await MatchingAsync(igdb);
            using var imported = await games.Host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new ImportMetadataWorkDataV1(MediaType.Game, "100"));
            var asset = await AddRomAsync(games, "Exámple Quest.sfc");
            var named = await games.WorkAsync(asset);
            await games.Host.Fixture.RunSqlAsync($"""INSERT INTO "WorkMetadataFacts" ("WorkId", "FactKey", "Value", "IsManual") VALUES ({named}, 'Overview', 'mine', TRUE)""");

            Assert.IsTrue(await MatchGamesAsync(games));

            Assert.AreEqual(named, await games.WorkAsync(asset));
            Assert.AreEqual((short)2, await StatusAsync(games, named));
            using var resolved = await games.Host.SendAsync(HttpMethod.Post, "/api/v1/admin/games/matches/" + named, new ResolveGameMatchDataV1(100));
            Assert.AreEqual(HttpStatusCode.BadRequest, resolved.StatusCode, await resolved.Content.ReadAsStringAsync());
            Assert.AreEqual((short)2, await StatusAsync(games, named));
        }

        [TestMethod]
        public async Task Match_SeveralHits_WaitForAPerson_OnTheGamesListOnly()
        {
            var igdb = new SearchedIgdb { ["Twin Quest"] = [Entry(300, "Twin Quest"), Entry(301, "Twin Quest")], ["Other Quest"] = [Entry(400, "Other Quest"), Entry(401, "Other Quest")] };
            igdb.ById[301] = Entry(301, "Twin Quest");
            await using var games = await MatchingAsync(igdb);
            var work = await games.WorkAsync(await AddRomAsync(games, "Twin Quest.sfc"));
            var other = await games.WorkAsync(await AddRomAsync(games, "Other Quest.sfc"));

            Assert.IsTrue(await MatchGamesAsync(games));

            var waiting = await WaitingAsync(games);
            CollectionAssert.AreEqual(new[] { work, other }, waiting.Select(match => match.WorkId).ToArray());
            Assert.AreEqual("Twin Quest.sfc", waiting[0].FileName);
            Assert.AreEqual("Super Nintendo Entertainment System", waiting[0].System);
            CollectionAssert.AreEqual(new[] { 300, 301 }, waiting[0].CandidateIds);
            CollectionAssert.AreEqual(new[] { "1991", "1991" }, waiting[0].CandidateYears);
            StringAssert.StartsWith(waiting[0].CandidateImages[0], "/");
            using var anime = await games.Host.SendAsync(HttpMethod.Get, "/api/v1/admin/works/matches");
            Assert.AreEqual(HttpStatusCode.OK, anime.StatusCode, await anime.Content.ReadAsStringAsync());
            Assert.AreEqual(0, (await anime.Content.ReadFromJsonAsync<PageResult<IdentityReviewV1>>())!.Items.Count);

            using var chosen = await games.Host.SendAsync(HttpMethod.Post, "/api/v1/admin/games/matches/" + work, new ResolveGameMatchDataV1(301));
            Assert.AreEqual(HttpStatusCode.OK, chosen.StatusCode, await chosen.Content.ReadAsStringAsync());
            using var none = await games.Host.SendAsync(HttpMethod.Post, "/api/v1/admin/games/matches/" + other, new ResolveGameMatchDataV1(null, true));
            Assert.AreEqual(HttpStatusCode.OK, none.StatusCode, await none.Content.ReadAsStringAsync());

            Assert.AreEqual("301", await games.Host.ScalarAsync("SELECT \"Value\" FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'igdb' AND \"WorkId\" = " + work));
            Assert.AreEqual((short)1, await StatusAsync(games, work));
            Assert.AreEqual((short)4, await StatusAsync(games, other));
            Assert.AreEqual(0, (await WaitingAsync(games)).Length);
            using var again = await games.Host.SendAsync(HttpMethod.Post, "/api/v1/admin/games/matches/" + other, new ResolveGameMatchDataV1(400));
            Assert.AreEqual(HttpStatusCode.NotFound, again.StatusCode, await again.Content.ReadAsStringAsync());
            var searches = igdb.Searches;
            Assert.IsFalse(await MatchGamesAsync(games));
            Assert.AreEqual(searches, igdb.Searches);
        }

        [TestMethod]
        public async Task Match_WithoutIgdb_MarksNothing()
        {
            await using var games = await Games.StartAsync(new SearchedIgdb());

            Assert.IsFalse(await MatchGamesAsync(games));

            Assert.AreEqual(0L, await games.Host.ScalarAsync("SELECT count(*) FROM \"WorkIdentityMatches\""));
        }

        private static string Entry(int id, string name) =>
            "{\"id\":" + id + ",\"name\":\"" + name + "\",\"first_release_date\":678000000,\"summary\":\"A test adventure.\",\"cover\":{\"image_id\":\"co1abc\"},"
            + "\"platforms\":[{\"id\":19,\"name\":\"Super Nintendo Entertainment System\",\"abbreviation\":\"SNES\"}]}";

        private static async Task<Games> MatchingAsync(SearchedIgdb igdb)
        {
            var games = await Games.StartAsync(igdb);
            var provider = (long)(await games.Host.ScalarAsync("SELECT \"Id\" FROM \"Providers\" WHERE \"Key\" = 'igdb'"))!;
            using var saved = await games.Host.SendAsync(HttpMethod.Put, "/api/v1/admin/providers/" + provider + "/secret", new SaveProviderSecretDataV1("match-secret", "match-client"));
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            return games;
        }

        private static async Task<long> AddRomAsync(Games games, string fileName)
        {
            File.WriteAllBytes(games.PathOf(fileName), Encoding.UTF8.GetBytes("cartridge of " + fileName));
            await games.ScanAsync();
            return await games.AssetAsync("Retro/" + fileName);
        }

        private static async Task<bool> MatchGamesAsync(Games games)
        {
            await using var scope = games.Host.Services.CreateAsyncScope();
            return (await scope.ServiceProvider.GetRequiredService<MatchGamesV1>().ExecuteAsync<UpdateResult>(new MediaMatchParametersV1(), default)).Success;
        }

        private static async Task<object?> StatusAsync(Games games, long work) =>
            await games.Host.ScalarAsync("SELECT \"IdentityMatchStatusTypeId\" FROM \"WorkIdentityMatches\" WHERE \"Namespace\" = 'igdb' AND \"WorkId\" = " + work);

        private static async Task<GameMatchV1[]> WaitingAsync(Games games)
        {
            using var response = await games.Host.SendAsync(HttpMethod.Get, "/api/v1/admin/games/matches");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return [.. (await response.Content.ReadFromJsonAsync<PageResult<GameMatchV1>>())!.Items];
        }

        // Twitch and IGDB: a search names the entries given for its text, a read the entry of its id.
        private sealed class SearchedIgdb : HttpMessageHandler
        {
            private readonly Dictionary<string, string[]> _found = new(StringComparer.Ordinal);

            public Dictionary<int, string> ById { get; } = [];
            public int Searches { get; private set; }

            public string[] this[string query]
            {
                set => _found[query] = value;
            }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                if (request.RequestUri!.Host == "id.twitch.tv")
                {
                    return Json("""{"access_token":"match-token","expires_in":5000000,"token_type":"bearer"}""");
                }

                var body = await request.Content!.ReadAsStringAsync(cancellationToken);
                if (Regex.Match(body, "^search \"([^\"]*)\"") is { Success: true } search)
                {
                    Searches++;
                    return Json("[" + string.Join(',', _found.GetValueOrDefault(search.Groups[1].Value, [])) + "]");
                }

                var id = int.Parse(Regex.Match(body, @"where id = (\d+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                var known = ById.GetValueOrDefault(id) ?? _found.Values.SelectMany(entries => entries).FirstOrDefault(entry => entry.StartsWith("{\"id\":" + id + ",", StringComparison.Ordinal));
                return Json("[" + known + "]");
            }

            private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }
}
