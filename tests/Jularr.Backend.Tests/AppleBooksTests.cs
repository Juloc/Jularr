using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Jularr.Backend.Logic.Media;
using Jularr.Integrations.Data.Apple;
using Jularr.Integrations.Logic.Apple;
using Jularr.Integrations.Logic.Common;
using Jularr.Integrations.Logic.Dnb;

namespace Jularr.Backend.Tests
{
    // The client of Apple's search and which of its results are an author's titles. Apple is a fake, the titles are made up.
    [TestClass]
    public sealed class AppleBooksTests
    {
        [TestMethod]
        public async Task Author_IsAskedInBothStores_ForNamesDatesAndDescriptionsOnly()
        {
            var apple = new FakeApple();
            apple.Add("Der Turm", "2026-10-21", "Jörg Muster", FakeApple.German);
            apple.Add("The Tower", "2026-11-02", "Jörg Muster", FakeApple.English, store: "US");

            var read = await apple.Client().ReadAuthorAsync("Jörg Muster", default);

            Assert.AreEqual(AppleBooksClient.Address + "search?term=J%C3%B6rg%20Muster&media=audiobook&attribute=authorTerm&limit=200&country=DE", apple.Addresses[0]);
            StringAssert.EndsWith(apple.Addresses[1], "&country=US");
            Assert.AreEqual((2, false), (read.Audiobooks.Count, read.IsTruncated));
            Assert.AreEqual(("Der Turm", "Jörg Muster", "2026-10-21T07:00:00Z", FakeApple.German),
                (read.Audiobooks[0].CollectionName, read.Audiobooks[0].ArtistName, read.Audiobooks[0].ReleaseDate, read.Audiobooks[0].Description));
            Assert.AreEqual(TimeSpan.FromSeconds(4), AppleBooksClient.DefaultSpacing);

            for (var i = 0; i < 200; i++) apple.Add("Band " + i, "2001-01-01", "Jörg Muster", FakeApple.German);
            Assert.IsTrue((await apple.Client().ReadAuthorAsync("Jörg Muster", default)).IsTruncated);
        }

        [TestMethod]
        public async Task Requests_AreSpaced()
        {
            var apple = new FakeApple();
            var watch = Stopwatch.StartNew();

            await apple.Client(spacing: TimeSpan.FromMilliseconds(300)).ReadAuthorAsync("Jörg Muster", default);

            Assert.IsTrue(watch.ElapsedMilliseconds >= 280, watch.ElapsedMilliseconds.ToString());
        }

        [TestMethod]
        public async Task Failures_AreUnavailableOrInvalid_AndOnlyApplesOwnAddressIsAsked()
        {
            static async Task<AppleBooksFailure> FailAsync(FakeApple apple, Uri? address = null) =>
                (await Assert.ThrowsExactlyAsync<AppleBooksException>(() => apple.Client(address).ReadAuthorAsync("Jörg Muster", default))).Failure;

            foreach (var status in new[] { HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests, HttpStatusCode.BadGateway, HttpStatusCode.Redirect })
            {
                Assert.AreEqual(AppleBooksFailure.Unavailable, await FailAsync(new FakeApple { Status = status }), status.ToString());
            }

            Assert.AreEqual(AppleBooksFailure.Unavailable, await FailAsync(new FakeApple { Failure = new TaskCanceledException() }));
            Assert.AreEqual(AppleBooksFailure.InvalidResponse, await FailAsync(new FakeApple { Status = HttpStatusCode.BadRequest }));
            Assert.AreEqual(AppleBooksFailure.InvalidResponse, await FailAsync(new FakeApple { Answer = "{" }));
            Assert.AreEqual(AppleBooksFailure.InvalidResponse, await FailAsync(new FakeApple { Answer = "{}" }));
            Assert.AreEqual(AppleBooksFailure.InvalidResponse, await FailAsync(new FakeApple { Answer = new string(' ', 9 * 1024 * 1024) }));
            var elsewhere = new FakeApple();
            Assert.AreEqual(AppleBooksFailure.Unavailable, await FailAsync(elsewhere, new Uri("http://itunes.apple.com/")));
            Assert.AreEqual(AppleBooksFailure.Unavailable, await FailAsync(elsewhere, new Uri("https://example.com/")));
            Assert.AreEqual(0, elsewhere.Addresses.Count);
        }

        private static AppleAudiobook Result(string title, string artist = "Jörg Muster", string? description = FakeApple.German, string? date = "2026-10-21T07:00:00Z") =>
            new(1, title, artist, date, description);

