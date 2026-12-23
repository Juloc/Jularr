using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Jularr.Integrations.Data.Dnb;
using Jularr.Integrations.Logic.Common;

namespace Jularr.Integrations.Logic.Dnb
{
    // The catalog of the Deutsche Nationalbibliothek (SRU, MARC21 XML): keyless. It has no filter for audio, so spoken word (336 spw) is picked here.
    internal sealed partial class DnbClient(HttpClient http, RequestPace<DnbClient>? pace = null)
    {
        public static readonly TimeSpan DefaultSpacing = TimeSpan.FromSeconds(1);
        public static readonly Uri Address = new("https://services.dnb.de/sru/");
        private const int PageSize = 100;
        private const int Pages = 10;
        private const int MaximumBytes = 8 * 1024 * 1024;
        private static readonly XNamespace Srw = "http://www.loc.gov/zing/srw/";
        private static readonly XNamespace Marc = "http://www.loc.gov/MARC21/slim";
        private static readonly string[] Months = ["januar", "februar", "märz", "april", "mai", "juni", "juli", "august", "september", "oktober", "november", "dezember"];
        private readonly RequestPace<DnbClient> _pace = pace ?? new(DefaultSpacing);

        private sealed record Person(string? GndId, string Name, string? LifeDates, bool IsAuthor, bool IsNarrator);

        [GeneratedRegex("^[0-9X-]{5,20}$")]
        private static partial Regex GndId();

        [GeneratedRegex(@"[^\p{L}\p{Nd}'-]+")]
        private static partial Regex Separators();

        [GeneratedRegex("(?<![0-9])(1[89]|20|21)[0-9]{2}(?![0-9])")]
        private static partial Regex Year();

        [GeneratedRegex("^(?<year>20[0-9]{2})(?<month>0[1-9]|1[0-2])$")]
        private static partial Regex Announced();

        [GeneratedRegex("^(?:[0-9]{9}[0-9X]|97[89][0-9]{10})$")]
        private static partial Regex Isbn();

        public static bool IsGndId(string id) => GndId().IsMatch(id);

        // Authors whose name has every word, most records first.
        public async Task<IReadOnlyList<DnbAuthor>> SearchAuthorsAsync(string query, CancellationToken ct)
        {
            var words = Separators().Split(DnbTitles.Plain(query)).Where(word => word.Any(char.IsLetterOrDigit)).Take(6).ToArray();
            if (words.Length == 0)
            {
                return [];
            }

            var (records, _) = await GetAsync(string.Join(" and ", words.Select(word => "atr=\"" + word + "\"")), 1, ct);
            return [.. records
                .SelectMany(record => Persons(record).Where(person => person.GndId is not null && words.All(word => person.Name.Contains(word, StringComparison.OrdinalIgnoreCase)))
                    .DistinctBy(person => person.GndId))
                .GroupBy(person => person.GndId!)
                .Where(group => group.Any(person => person.IsAuthor))
                .Select(group => new DnbAuthor(group.Key, group.First().Name, group.Select(person => person.LifeDates).FirstOrDefault(dates => dates is not null), group.Count()))
                .OrderByDescending(author => author.RecordCount)
                .Take(20)];
        }

        // All German spoken-word records the person wrote, newest first, from as many pages as asked for. The language is judged here: the catalog's own language filter leaves older audiobooks out.
        public async Task<DnbAuthorRecords> ReadAuthorAsync(string gndId, CancellationToken ct, int pages = Pages)
        {
            if (!IsGndId(gndId))
            {
                throw new DnbException(DnbFailure.NotFound, "Invalid GND id.");
            }

            var records = new List<DnbRecord>();
            Person? author = null;
            var total = 0;
            for (var page = 0; page < pages; page++)
            {
                var (read, count) = await GetAsync("aunidref=" + gndId, page * PageSize + 1, ct);
                total = count;
                foreach (var record in read)
                {
                    if (Persons(record).FirstOrDefault(person => person.GndId == gndId && person.IsAuthor) is not { } self)
                    {
                        continue;
                    }

                    author ??= self;
                    if (IsGermanSpokenWord(record) && ReadRecord(record) is { } found)
                    {
                        records.Add(found);
                    }
                }

                if (read.Count == 0 || (page + 1) * PageSize >= total)
                {
                    break;
                }
            }

            return author is null
                ? throw new DnbException(DnbFailure.NotFound, "The catalog knows no author of this id.")
                : new DnbAuthorRecords(gndId, author.Name, author.LifeDates, records, total > pages * PageSize);
        }

        private static IEnumerable<XElement> Fields(XElement record, string tag) => record.Elements(Marc + "datafield").Where(field => (string?)field.Attribute("tag") == tag);

        private static IEnumerable<string> Values(XElement field, string code) =>
            field.Elements(Marc + "subfield").Where(subfield => (string?)subfield.Attribute("code") == code).Select(subfield => DnbTitles.Plain(subfield.Value))
                .Where(value => value.Length > 0);

        private static string? First(XElement record, string tag, string code) => Fields(record, tag).SelectMany(field => Values(field, code)).FirstOrDefault();

