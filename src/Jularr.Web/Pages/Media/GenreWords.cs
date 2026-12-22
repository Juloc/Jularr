using System.Text.RegularExpressions;
using Jularr.Backend.Data.Enums.Media;

namespace Jularr.Web.Pages;

/// <summary>The one place that names the <see cref="Genre"/> ids of the catalogs as the words the library's genres are stored in, so one address (<c>genre=Action</c>) means the same on every list.</summary>
public static partial class GenreWords
{
    private static readonly Dictionary<Genre, string> Special = new()
    {
        [Genre.TvMovie] = "TV Movie", [Genre.RolePlaying] = "Role-playing", [Genre.HipHop] = "Hip-Hop", [Genre.RhythmAndBlues] = "R&B", [Genre.CountryMusic] = "Country",
    };

    private static readonly Dictionary<string, Genre> Ids = Enum.GetValues<Genre>().ToDictionary(Of, StringComparer.OrdinalIgnoreCase);

    public static string Of(Genre genre) => Special.TryGetValue(genre, out var word) ? word : Capital().Replace(genre.ToString(), " $0");

    public static string[] Of(IEnumerable<Genre> genres) => [.. genres.Select(Of)];

    /// <summary>The ids of the words that name a genre; a word that names none is left out.</summary>
    public static Genre[] Parse(IEnumerable<string> words) => [.. words.Where(Ids.ContainsKey).Select(word => Ids[word]).Distinct()];

    // every capital but the first starts a new word: "ScienceFiction" is "Science Fiction"
    [GeneratedRegex("(?<!^)[A-Z]")]
    private static partial Regex Capital();
}