        [TestMethod]
        public void OnlyTheAuthorsOwnResultsCount_ByNameCaseAndAccentsAside()
        {
            var titles = AppleAudiobooks.Titles(
                [
                    Result("Allein", "JORG  MUSTER"),
                    Result("Zu zweit", "Eva Beispiel & Jörg Muster"),
                    Result("Zu dritt", "Eva Beispiel, Jörg Muster, Max Probe"),
                    Result("Jörg Muster - Ein Leben", "Eva Beispiel"),
                    Result("Namensvetter", "Jörg Mustermann")
                ], "Jörg Muster");

            Assert.AreEqual("Allein,Zu dritt,Zu zweit", string.Join(",", titles.Select(title => title.Title).Order(StringComparer.Ordinal)));
        }

        [TestMethod]
        public void Language_IsGermanOrEnglishByTheDescription_AnythingElseIsLeftOut()
        {
            var titles = AppleAudiobooks.Titles(
                [
                    Result("Deutsch", description: "<b>Der Mann</b> und die Frau sind nicht mit dem Zug zu der Stadt gefahren.<br />Das ist ein R&#228;tsel."),
                    Result("English", description: FakeApple.English),
                    Result("Francais", description: "Le livre et la maison des amis est dans une ville que les gens ne voient pas."),
                    Result("Unklar", description: "Thriller."),
                    Result("Ohne", description: null)
                ], "Jörg Muster");

            Assert.AreEqual("Deutsch|de,English|en", string.Join(",", titles.Select(title => title.Title + "|" + title.Language).Order(StringComparer.Ordinal)));
        }

        [TestMethod]
        public void Titles_AreCleanedLikeTheDnbs_APlayItsOwn_WithTheEarliestMonth()
        {
            var titles = AppleAudiobooks.Titles(
                [
                    Result("Der Turm (Ungekürzte Lesung)", date: "2026-10-21T07:00:00Z"),
                    Result("Der Turm", date: "2015-03-01T08:00:00Z"),
                    Result("Der Turm (Hörspiel)", date: null),
                    Result("The Tower (Dramatized Adaptation)", description: FakeApple.English)
                ], "Jörg Muster").OrderBy(title => title.Language, StringComparer.Ordinal).ThenBy(title => title.IsAudioPlay).ToArray();

            Assert.AreEqual(("de", false, DnbTitles.Key("Der Turm", "Jörg Muster"), "Der Turm", "2015-03"),
                (titles[0].Language, titles[0].IsAudioPlay, titles[0].Key, titles[0].Title, titles[0].FirstDate));
            Assert.AreEqual((true, null), (titles[1].IsAudioPlay, titles[1].FirstDate));
            Assert.AreEqual(("en", true, "The Tower"), (titles[2].Language, titles[2].IsAudioPlay, titles[2].Title));
            Assert.AreEqual(3, titles.Length);
        }
    }

    // Apple's search: what was added for a store, whatever is asked.
    internal sealed class FakeApple : HttpMessageHandler
    {
        public const string German = "Der Mann und die Frau sind nicht mit dem Zug zu der Stadt gefahren, das ist ein Rätsel.";
        public const string English = "The story of the man and the house that he found with a key to the sea.";
        private readonly List<(string Store, object Item)> _items = [];

        public List<string> Addresses { get; } = [];
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string? Answer { get; set; }
        public Exception? Failure { get; set; }

        public AppleBooksClient Client(Uri? address = null, TimeSpan spacing = default) =>
            new(new HttpClient(this) { BaseAddress = address ?? AppleBooksClient.Address }, new RequestPace<AppleBooksClient>(spacing));

        public void Add(string title, string date, string artist = "Sebastian Fitzek", string description = German, string store = "DE") => _items.Add((store, new
        {
            wrapperType = "audiobook",
            collectionId = _items.Count + 1,
            collectionName = title,
            artistName = artist,
            releaseDate = date + "T07:00:00Z",
            description,
            previewUrl = "https://example.com/sample.m4a"
        }));

        public void Clear() => _items.Clear();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Addresses.Add(request.RequestUri!.AbsoluteUri);
            if (Failure is not null)
            {
                return Task.FromException<HttpResponseMessage>(Failure);
            }

            var store = request.RequestUri.Query[^2..];
            var results = _items.Where(item => item.Store == store).Select(item => item.Item).Take(200).ToArray();
            var body = Answer ?? JsonSerializer.Serialize(new { resultCount = results.Length, results });
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
