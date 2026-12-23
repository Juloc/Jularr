using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Common;
using Library = Jularr.Backend.Tests.AudiobookScanTests.Library;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class AudiobookAdminTests
    {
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

        private sealed record AdminAudiobookV1Dto(IReadOnlyList<NarratorDto> Narrators, IReadOnlyList<PartDto> Parts, IReadOnlyList<int> MissingPartNumbers, long SizeBytes);
        private sealed record NarratorDto(string Name);
        private sealed record PartDto(int Number);
    }
}