        private static IEnumerable<Person> Persons(XElement record)
        {
            foreach (var field in Fields(record, "100").Concat(Fields(record, "700")))
            {
                if (Values(field, "a").FirstOrDefault() is not { } sorted)
                {
                    continue;
                }

                var relators = Values(field, "4").ToArray();
                var roles = Values(field, "e").ToArray();
                var isNarrator = relators.Contains("nrt") || roles.Any(role => role is "Erzähler" or "Sprecher");
                var isAuthor = relators.Contains("aut") || roles.Contains("Verfasser") || (string?)field.Attribute("tag") == "100" && !isNarrator;
                var comma = sorted.IndexOf(", ", StringComparison.Ordinal);
                var name = comma > 0 ? sorted[(comma + 2)..] + " " + sorted[..comma] : sorted;
                var id = Values(field, "0").Where(value => value.StartsWith("(DE-588)", StringComparison.Ordinal)).Select(value => value[8..]).FirstOrDefault(IsGndId);
                yield return new Person(id, Cut(name, 300), Values(field, "d").FirstOrDefault() is { } dates ? Cut(dates, 50) : null, isAuthor, isNarrator);
            }
        }

        private static bool IsGermanSpokenWord(XElement record)
        {
            if (!Fields(record, "336").SelectMany(field => Values(field, "b")).Contains("spw"))
            {
                return false;
            }

            var languages = Fields(record, "041").SelectMany(field => Values(field, "a")).ToArray();
            if (languages.Length > 0)
            {
                return languages.Contains("ger");
            }

            var control = record.Elements(Marc + "controlfield").FirstOrDefault(field => (string?)field.Attribute("tag") == "008")?.Value;
            return control is { Length: >= 38 } && control.Substring(35, 3) == "ger";
        }

        private static DnbRecord? ReadRecord(XElement record) =>
            First(record, "245", "a") is not { } title
                ? null
                : new DnbRecord(Cut(title, 500), First(record, "245", "b"), First(record, "250", "a"),
                    [.. Persons(record).Where(person => person.IsNarrator).Select(person => person.Name)],
                    ReadDate(record),
                    [.. Fields(record, "020").SelectMany(field => Values(field, "a")).Select(value => value.Replace("-", "")).Where(value => Isbn().IsMatch(value))]);

        // The month of the imprint ("März 2026"), else the announced month (263) of that year, else the year. A copyright date (second indicator 4) is no release.
        private static string? ReadDate(XElement record)
        {
            var imprint = Fields(record, "264").Where(field => (string?)field.Attribute("ind2") != "4").SelectMany(field => Values(field, "c")).FirstOrDefault() ?? "";
            var year = Year().Match(imprint) is { Success: true } match ? match.Value : null;
            var month = Array.FindIndex(Months, name => imprint.Contains(name, StringComparison.OrdinalIgnoreCase)) + 1;
            if (year is not null && month > 0)
            {
                return year + "-" + month.ToString("00", CultureInfo.InvariantCulture);
            }

            var announced = Announced().Match(First(record, "263", "a") ?? "");
            return announced.Success && (year is null || year == announced.Groups["year"].Value)
                ? announced.Groups["year"].Value + "-" + announced.Groups["month"].Value
                : year;
        }

        private async Task<(IReadOnlyList<XElement> Records, int Total)> GetAsync(string query, int start, CancellationToken ct)
        {
            var address = new Uri(http.BaseAddress ?? Address, "dnb?version=1.1&operation=searchRetrieve&recordSchema=MARC21-xml&maximumRecords=" + PageSize.ToString(CultureInfo.InvariantCulture)
                + "&startRecord=" + start.ToString(CultureInfo.InvariantCulture) + "&query=" + Uri.EscapeDataString(query));
            if (address.Scheme != Uri.UriSchemeHttps || address.Host != Address.Host)
            {
                throw new DnbException(DnbFailure.Unavailable, "Only the DNB's own https address is asked.");
            }

            // One request at a time, a second after the last one ended.
            await _pace.Gate.WaitAsync(ct);
            try
            {
                await _pace.WaitForTurnAsync(ct);
                using var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, ct);
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    throw new DnbException(DnbFailure.NotFound, "The DNB does not know this address.");
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new DnbException(DnbFailure.Unavailable, "The DNB failed.");
                }

                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                using var bytes = new MemoryStream();
                var buffer = new byte[81920];
                int read;
                while ((read = await stream.ReadAsync(buffer, ct)) > 0)
                {
                    if (bytes.Length + read > MaximumBytes)
                    {
                        throw new DnbException(DnbFailure.InvalidResponse, "The DNB's answer is too large.");
                    }

                    bytes.Write(buffer, 0, read);
                }

                bytes.Position = 0;
                using var reader = XmlReader.Create(bytes, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaximumBytes });
                var document = XDocument.Load(reader);
                return int.TryParse(document.Root?.Element(Srw + "numberOfRecords")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var total)
                    ? (document.Descendants(Marc + "record").ToArray(), total)
                    : throw new DnbException(DnbFailure.InvalidResponse, "The DNB returned no result.");
            }
            catch (XmlException exception)
            {
                throw new DnbException(DnbFailure.InvalidResponse, "The DNB returned invalid XML.", exception);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException || exception is TaskCanceledException && !ct.IsCancellationRequested)
            {
                throw new DnbException(DnbFailure.Unavailable, "The DNB could not be reached.", exception);
            }
            finally
            {
                // The spacing counts from the end of the request.
                _pace.MarkNow();
                _pace.Gate.Release();
            }
        }

        private static string Cut(string value, int length) => value.Length <= length ? value : value[..length];
    }
}
