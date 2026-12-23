using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Logic.Media;
using Jularr.Integrations.Data.Common;
using Library = Jularr.Backend.Tests.AudiobookScanTests.Library;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class AudiobookAdminTests
    {
        private const string Place = """SELECT string_agg(place."WorkId" || ' ' || place."PositionMs", ',') FROM "ListeningProgress" AS place""";

        [TestMethod]
        public async Task List_NamesEveryRecording_WithItsPartsAndTheMissingNumber()
        {
            using var library = await Library.CreateAsync((10, "Night Train", null));
            var second = library.Tagged("Night Train/2.mp3", "Night Train", narrators: "Anna");
            library.Tagged("Night Train/1.mp3", "Night Train", narrators: "Anna");
            library.Tagged("Night Train/3.mp3", "Night Train", narrators: "Anna");
            await library.ScanAsync();
            File.Delete(second);
            await library.ScanAsync();

            using var response = await library.Host.SendAsync(HttpMethod.Get, "/api/v1/admin/works/10/audiobooks");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            var recording = (await response.Content.ReadFromJsonAsync<AdminAudiobookV1Dto[]>())!.Single();
            Assert.AreEqual("Anna", recording.Narrators.Single().Name);
            Assert.AreEqual("1,3", string.Join(',', recording.Parts.Select(part => part.Number)));
            Assert.AreEqual("2", string.Join(',', recording.MissingPartNumbers));
            Assert.IsTrue(recording.SizeBytes > 0);

            using var unknown = await library.Host.SendAsync(HttpMethod.Get, "/api/v1/admin/works/99/audiobooks");
            Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);
        }

        [TestMethod]
        public async Task Correction_MovesAllPartsAndThePlace_AndSurvivesAScanAndAMetadataRefresh()
        {
            using var library = await Library.CreateAsync((10, "Night Train", null), (11, "Saga", null));
            library.Tagged("Night Train/1.mp3", "Night Train", narrators: "Anna");
            await library.ScanAsync();
            await library.ListenAsync(4000, 1);
            var asset = await library.Host.ScalarAsync("""SELECT "Id" FROM "MediaAssets" """);

            using var response = await library.Host.SendAsync(HttpMethod.Put, "/api/v1/admin/audiobooks/" + asset,
                new UpdateAdminAudiobookDataV1(11, 2, EditionFormat.AudioPlay, new([new AdminAudiobookNarratorDataV1("Bo", "Kai")]), "en"));
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            Assert.AreEqual("Night Train/1.mp3=11/5/-/2/1", await library.PlacesAsync());
            Assert.AreEqual("11 4000", await library.TextAsync(Place));

            // A new part makes the scan read the folder again: the tags still say book 10, read by Anna.
            library.Tagged("Night Train/2.mp3", "Night Train", narrators: "Anna");
            await library.ScanAsync();
            await library.InTransactionAsync(async ctx =>
            {
                var rows = WorkPeopleLogic.Rows([new ProviderPerson("p1", "Catalog Voice", "Narrator")], editionLanguage: "en", editionFormat: EditionFormat.AudioPlay);
                await ctx.SaveWorkPeopleAsync(WorkPeopleLogic.Data(11, "tmdb", rows), default);
                return 0;
            });

            Assert.AreEqual("Night Train/1.mp3=11/5/-/2/1;Night Train/2.mp3=11/5/-/2/2", await library.PlacesAsync());
            Assert.AreEqual("Bo=Kai en", await library.TextAsync("""
                SELECT string_agg(person."Name" || '=' || credit."Credit" || ' ' || edition."LanguageCode", ',')
                FROM "WorkPeople" AS credit JOIN "People" AS person ON person."Id" = credit."PersonId" JOIN "WorkEditions" AS edition ON edition."Id" = credit."WorkEditionId"
                """));
            Assert.AreEqual("11 4000", await library.TextAsync(Place));

            // Another kind of work and an unknown recording are refused.
            await library.Host.Fixture.RunSqlAsync("""INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (12, 1, 'Film')""");
            var current = await library.Host.ScalarAsync("""SELECT "Id" FROM "MediaAssets" """);
            var film = new UpdateAdminAudiobookDataV1(12, null, EditionFormat.Audiobook, new([]), null);
            using var refused = await library.Host.SendAsync(HttpMethod.Put, "/api/v1/admin/audiobooks/" + current, film);
            Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode, await refused.Content.ReadAsStringAsync());
            using var unknown = await library.Host.SendAsync(HttpMethod.Put, "/api/v1/admin/audiobooks/999999", film);
            Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);
        }

        private sealed record AdminAudiobookV1Dto(IReadOnlyList<NarratorDto> Narrators, IReadOnlyList<PartDto> Parts, IReadOnlyList<int> MissingPartNumbers, long SizeBytes);
        private sealed record NarratorDto(string Name);
        private sealed record PartDto(int Number);
    }
}
