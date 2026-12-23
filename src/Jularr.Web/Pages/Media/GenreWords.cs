using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Base.Ui;
using Jularr.Backend.Data.Enums.Media;

namespace Jularr.Web.Pages;

/// <summary>
/// The one place for genres. A genre is stored and stands in an address as its English word (<c>genre=Action</c>), the same on every list; what a page shows is that word in the person's language
/// (the text <c>genre.&lt;word&gt;</c>; a word without one shows as stored). A catalog asked in German stores its genres in German ("Komödie"): such a word is the same genre as the English one (<see cref="Canonical"/>),
/// so a list offers it once and a filter finds both (<see cref="Stored"/>). The <see cref="Genre"/> ids of the catalogs are named here too.
/// </summary>
public static partial class GenreWords
{
    private static readonly Dictionary<Genre, string> Special = new()
    {
        [Genre.TvMovie] = "TV Movie", [Genre.RolePlaying] = "Role-playing", [Genre.HipHop] = "Hip-Hop", [Genre.RhythmAndBlues] = "R&B", [Genre.CountryMusic] = "Country",
    };

    private static readonly Dictionary<string, Genre> Ids = Enum.GetValues<Genre>().ToDictionary(Of, StringComparer.OrdinalIgnoreCase);

    // the words with a text: the catalogs' genres and the pairs TMDB names its series by
    private static readonly HashSet<string> Translated = new([.. Ids.Keys, "Action & Adventure", "Sci-Fi & Fantasy", "War & Politics"], StringComparer.OrdinalIgnoreCase);

    // the names TMDB and TVDB give their genres in German, and other spellings of the same genre
    private static readonly Dictionary<string, string> Spellings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Abenteuer"] = "Adventure", ["Komödie"] = "Comedy", ["Krimi"] = "Crime", ["Dokumentarfilm"] = "Documentary", ["Dokumentation"] = "Documentary", ["Familie"] = "Family", ["Historie"] = "History",
        ["Geschichte"] = "History", ["Musik"] = "Music", ["Liebesfilm"] = "Romance", ["Romanze"] = "Romance", ["Romantik"] = "Romance", ["Science-Fiction"] = "Science Fiction", ["Sci-Fi"] = "Science Fiction",
        ["Kriegsfilm"] = "War", ["Krieg"] = "War", ["TV-Film"] = "TV Movie", ["Zeichentrick"] = "Animation", ["Übernatürlich"] = "Supernatural", ["Psychologisch"] = "Psychological", ["Sport"] = "Sports",
        ["Kinder"] = "Kids", ["Nachrichten"] = "News", ["Politik"] = "Politics", ["Seifenoper"] = "Soap", ["Action & Abenteuer"] = "Action & Adventure", ["Krieg & Politik"] = "War & Politics",
        ["Science-Fiction & Fantasy"] = "Sci-Fi & Fantasy",
    };

    /// <summary>The one word of a genre, whatever spelling the data holds: "Komödie" is "Comedy"; a word without another spelling is itself.</summary>
    public static string Canonical(string word) => Spellings.GetValueOrDefault(word, word);

    /// <summary>Every spelling the data may hold for the chosen words, for a service that compares the stored words.</summary>
    public static string[] Stored(IEnumerable<string> words) => [.. words.Select(Canonical).SelectMany(word => Spellings.Where(s => string.Equals(s.Value, word, StringComparison.OrdinalIgnoreCase)).Select(s => s.Key).Prepend(word)).Distinct(StringComparer.Ordinal)];

    public static string Of(Genre genre) => Special.TryGetValue(genre, out var word) ? word : Capital().Replace(genre.ToString(), " $0");

    public static string[] Of(IEnumerable<Genre> genres) => [.. genres.Select(Of)];

    /// <summary>The ids of the words that name a genre; a word that names none is left out.</summary>
    public static Genre[] Parse(IEnumerable<string> words) => [.. words.Select(Canonical).Where(Ids.ContainsKey).Select(word => Ids[word]).Distinct()];

    /// <summary>A genre for adults. Discover's lists never hold adult titles and no right shows them, so such a genre is never offered or shown.</summary>
    public static bool IsAdult(string word) => string.Equals(word, nameof(Genre.Hentai), StringComparison.OrdinalIgnoreCase);

    /// <summary>The text of a word's name; null for a word without one.</summary>
    public static string? TextKey(string word) => Canonical(word) is var one && Translated.Contains(one) ? "genre." + Separator().Replace(one, "_").ToLowerInvariant() : null;

    /// <summary>The word as the person reads it.</summary>
    public static string Shown(TextSet texts, string word) => TextKey(word) is { } key && texts.TryGet(key, out var value) ? WebUtility.HtmlDecode(Encoding.UTF8.GetString(value)) : word;

    /// <summary>The words a row shows: translated, without the adult ones.</summary>
    public static IEnumerable<string> Shown(TextSet texts, IEnumerable<string> words) => words.Where(word => !IsAdult(word)).Select(word => Shown(texts, word)).Distinct(StringComparer.CurrentCultureIgnoreCase);

    /// <summary>The words in the order of what the person reads, each genre once, for a list of choices.</summary>
    public static string[] Order(TextSet texts, IEnumerable<string> words) => [.. words.Select(Canonical).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(word => Shown(texts, word), StringComparer.CurrentCulture)];

    // every capital but the first starts a new word: "ScienceFiction" is "Science Fiction"
    [GeneratedRegex("(?<!^)[A-Z]")]
    private static partial Regex Capital();

    [GeneratedRegex("[^A-Za-z0-9]+")]
    private static partial Regex Separator();
}
