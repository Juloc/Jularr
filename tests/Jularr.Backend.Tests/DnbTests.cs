using System.Globalization;
using System.Net;
using System.Security;
using System.Text;
using Jularr.Integrations.Data.Dnb;
using Jularr.Integrations.Logic.Common;
using Jularr.Integrations.Logic.Dnb;

namespace Jularr.Backend.Tests
{
    // The DNB client and the grouping of titles. The DNB is a fake; the titles are those it really answered with.
    [TestClass]
    public sealed class DnbTests
    {
        [TestMethod]
        [DataRow("\u0098Der\u009c Nachbar (Das Hörspiel)", "nachbar")]
        [DataRow("\u0098Der\u009c Nachbar", "nachbar")]
        [DataRow("\u0098Die\u009c Therapie (Ungekürzte Lesung)", "therapie")]
        [DataRow("Die Therapie (Gekürzt)", "therapie")]
        [DataRow("\u0098Der\u009c erste letzte Tag - Kein Thriller (Ungekürzte Lesung)", "erste letzte tag")]
        [DataRow("Simon Jäger liest Der erste letzte Tag", "erste letzte tag")]
        [DataRow("Simon Jäger liest Sebastian Fitzek, Das Kalendermädchen", "kalendermädchen")]
        [DataRow("Simon Ja\u0308ger liest Sebastian Fitzek, Elternabend", "elternabend")]
        [DataRow("Simon Jäger liest Sebastian Fitzek Playlist [durchgestrichen]", "playlist")]
        [DataRow("Noah (Ungekürzte Lesung)", "noah")]
        [DataRow("Fische, die auf Bäume klettern - Ein Kompass für das große Abenteuer", "fische die auf bäume klettern ein kompass für das große abenteuer")]
        [DataRow("Wer zuletzt liest", "wer zuletzt liest")]
        public void Titles_OfOneBook_HaveOneKey(string title, string key) => Assert.AreEqual(key, DnbTitles.Key(title, "Sebastian Fitzek"));

        [TestMethod]
        public void Records_OfOneTitle_AreOneEntry_WithItsEarliestDate_AnAudioPlayItsOwn()
        {
            static DnbRecord Record(string title, string? date, string narrator, string isbn) => new(title, null, null, [narrator], date, [isbn]);
            var titles = DnbTitles.Group(
                [
                    Record("Simon Jäger liest Sebastian Fitzek, Die Therapie", "2026-03", "Simon Jäger", "1"),
                    Record("\u0098Die\u009c Therapie (Ungekürzte Lesung)", "2006", "Simon Jäger", "2"),
                    Record("Die Therapie (Das Hörspiel)", "2027", "Eva Meckbach", "3"),
                    Record("Die Therapie (Das Hörspiel)", "2027-04", "Eva Meckbach", "3")
                ], "Sebastian Fitzek").OrderBy(title => title.IsAudioPlay).ToArray();

            Assert.AreEqual(2, titles.Length);
            Assert.AreEqual(("Die Therapie", "2006", "Simon Jäger", "1,2"), (titles[0].Title, titles[0].FirstDate, string.Join(",", titles[0].Narrators), string.Join(",", titles[0].Isbns.Order())));
            Assert.AreEqual((true, "2027-04", "3"), (titles[1].IsAudioPlay, titles[1].FirstDate, string.Join(",", titles[1].Isbns)));
        }

        [TestMethod]
        public async Task Author_IsReadOverPages_OnlyGermanSpokenWordTheyWrote()
        {
            var dnb = new FakeDnb();
            dnb.Add("\u0098Die\u009c Therapie", "März 2026", isbn: "9783839822814", narrator: "Jäger, Simon");
            dnb.Add("Amokspiel", "2007", language: null);
            dnb.Add("Das Buch", "2026", content: "txt");
            dnb.Add("The Therapy", "2026", language: "eng");
            dnb.Add("Nur gelesen", "2026", author: false);
            for (var i = 0; i < 100; i++) dnb.Add("Filler " + i, "2001", content: "txt");
            dnb.Add("\u0098Der\u009c Nachbar", "2027", announced: "202704");
            dnb.Add("Alt und angekündigt", "[2025]", announced: "202612");
            dnb.Add("Nur Jahr", "[2025]");

            var read = await dnb.Client().ReadAuthorAsync(FakeDnb.Fitzek, default);

            Assert.AreEqual(("Sebastian Fitzek", "1971-", false), (read.Name, read.LifeDates, read.IsTruncated));
            Assert.AreEqual("Die Therapie|2026-03,Amokspiel|2007,Der Nachbar|2027-04,Alt und angekündigt|2025,Nur Jahr|2025",
                string.Join(",", read.Records.Select(record => record.Title + "|" + record.Date)));
            Assert.AreEqual(("Simon Jäger", "9783839822814"), (read.Records[0].Narrators.Single(), read.Records[0].Isbns.Single()));
            Assert.AreEqual(2, dnb.Queries.Count);
            StringAssert.Contains(dnb.Queries[1], "startRecord=101");
            StringAssert.Contains(dnb.Queries[1], "query=aunidref%3D" + FakeDnb.Fitzek);
        }

