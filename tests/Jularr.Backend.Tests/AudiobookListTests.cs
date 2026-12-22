using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Listening.V1;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;
using Api = Jularr.Backend.Tests.AudiobookApiTests;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;
using System.Net;
using System.Net.Http.Json;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class AudiobookListTests
    {
        [TestMethod]
        public async Task Overview_FiltersAndOrdersAudiobooks_AndGroupsNarratorsAndSeries()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await Api.CreateAsync(storage);
            var first = await Api.SaveAsync(host, storage, "de", 1, [new("Anna", "Kai")], [("a.mp3", 100_000)]);
            var second = await Api.SaveAsync(host, storage, "de", 2, [new("Anna", "Kai")], [("b.mp3", 100_000), ("c.mp3", 100_000)]);
            var english = await Api.SaveAsync(host, storage, "en", null, [new("Ben", null)], [("d.mp3", 100_000)]);
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "People" ("Id", "Name") VALUES (500, 'Example Author');
                INSERT INTO "WorkPeople" ("WorkId", "PersonId", "PersonRoleId", "Position") VALUES (10, 500, 7, 1);
                INSERT INTO "Franchises" ("Id", "Name") OVERRIDING SYSTEM VALUE VALUES (600, 'Example Series');
                UPDATE "Works" SET "FranchiseId" = 600, "FranchisePosition" = 3 WHERE "Id" = 10;
                UPDATE "MediaAssets" SET "CreatedAt" = now() - make_interval(days => CASE "Id" WHEN {first} THEN 1 WHEN {second} THEN 2 ELSE 3 END);
                """);
            await Api.ListenAsync(host, english, 1, 5_000);
            await Api.ListenAsync(host, second, 1, 6_000);

            var list = (await ReadAsync<PageResult<AudiobookListItemV1>>(host, "")).Items;
            CollectionAssert.AreEqual(new[] { first, second, english }, list.Select(item => item.MediaAssetId).ToArray());
            var item = list[0];
            Assert.AreEqual((10L, "Example Book", 1m, "Example Author", "Anna", "Kai", "de"),
                (item.WorkId, item.Title, item.VolumeNumber!.Value, item.Authors.Single(), item.Narrators.Single().Name, item.Narrators.Single().Figure, item.LanguageCode));
            Assert.AreEqual((EditionFormat.Audiobook, 600L, "Example Series", 3m, 100_000L, (long?)null, false),
                (item.Kind, item.SeriesId!.Value, item.SeriesName, item.SeriesPosition!.Value, item.TotalDurationMs!.Value, item.PositionMs, item.IsCompleted));
            StringAssert.StartsWith(item.CoverUrl, $"/api/v1/audiobooks/{first}/cover?v=");

            async Task ExpectAsync(string query, params long[] expected) =>
                CollectionAssert.AreEqual(expected, (await ReadAsync<PageResult<AudiobookListItemV1>>(host, "?" + query)).Items.Select(entry => entry.MediaAssetId).ToArray(), query);

            var anna = (await ReadAsync<PageResult<AudiobookGroupV1>>(host, "/narrators")).Items;
            Assert.AreEqual("Anna 2, Ben 1", string.Join(", ", anna.Select(group => group.Name + " " + group.Number)));
            Assert.AreEqual(list[1].CoverUrl, anna[0].CoverUrl);
            var series = (await ReadAsync<PageResult<AudiobookGroupV1>>(host, "/series")).Items.Single();
            Assert.AreEqual((600L, "Example Series", 3, list[2].CoverUrl), (series.Id, series.Name, series.Number, series.CoverUrl));

            await ExpectAsync("narratorId=" + anna[0].Id, first, second);
            await ExpectAsync("seriesId=600&language=en", english);
            await ExpectAsync("seriesId=601");
            await ExpectAsync("query=ben", english);
            await ExpectAsync("query=example%20auth", first, second, english);
            await ExpectAsync("query=%25");
            await ExpectAsync("kind=AudioPlay");
            await ExpectAsync("state=New", first);
            await ExpectAsync("state=Started", second, english);
            await ExpectAsync("sort=LastHeard", second, english, first);
            await ExpectAsync("sort=Title&page=2&pageSize=1", first);

            // Heard to the end it is finished; with a new part it is started again.
            using var heard = await host.SendAsync(HttpMethod.Put, $"/api/v1/audiobooks/{second}/progress", new UpdateAudiobookProgressDataV1(true));
            Assert.AreEqual(HttpStatusCode.OK, heard.StatusCode);
            await ExpectAsync("state=Finished", second);
            await Api.SaveAsync(host, storage, "de", 2, [new("Anna", "Kai")], [("b.mp3", 100_000), ("c.mp3", 100_000), ("e.mp3", 100_000)]);
            await ExpectAsync("state=Finished");
            await ExpectAsync("state=Started", second, english);

            // What the library does not show is nowhere.
            await host.Fixture.RunSqlAsync("""INSERT INTO "ProfileMediaRules" ("ProfileId", "MediaTypeId", "IsBlocked") SELECT "Id", 3, TRUE FROM "Profiles" """);
            await ExpectAsync("");
            Assert.AreEqual(0, (await ReadAsync<PageResult<AudiobookGroupV1>>(host, "/narrators")).Items.Count);
            Assert.AreEqual(0, (await ReadAsync<PageResult<AudiobookGroupV1>>(host, "/series")).Items.Count);
        }

        private static async Task<T> ReadAsync<T>(Host host, string path)
        {
            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/audiobooks" + path);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<T>())!;
        }
    }
}
