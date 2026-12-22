using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Base.Ui;
using Jularr.Backend.Data.Enums.Media;

namespace Jularr.Web.Pages;

/// <summary>
/// The one place for genres. A genre is stored and stands in an address as its English word (<c>genre=Action</c>), the same on every list; what a page shows is that word in the person's language
/// (the text <c>genre.&lt;word&gt;</c>; a word without one shows as stored). The <see cref="Genre"/> ids of the catalogs are named here too.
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

    public static string Of(Genre genre) => Special.TryGetValue(genre, out var word) ? word : Capital().Replace(genre.ToString(), " $0");

    public static string[] Of(IEnumerable<Genre> genres) => [.. genres.Select(Of)];

    /// <summary>The ids of the words that name a genre; a word that names none is left out.</summary>
    public static Genre[] Parse(IEnumerable<string> words) => [.. words.Where(Ids.ContainsKey).Select(word => Ids[word]).Distinct()];

    /// <summary>A genre for adults. Discover's lists never hold adult titles and no right shows them, so such a genre is never offered or shown.</summary>
    public static bool IsAdult(string word) => string.Equals(word, nameof(Genre.Hentai), StringComparison.OrdinalIgnoreCase);

    /// <summary>The text of a word's name; null for a word without one.</summary>
    public static string? TextKey(string word) => Translated.Contains(word) ? "genre." + Separator().Replace(word, "_").ToLowerInvariant() : null;

    /// <summary>The word as the person reads it.</summary>
    public static string Shown(TextSet texts, string word) => TextKey(word) is { } key && texts.TryGet(key, out var value) ? WebUtility.HtmlDecode(Encoding.UTF8.GetString(value)) : word;

    /// <summary>The words a row shows: translated, without the adult ones.</summary>
    public static IEnumerable<string> Shown(TextSet texts, IEnumerable<string> words) => words.Where(word => !IsAdult(word)).Select(word => Shown(texts, word));

    /// <summary>The words in the order of what the person reads, for a list of choices.</summary>
    public static string[] Order(TextSet texts, IEnumerable<string> words) => [.. words.OrderBy(word => Shown(texts, word), StringComparer.CurrentCulture)];

    // every capital but the first starts a new word: "ScienceFiction" is "Science Fiction"
    [GeneratedRegex("(?<!^)[A-Z]")]
    private static partial Regex Capital();

    [GeneratedRegex("[^A-Za-z0-9]+")]
    private static partial Regex Separator();
}
