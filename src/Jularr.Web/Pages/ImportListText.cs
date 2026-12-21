using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jularr.Web.Pages;

/// <summary>
/// The list of <see cref="ImportListPage"/> as the backend's JSON (<c>{"version":1,"items":[{"type","title","year"}]}</c>, the format of the old import page): a text that already is that JSON passes as it is, any other text is read as
/// one title per line, with an optional year as <c>Title (2020)</c> or <c>Title 2020</c>; blank lines are ignored. The backend checks sizes and the type, so this only turns the text.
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

    /// <summary>The list as the backend's JSON: a JSON text as it is, else the lines of the text as items of <paramref name="kind"/>. Null when there is no title.</summary>
    public static string? ToJson(string text, string kind)
    {
        if (IsJson(text)) return text;
        var lines = Lines(text);
        if (lines.Count == 0) return null;
        return JsonSerializer.Serialize(new
        {
            version = 1,
            items = lines.Select(x => x.Year is { } year ? (object)new { type = kind, title = x.Title, year } : new { type = kind, title = x.Title }),
        });
    }
}
