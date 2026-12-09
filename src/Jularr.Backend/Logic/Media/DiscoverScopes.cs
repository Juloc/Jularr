using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Discover.V1;

namespace Jularr.Backend.Logic.Media
{
    // The Discover scopes in the order of the media-type bar, each with its lists in the order of its bar; films and series come from TMDB, anime and the other types from
    // their own catalogs.
    // Anime, manga and light novels have AniList's lists and orders; the other types sort only where Jularr holds their whole catalog.
    internal static class DiscoverScopes
    {
        public static IReadOnlyList<DiscoverSort> AniListSorts { get; } = Enum.GetValues<DiscoverSort>();

        public static IReadOnlyList<DiscoverSort> LocalSorts { get; } = [DiscoverSort.Popularity, DiscoverSort.Score, DiscoverSort.Released, DiscoverSort.Title];

        public static IReadOnlyList<DiscoverScopeV1> All { get; } =
        [
            Scope("movies", MediaType.Movie, null, DiscoverFeedType.Trending, DiscoverFeedType.New, DiscoverFeedType.Top, DiscoverFeedType.Upcoming),
            Scope("series", MediaType.Series, null, DiscoverFeedType.Trending, DiscoverFeedType.New, DiscoverFeedType.Top, DiscoverFeedType.Upcoming),
            Scope("anime", MediaType.Series, MediaSubtype.Anime, DiscoverFeedType.Season, DiscoverFeedType.Trending, DiscoverFeedType.NextSeason, DiscoverFeedType.Popular, DiscoverFeedType.Top100),
            Scope("lightnovels", MediaType.Book, MediaSubtype.LightNovel, DiscoverFeedType.Trending, DiscoverFeedType.New, DiscoverFeedType.Popular, DiscoverFeedType.Top100),
            Scope("books", MediaType.Book, null, DiscoverFeedType.Trending, DiscoverFeedType.New, DiscoverFeedType.Popular, DiscoverFeedType.Classics),
            Scope("manga", MediaType.Book, MediaSubtype.Manga, DiscoverFeedType.Trending, DiscoverFeedType.New, DiscoverFeedType.Popular, DiscoverFeedType.Manhwa, DiscoverFeedType.Top100),
            Scope("music", MediaType.Music, null, DiscoverFeedType.New, DiscoverFeedType.Popular),
            Scope("games", MediaType.Game, null, DiscoverFeedType.Popular, DiscoverFeedType.New, DiscoverFeedType.Top, DiscoverFeedType.Upcoming, DiscoverFeedType.Retro)
        ];

        public static bool IsCatalog(MediaType type, MediaSubtype? subtype) => subtype == MediaSubtype.Anime || type is not (MediaType.Movie or MediaType.Series);

        public static bool IsAniList(MediaSubtype? subtype) => subtype is MediaSubtype.Anime or MediaSubtype.Manga or MediaSubtype.LightNovel;

        public static string Namespace(DiscoverScopeV1 scope) => IsAniList(scope.MediaSubtypeId)
            ? "anilist"
            : scope.MediaTypeId switch
            {
                MediaType.Movie => "tmdb_movie",
                MediaType.Series => "tmdb_tv",
                MediaType.Book => "openlibrary",
                MediaType.Music => "musicbrainz",
                _ => "igdb"
            };

        // A list's own order, as AniList opens it; this season's anime by what is trending now.
        public static DiscoverSort OwnSort(DiscoverFeedType feed) => feed switch
        {
            DiscoverFeedType.Trending or DiscoverFeedType.Season => DiscoverSort.Trending,
            DiscoverFeedType.Top or DiscoverFeedType.Top100 => DiscoverSort.Score,
            DiscoverFeedType.New => DiscoverSort.Released,
            _ => DiscoverSort.Popularity
        };

        // AniList's trending lists in their own order stay its kept lists, also over a catalog read whole: that catalog holds no trend and folds a new season of a
        // series into the series. The refresh keeps these lists (ExternalFeedLogic names them as feeds 1 and 5 of AniList).
        public static bool IsProviderOrdered(MediaSubtype? subtype, DiscoverFeedType feed, DiscoverSort? sort) =>
            sort is null && IsAniList(subtype) && OwnSort(feed) == DiscoverSort.Trending;

        // The hundred best rated are five pages.
        public const int Top100Pages = 5;

        // AniList's seasons by quarter: winter begins the year; the next season may begin the next year.
        public static (short Season, short Year) Season(DateOnly day, int ahead)
        {
            var quarter = (day.Year * 4) + ((day.Month - 1) / 3) + ahead;
            return ((short)((quarter % 4) + 1), (short)(quarter / 4));
        }

        public static string SeasonName(short season) => season switch
        {
            1 => "WINTER",
            2 => "SPRING",
            3 => "SUMMER",
            _ => "FALL"
        };

        public static short? SeasonNumber(string? name) => name switch
        {
            "WINTER" => 1,
            "SPRING" => 2,
            "SUMMER" => 3,
            "FALL" => 4,
            _ => null
        };

        private static DiscoverScopeV1 Scope(string slug, MediaType type, MediaSubtype? subtype, params DiscoverFeedType[] feeds) =>
            new(slug, type, subtype, IsCatalog(type, subtype), feeds, [.. feeds.Select(OwnSort)], IsAniList(subtype) ? [.. AniListSorts] : []);
    }
}
