using System.Net;
using System.Text;
using Jularr.Integrations.Logic.Fanart;
using Jularr.Integrations.Logic.Media;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class FanartClientTests
    {
        private const string Artist = "aaaaaaaa-1111-2222-3333-444444444444";

        [TestMethod]
        public async Task ArtistPicture_IsTheMostLikedWithoutALanguage_AndTheKeyStaysOutOfTheAddress()
        {
            var fanart = new Answer(HttpStatusCode.OK, """
                {"artistthumb":[
                    {"url":"https://assets.fanart.tv/fanart/english.jpg","lang":"en","likes":"9"},
                    {"url":"https://assets.fanart.tv/fanart/plain.jpg","lang":"","likes":"2"},
                    {"url":"https://assets.fanart.tv/fanart/liked.jpg","lang":"00","likes":"5"},
                    {"url":"https://pictures.example.com/foreign.jpg","lang":"","likes":"99"},
                    {"url":"http://assets.fanart.tv/fanart/open.jpg","lang":"","likes":"99"}]}
                """);

            var picture = await ReadAsync(fanart);

            Assert.AreEqual(new FanartPicture("https://assets.fanart.tv/fanart/liked.jpg", $"https://fanart.tv/artist/{Artist}/"), picture);
            Assert.AreEqual($"https://webservice.example.com/v3.2/music/{Artist}", fanart.Address!.AbsoluteUri);
            Assert.AreEqual("test-key", fanart.Key);
            Assert.IsTrue(CoverClient.IsProviderAddress(picture!.Url));
        }

        [TestMethod]
        [DataRow(HttpStatusCode.NotFound, "")]
        [DataRow(HttpStatusCode.OK, "{}")]
        [DataRow(HttpStatusCode.OK, """{"artistthumb":[{"url":"https://pictures.example.com/foreign.jpg"}]}""")]
        public async Task ArtistWithoutAUsablePicture_HasNone(HttpStatusCode status, string body) => Assert.IsNull(await ReadAsync(new Answer(status, body)));

        [TestMethod]
        [DataRow(HttpStatusCode.Unauthorized, "", true)]
        [DataRow(HttpStatusCode.Forbidden, "", true)]
        [DataRow(HttpStatusCode.TooManyRequests, "", false)]
        [DataRow(HttpStatusCode.InternalServerError, "", false)]
        [DataRow(HttpStatusCode.OK, "<html>", false)]
        public async Task RefusedKeyAndOutage_AreDifferentFailures(HttpStatusCode status, string body, bool isKeyRefused)
        {
            var failure = await Assert.ThrowsExactlyAsync<FanartException>(() => ReadAsync(new Answer(status, body)));
            Assert.AreEqual(isKeyRefused ? FanartFailure.KeyRefused : FanartFailure.Unavailable, failure.Failure);
        }

        private static async Task<FanartPicture?> ReadAsync(Answer answer)
        {
            using var http = new HttpClient(answer) { BaseAddress = new Uri("https://webservice.example.com/v3.2/") };
            return await new FanartClient(http).ReadArtistPictureAsync("test-key", Artist, CancellationToken.None);
        }

        private sealed class Answer(HttpStatusCode status, string body) : HttpMessageHandler
        {
            public Uri? Address { get; private set; }
            public string? Key { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Address = request.RequestUri;
                Key = request.Headers.GetValues("api-key").Single();
                return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
            }
        }
    }
}
