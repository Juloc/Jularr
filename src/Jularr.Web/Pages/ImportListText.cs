using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using System.Text.RegularExpressions;

namespace Jularr.Web.Pages;

/// <summary>
/// The list of <see cref="ImportListPage"/> as the backend's JSON (<c>{"version":1,"items":[{"type","title","year"}]}</c>, the format of the old import page): a text that already is that JSON passes as it is, any other text is read as
/// one title per line, with an optional year as <c>Title (2020)</c> or <c>Title 2020</c>; blank lines are ignored. Besides, <see cref="Detect"/> recognises the exports of known services by their content (Trakt JSON, Letterboxd, IMDb and plain CSV,
/// the MyAnimeList XML that AniList also offers) and turns them into the same JSON, with the ids the backend's list format reads (imdb, tmdb, tvdb; the MAL id is not one of them). The backend checks sizes and the type, so this only turns the text.
/// </summary>
public static partial class ImportListText
{
    /// <summary>The kinds of title a text list can be of (the keys of the backend's list format).</summary>
    public static readonly string[] Kinds = ["movie", "series", "anime", "book", "manga", "lightnovel", "music", "game"];

    private const int FirstYear = 1800, LastYear = 2200;

    [GeneratedRegex(@"^(?<title>.*\S)\s*\(\s*(?<year>\d{4})\s*\)$", RegexOptions.CultureInvariant)]
    private static partial Regex Bracketed();

    [GeneratedRegex(@"^(?<title>.*\S)\s+(?<year>\d{4})$", RegexOptions.CultureInvariant)]
    private static partial Regex Plain();

    /// <summary>One line as its title and year; a number that is no year (in brackets outside 1800 to 2200, bare after next year but one) stays in the title, and so does a line that is only a number.</summary>
    public static (string Title, int? Year) Line(string line)
    {
        var text = line.Trim();
        // a year in brackets is any year from 1800 to 2200; a bare number at the end is a year only up to two years ahead ("Blade Runner 2049" keeps its number)
        var latestBare = DateTime.UtcNow.Year + 2;
        foreach (var (pattern, last) in new[] { (Bracketed(), LastYear), (Plain(), latestBare) })
        {
            if (pattern.Match(text) is { Success: true } m
                && int.Parse(m.Groups["year"].Value, CultureInfo.InvariantCulture) is var year && year >= FirstYear && year <= last)
                return (m.Groups["title"].Value.Trim(), year);
        }

        return (text, null);
    }

    /// <summary>The titles of a text, one per line, without the blank lines.</summary>
    public static IReadOnlyList<(string Title, int? Year)> Lines(string text) =>
        [.. text.Split('\n').Where(x => !string.IsNullOrWhiteSpace(x)).Select(Line)];

    /// <summary>True when the text is a JSON object (what the old page took); it is then passed on unchanged and the backend checks it.</summary>
    public static bool IsJson(string text)
    {
        var start = text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (start.Length == 0 || start[0] != '{') return false;
        try { using var _ = JsonDocument.Parse(start); return true; }
        catch (JsonException) { return false; }
    }

    /// <summary>The formats <see cref="Detect"/> tells apart (the end of the text key <c>import.fmt.</c>).</summary>
    public const string Text = "text", Json = "json", Trakt = "trakt", Letterboxd = "letterboxd", Imdb = "imdb", Csv = "csv", Mal = "mal";

    private sealed record Item(string Type, string Title, int? Year, Dictionary<string, string>? Ids = null);

    /// <summary>The list as the backend's JSON: a JSON text as it is, else the lines of the text as items of <paramref name="kind"/>. Null when there is no title.</summary>
    public static string? ToJson(string text, string kind) => Detect(text, kind).Json;

    /// <summary>What the text is (one of the format names above) and the backend's JSON for it; the JSON is null when no title was found. <paramref name="kind"/> is the type of a row that names none.</summary>
    public static (string Format, string? Json) Detect(string text, string kind)
    {
        var start = text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (IsJson(text)) return (Json, text);
        if (start.StartsWith('[') && Valid(start))
            return TraktItems(start, kind) is { Count: > 0 } trakt ? (Trakt, Write(trakt)) : (Json, text);
        if (start.StartsWith('<') && MalItems(start) is { } mal) return (Mal, mal.Count == 0 ? null : Write(mal));
        if (CsvItems(text, kind) is var (format, rows)) return (format, rows.Count == 0 ? null : Write(rows));
        var lines = Lines(text);
        return (Text, lines.Count == 0 ? null : Write(lines.Select(x => new Item(kind, x.Title, x.Year))));
    }

    private static string Write(IEnumerable<Item> items) => JsonSerializer.Serialize(new
    {
        version = 1,
        items = items.Select(x =>
        {
            var o = new Dictionary<string, object> { ["type"] = x.Type, ["title"] = x.Title };
            if (x.Year is { } y) o["year"] = y;
            if (x.Ids is { Count: > 0 }) o["ids"] = x.Ids;
            return o;
        }),
    });

    private static bool Valid(string json)
    {
        try { using var _ = JsonDocument.Parse(json); return true; }
        catch (JsonException) { return false; }
    }

