using Jularr.Backend.Data.Enums.Media;

namespace Jularr.Web.Pages;

/// <summary>One medium of the library: the word in the address, its name and what the service filters by (a type lists its titles without subtype).</summary>
public sealed record LibraryKind(string Key, string TextKey, MediaType? Type, MediaSubtype? Subtype = null)
{
    public static readonly IReadOnlyList<LibraryKind> All =
    [
        new("filme", "rules.media.movie", MediaType.Movie), new("serien", "rules.media.series", MediaType.Series), new("anime", "rules.media.anime", null, MediaSubtype.Anime),
        new("manga", "rules.media.manga", null, MediaSubtype.Manga), new("lightnovels", "rules.media.lightnovel", null, MediaSubtype.LightNovel), new("buecher", "rules.media.book", MediaType.Book),
        new("musik", "rules.media.music", MediaType.Music), new("spiele", "rules.media.game", MediaType.Game),
    ];
}