        [TestMethod]
        public async Task Search_ByName_AnswersAuthorsNotNarrators()
        {
            var dnb = new FakeDnb();
            dnb.Add("Die Therapie", "2026", narrator: "Jäger, Simon");

            var found = await dnb.Client().SearchAuthorsAsync("sebastian \"fitzek\"", default);
            Assert.AreEqual((FakeDnb.Fitzek, "Sebastian Fitzek", "1971-", 1), (found.Single().GndId, found.Single().Name, found.Single().LifeDates, found.Single().RecordCount));
            StringAssert.Contains(Uri.UnescapeDataString(dnb.Queries.Single()), "atr=\"sebastian\" and atr=\"fitzek\"");
            Assert.AreEqual(0, (await dnb.Client().SearchAuthorsAsync("jäger", default)).Count);
        }

        [TestMethod]
        public async Task Failures_AreUnavailableNotFoundOrInvalid()
        {
            static async Task<DnbFailure> FailAsync(FakeDnb dnb, string id = FakeDnb.Fitzek, Uri? address = null) =>
                (await Assert.ThrowsExactlyAsync<DnbException>(() => dnb.Client(address).ReadAuthorAsync(id, default))).Failure;

            Assert.AreEqual(DnbFailure.NotFound, await FailAsync(new FakeDnb()));
            Assert.AreEqual(DnbFailure.NotFound, await FailAsync(new FakeDnb(), "1 or spr=ger"));
            Assert.AreEqual(DnbFailure.Unavailable, await FailAsync(new FakeDnb { Status = HttpStatusCode.ServiceUnavailable }));
            Assert.AreEqual(DnbFailure.Unavailable, await FailAsync(new FakeDnb { Status = HttpStatusCode.Redirect }));
            Assert.AreEqual(DnbFailure.InvalidResponse, await FailAsync(new FakeDnb { Answer = "<searchRetrieveResponse" }));
            Assert.AreEqual(DnbFailure.InvalidResponse, await FailAsync(new FakeDnb { Answer = "<!DOCTYPE a [<!ENTITY e SYSTEM \"file:///etc/passwd\">]><a>&e;</a>" }));
            Assert.AreEqual(DnbFailure.InvalidResponse, await FailAsync(new FakeDnb { Answer = new string(' ', 9 * 1024 * 1024) }));
            var elsewhere = new FakeDnb();
            Assert.AreEqual(DnbFailure.Unavailable, await FailAsync(elsewhere, address: new Uri("http://services.dnb.de/sru/")));
            Assert.AreEqual(DnbFailure.Unavailable, await FailAsync(elsewhere, address: new Uri("https://example.com/sru/")));
            Assert.AreEqual(0, elsewhere.Queries.Count);
        }
    }

    // The DNB's SRU with records of one author, a hundred a page.
    internal sealed class FakeDnb : HttpMessageHandler
    {
        public const string Fitzek = "122093801";
        private readonly List<string> _records = [];

        public List<string> Queries { get; } = [];
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string? Answer { get; set; }

        public DnbClient Client(Uri? address = null) => new(new HttpClient(this) { BaseAddress = address ?? DnbClient.Address }, new RequestPace<DnbClient>(TimeSpan.Zero));

        public void Clear() => _records.Clear();

        public void Add(string title, string date, string? isbn = null, string? narrator = null, string? announced = null, string content = "spw", string? language = "ger",
            bool author = true)
        {
            static string Field(string tag, params (string Code, string? Value)[] values) =>
                "<datafield tag=\"" + tag + "\" ind1=\" \" ind2=\" \">"
                + string.Concat(values.Where(value => value.Value is not null).Select(value => "<subfield code=\"" + value.Code + "\">" + SecurityElement.Escape(value.Value) + "</subfield>"))
                + "</datafield>";

            // "2026-03" is written as the DNB writes it: "März 2026".
            var imprint = DateOnly.TryParseExact(date + "-01", "yyyy-MM-dd", out var month) ? month.ToString("MMMM yyyy", CultureInfo.GetCultureInfo("de-DE")) : date;
            var person = new (string, string?)[] { ("0", "(DE-588)" + Fitzek), ("a", "Fitzek, Sebastian"), ("d", "1971-"), ("4", author ? "aut" : "nrt") };
            _records.Add("<record xmlns=\"http://www.loc.gov/MARC21/slim\">"
                + "<controlfield tag=\"008\">260101s2026    gw ||||| |||| 00||||ger  </controlfield>"
                + Field("020", ("a", isbn))
                + (language is null ? "" : Field("041", ("a", language)))
                + Field(author ? "100" : "700", person)
                + Field("245", ("a", title))
                + Field("263", ("a", announced))
                + Field("264", ("c", imprint))
                + Field("336", ("b", content))
                + (narrator is null ? "" : Field("700", ("a", narrator), ("e", "Erzähler")))
                + "</record>");
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var query = request.RequestUri!.Query;
            Queries.Add(query);
            var start = int.Parse(query.Split("startRecord=")[1].Split('&')[0]);
            var page = _records.Skip(start - 1).Take(100).Select(record => "<record><recordData>" + record + "</recordData></record>");
            var body = Answer ?? "<?xml version=\"1.0\" encoding=\"UTF-8\"?><searchRetrieveResponse xmlns=\"http://www.loc.gov/zing/srw/\"><numberOfRecords>" + _records.Count
                + "</numberOfRecords><records>" + string.Concat(page) + "</records></searchRetrieveResponse>";
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(body, Encoding.UTF8, "application/xml") });
        }
    }
}