    private static int? YearOf(string? text) => int.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var y) && y is >= FirstYear and <= LastYear ? y : null;

    // ---- Trakt: a JSON array of {movie:{title,year,ids}} or {show:{...}} (watched, watchlist, collection, ratings) ----

    private static List<Item> TraktItems(string json, string kind)
    {
        var items = new List<Item>();
        using var doc = JsonDocument.Parse(json);
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object) continue;
            foreach (var (key, type) in new[] { ("movie", "movie"), ("show", "series") })
            {
                if (!row.TryGetProperty(key, out var node) || node.ValueKind != JsonValueKind.Object
                    || !node.TryGetProperty("title", out var title) || title.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(title.GetString())) continue;
                int? year = node.TryGetProperty("year", out var y) && y.ValueKind == JsonValueKind.Number && y.TryGetInt32(out var n) ? YearOf(n.ToString(CultureInfo.InvariantCulture)) : null;
                var ids = new Dictionary<string, string>();
                if (node.TryGetProperty("ids", out var idNode) && idNode.ValueKind == JsonValueKind.Object)
                    foreach (var id in type == "movie" ? new[] { "imdb", "tmdb" } : ["imdb", "tmdb", "tvdb"])
                        if (idNode.TryGetProperty(id, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number && v.ToString() is { Length: > 0 } text) ids[id] = text;
                items.Add(new Item(type, title.GetString()!.Trim(), year, ids));
                break;
            }
        }

        return items;
    }

    // ---- MyAnimeList XML (also the export of AniList): <anime> and <manga> entries; the MAL id is not a key of the backend's list, so it is left out ----

    private static List<Item>? MalItems(string xml)
    {
        XDocument doc;
        try
        {
            // no DTD: nothing is expanded or fetched
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            doc = XDocument.Load(reader);
        }
        catch (XmlException) { return null; }
        if (doc.Root is not { Name.LocalName: "myanimelist" } root) return null;
        var items = new List<Item>();
        foreach (var e in root.Elements())
        {
            var type = e.Name.LocalName switch { "anime" => "anime", "manga" => "manga", _ => null };
            if (type is null || (e.Element("series_title") ?? e.Element("manga_title"))?.Value.Trim() is not { Length: > 0 } title) continue;
            items.Add(new Item(type, title, null));
        }

        return items;
    }

    // ---- CSV: Letterboxd, IMDb, or a plain file with a title column ----

    private static (string Format, List<Item> Rows)? CsvItems(string text, string kind)
    {
        var rows = ReadCsv(text);
        if (rows.Count == 0) return null;
        var head = rows[0].Select(x => x.Trim().TrimStart('\uFEFF').ToLowerInvariant()).ToList();
        string Cell(List<string> row, string name) => head.IndexOf(name) is var i and >= 0 && i < row.Count ? row[i].Trim() : "";
        var data = rows.Skip(1).Where(r => r.Any(c => c.Trim().Length > 0)).ToList();
        if (head.Contains("letterboxd uri") && head.Contains("name"))
            return (Letterboxd, [.. data.Where(r => Cell(r, "name").Length > 0).Select(r => new Item("movie", Cell(r, "name"), YearOf(Cell(r, "year"))))]);
        if (head.Contains("const") && head.Contains("title type") && head.Contains("title"))
            return (Imdb, [.. data.Where(r => Cell(r, "title").Length > 0 && Cell(r, "title type") != "TV Episode").Select(r => ImdbItem(Cell(r, "title"), Cell(r, "year"), Cell(r, "title type"), Cell(r, "const"), kind))]);
        if (head.Contains("title"))
            return (Csv, [.. data.Where(r => Cell(r, "title").Length > 0).Select(r => new Item(KindOf(Cell(r, "type"), kind), Cell(r, "title"), YearOf(Cell(r, "year"))))]);
        return null;
    }

    private static Item ImdbItem(string title, string year, string titleType, string id, string kind)
    {
        var type = titleType switch
        {
            "Movie" or "TV Movie" or "TV Special" or "Short" or "Video" => "movie",
            "TV Series" or "TV Mini Series" or "TV Short" => "series",
            "Video Game" => "game",
            _ => kind,
        };
        // the backend takes an imdb id only for a movie or a series
        var ids = type is "movie" or "series" && id.StartsWith("tt", StringComparison.OrdinalIgnoreCase) ? new Dictionary<string, string> { ["imdb"] = id } : null;
        return new Item(type, title, YearOf(year), ids);
    }

    private static string KindOf(string cell, string fallback)
    {
        var key = cell.Trim().ToLowerInvariant().Replace(" ", "");
        key = key switch { "tv" or "show" or "tvshow" or "tvseries" => "series", "film" => "movie", _ => key };
        return Kinds.Contains(key) ? key : fallback;
    }

    /// <summary>The rows of a CSV text: comma separated, a cell may be quoted (with "" for a quote, and commas or line breaks inside).</summary>
    public static List<List<string>> ReadCsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new System.Text.StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch != '"') cell.Append(ch);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = false;
            }
            else if (ch == '"' && cell.Length == 0) quoted = true;
            else if (ch == ',') { row.Add(cell.ToString()); cell.Clear(); }
            else if (ch is '\r' or '\n')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString()); cell.Clear();
                rows.Add(row); row = [];
            }
            else cell.Append(ch);
        }

        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
        return rows;
    }
}
