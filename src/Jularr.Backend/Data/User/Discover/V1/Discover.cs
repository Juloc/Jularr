using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Provider;
using Jularr.Backend.Data.Fields.Reading;

namespace Jularr.Backend.Data.User.Discover.V1
{
    public sealed class DiscoverParametersV1 : BaseParameters
    {
    }

    // One Discover scope: its address, the type it lists, whether a catalog other than TMDB serves it, its feeds and the orders its lists can take.
    public sealed class DiscoverScopeV1 : BaseResponse
    {
        public DiscoverScopeV1(string slug, MediaType mediaTypeId, MediaSubtype? mediaSubtypeId, bool isCatalog, DiscoverFeedType[] feeds, DiscoverSort[] feedSorts, DiscoverSort[] sorts)
        {
            FeedSorts = feedSorts;
            Sorts = sorts;
            Slug = slug;
            MediaTypeId = mediaTypeId;
            MediaSubtypeId = mediaSubtypeId;
            IsCatalog = isCatalog;
            Feeds = feeds;
        }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.ScopeSlug))]
        public string Slug { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeId))]
        public MediaSubtype? MediaSubtypeId { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.IsCatalog))]
        public bool IsCatalog { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.DiscoverFeedTypeIds))]
        public DiscoverFeedType[] Feeds { get; }

        // Each feed's own order, in the order of the feeds.
        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.DiscoverSortIds))]
        public DiscoverSort[] FeedSorts { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.DiscoverSortIds))]
        public DiscoverSort[] Sorts { get; }
    }

    public sealed class ReadDiscoverFeedDataV1 : BaseData
    {
        public ReadDiscoverFeedDataV1(MediaType mediaTypeId, DiscoverFeedType discoverFeedTypeId, int page = 1, DiscoverSort? discoverSortId = null)
        {
            DiscoverSortId = discoverSortId;
            MediaTypeId = mediaTypeId;
            DiscoverFeedTypeId = discoverFeedTypeId;
            Page = page;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.DiscoverFeedTypeId))]
        public DiscoverFeedType DiscoverFeedTypeId { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.Page))]
        public int Page { get; }

        // None keeps the list's own order.
        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.DiscoverSortId), false)]
        public DiscoverSort? DiscoverSortId { get; }
    }

    // The shelves of one scope, or of every listed scope without one; only the named lists, or all of them without any.
    public sealed class ReadDiscoverShelvesDataV1 : BaseData
    {
        public ReadDiscoverShelvesDataV1(string? scopeSlug = null, DiscoverFeedType[]? discoverFeedTypeIds = null)
        {
            ScopeSlug = scopeSlug;
            DiscoverFeedTypeIds = discoverFeedTypeIds;
        }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.ScopeSlug), false)]
        public string? ScopeSlug { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.DiscoverFeedTypeIds), false)]
        public DiscoverFeedType[]? DiscoverFeedTypeIds { get; }
    }

    // A shelf answered from a whole catalog: films and series as Items, the other catalogs' titles as CatalogItems.
    public sealed class DiscoverShelfV1 : BaseResponse
    {
        public DiscoverShelfV1(string scopeSlug, DiscoverFeedType discoverFeedTypeId, IReadOnlyList<DiscoverItemV1> items, IReadOnlyList<DiscoverCatalogItemV1> catalogItems)
        {
            ScopeSlug = scopeSlug;
            DiscoverFeedTypeId = discoverFeedTypeId;
            Items = items;
            CatalogItems = catalogItems;
        }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.ScopeSlug))]
        public string ScopeSlug { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.DiscoverFeedTypeId))]
        public DiscoverFeedType DiscoverFeedTypeId { get; }

        public IReadOnlyList<DiscoverItemV1> Items { get; }

        public IReadOnlyList<DiscoverCatalogItemV1> CatalogItems { get; }
    }

    // The profile's own rows of these types: titles that fit its taste, then a row per genre it likes.
    public sealed class ReadDiscoverTasteDataV1 : BaseData
    {
        public ReadDiscoverTasteDataV1(string[] scopeSlugs, bool ofEachType = false)
        {
            ScopeSlugs = scopeSlugs;
            OfEachType = ofEachType;
        }

        // The genres each type has for itself, more of them, instead of the ones the profile likes over all types.
        public bool OfEachType { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.ScopeSlugs))]
        public string[] ScopeSlugs { get; }
    }

    // One type's part of a profile's own row: "for you" without a genre, else the row of the genre; films and series as Items, the others as CatalogItems.
    public sealed class DiscoverTasteShelfV1 : BaseResponse
    {
        public DiscoverTasteShelfV1(Genre? genreId, string scopeSlug, IReadOnlyList<DiscoverItemV1> items, IReadOnlyList<DiscoverCatalogItemV1> catalogItems)
        {
            GenreId = genreId;
            ScopeSlug = scopeSlug;
            Items = items;
            CatalogItems = catalogItems;
        }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.TasteGenreId))]
        public Genre? GenreId { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.ScopeSlug))]
        public string ScopeSlug { get; }

        public IReadOnlyList<DiscoverItemV1> Items { get; }

        public IReadOnlyList<DiscoverCatalogItemV1> CatalogItems { get; }
    }

    // A title the profile finished and the titles that go with it, in their order.
    public sealed class DiscoverSeedV1 : BaseResponse
    {
        public DiscoverSeedV1(long workId, long[] workIds)
        {
            WorkId = workId;
            WorkIds = workIds;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(ExternalWorkFields), nameof(ExternalWorkFields.WorkIds))]
        public long[] WorkIds { get; }
    }

    public sealed class SuggestDiscoverDataV1 : BaseData
    {
        public SuggestDiscoverDataV1(string query, string? scopeSlug = null)
        {
            Query = query;
            ScopeSlug = scopeSlug;
        }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Query))]
        public string Query { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.ScopeSlug), false)]
        public string? ScopeSlug { get; }
    }

    // A title found while typing, in the scope it opens in.
    public sealed class DiscoverSuggestionV1 : BaseResponse
    {
        public DiscoverSuggestionV1(string scopeSlug, string @namespace, string externalId, string title, int? releaseYear, string? posterUrl, long workId, MediaStateType? mediaStateTypeId,
            string? genre, decimal? rating)
        {
            ScopeSlug = scopeSlug;
            Namespace = @namespace;
            ExternalId = externalId;
            Title = title;
            ReleaseYear = releaseYear;
            PosterUrl = posterUrl;
            WorkId = workId;
            MediaStateTypeId = mediaStateTypeId;
            Genre = genre;
            Rating = rating;
        }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.ScopeSlug))]
        public string ScopeSlug { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Namespace))]
        public string Namespace { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ExternalId))]
        public string ExternalId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string Title { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear))]
        public int? ReleaseYear { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ImageUrl))]
        public string? PosterUrl { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.MediaStateTypeId), false)]
        public MediaStateType? MediaStateTypeId { get; }

        [DataField(typeof(WorkManagementFields), nameof(WorkManagementFields.Genres), false)]
        public string? Genre { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Rating))]
        public decimal? Rating { get; }
    }

    public sealed class SearchDiscoverDataV1 : BaseData
    {
        public SearchDiscoverDataV1(string query, MediaType? mediaTypeId = null, int page = 1, bool needsProvider = false)
        {
            Query = query;
            MediaTypeId = mediaTypeId;
            Page = page;
            NeedsProvider = needsProvider;
        }

        // The answer is an error when the provider does not answer, never the local titles alone.
        public bool NeedsProvider { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Query))]
        public string Query { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId), false)]
        public MediaType? MediaTypeId { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.Page))]
        public int Page { get; }
    }

    // Books, Manga, Light Novels, music and games come from their own catalogs.
    public sealed class SearchDiscoverCatalogDataV1 : BaseData
    {
        public SearchDiscoverCatalogDataV1(MediaType mediaTypeId, string query, MediaSubtype? mediaSubtypeId = null)
        {
            MediaTypeId = mediaTypeId;
            Query = query;
            MediaSubtypeId = mediaSubtypeId;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Query))]
        public string Query { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeId))]
        public MediaSubtype? MediaSubtypeId { get; }
    }

    // A catalog title as the Work it is; an anime season is its series, opened at that season.
    public sealed class DiscoverCatalogItemV1 : BaseResponse
    {
        public DiscoverCatalogItemV1(string @namespace, string externalId, string title, int? releaseYear, string? author, long workId, string? posterUrl, decimal? rating, MediaStateType mediaStateTypeId,
            int? seasonNumber = null, CatalogFormat? catalogFormatId = null, bool hasGermanDub = false)
        {
            HasGermanDub = hasGermanDub;
            PosterUrl = posterUrl;
            Rating = rating;
            MediaStateTypeId = mediaStateTypeId;
            CatalogFormatId = catalogFormatId;
            Namespace = @namespace;
            ExternalId = externalId;
            Title = title;
            ReleaseYear = releaseYear;
            Author = author;
            WorkId = workId;
            SeasonNumber = seasonNumber;
        }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Namespace))]
        public string Namespace { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ExternalId))]
        public string ExternalId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string Title { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear))]
        public int? ReleaseYear { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Author))]
        public string? Author { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ImageUrl))]
        public string? PosterUrl { get; }

        // The catalog's rating on a scale of ten; null while it has none.
        [DataField(typeof(WorkFields), nameof(WorkFields.Rating))]
        public decimal? Rating { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.MediaStateTypeId))]
        public MediaStateType MediaStateTypeId { get; }

        // The season of the series an anime entry is.
        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.SeasonNumber), false)]
        public int? SeasonNumber { get; }

        // The catalog's format (TV, film, OVA, manga, one-shot, light novel …), when it names one.
        [DataField(typeof(WorkFields), nameof(WorkFields.CatalogFormatId))]
        public CatalogFormat? CatalogFormatId { get; }

        // An anime (at its season) MyDubList names with a German dub.
        [DataField(typeof(AnimeMappingFields), nameof(AnimeMappingFields.HasGermanDub))]
        public bool HasGermanDub { get; }
    }

    public sealed class ReadDiscoverCatalogFeedDataV1 : BaseData
    {
        public ReadDiscoverCatalogFeedDataV1(MediaType mediaTypeId, DiscoverFeedType discoverFeedTypeId, MediaSubtype? mediaSubtypeId = null, int page = 1, DiscoverSort? discoverSortId = null)
        {
            DiscoverSortId = discoverSortId;
            MediaTypeId = mediaTypeId;
            DiscoverFeedTypeId = discoverFeedTypeId;
            MediaSubtypeId = mediaSubtypeId;
            Page = page;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.DiscoverFeedTypeId))]
        public DiscoverFeedType DiscoverFeedTypeId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeId))]
        public MediaSubtype? MediaSubtypeId { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.Page))]
        public int Page { get; }

        // None keeps the list's own order.
        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.DiscoverSortId), false)]
        public DiscoverSort? DiscoverSortId { get; }
    }

    // A film or series of a list as the Work it is.
    public sealed class DiscoverItemV1 : BaseResponse
    {
        public DiscoverItemV1(MediaType mediaTypeId, int? tmdbId, long workId, string title, int? releaseYear, string? overview, string? posterUrl, string? backdropUrl,
            MediaStateType mediaStateTypeId, string? plexUrl, decimal? rating)
        {
            Rating = rating;
            MediaTypeId = mediaTypeId;
            TmdbId = tmdbId;
            PlexUrl = plexUrl;
            WorkId = workId;
            Title = title;
            ReleaseYear = releaseYear;
            Overview = overview;
            PosterUrl = posterUrl;
            BackdropUrl = backdropUrl;
            MediaStateTypeId = mediaStateTypeId;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.TmdbId), false)]
        public int? TmdbId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string Title { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear))]
        public int? ReleaseYear { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Overview))]
        public string? Overview { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ImageUrl))]
        public string? PosterUrl { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ImageUrl))]
        public string? BackdropUrl { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.MediaStateTypeId))]
        public MediaStateType MediaStateTypeId { get; }

        // Opens the title on the connected Plex server.
        [DataField(typeof(PlexFields), nameof(PlexFields.Url))]
        public string? PlexUrl { get; }

        // The catalog's rating on a scale of ten; null while it has none.
        [DataField(typeof(WorkFields), nameof(WorkFields.Rating))]
        public decimal? Rating { get; }
    }

    public sealed class ReadContinueParametersV1 : BaseParameters
    {
        public ReadContinueParametersV1(MediaType[]? mediaTypeIds = null, MediaSubtype[]? mediaSubtypeIds = null)
        {
            MediaTypeIds = mediaTypeIds ?? [];
            MediaSubtypeIds = mediaSubtypeIds ?? [];
        }

        // As in the library: a type lists its Works without subtype, a subtype lists that subtype across types; none lists everything.
        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeIds))]
        public MediaType[] MediaTypeIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeIds))]
        public MediaSubtype[] MediaSubtypeIds { get; }
    }

    public sealed class ContinueItemV1 : BaseResponse
    {
        public ContinueItemV1(long workId, long mediaAssetId, MediaType mediaTypeId, MediaSubtype? mediaSubtypeId, string title, int? releaseYear, string? posterUrl, WorkUnitType? workUnitTypeId,
            decimal? unitNumber, decimal? parentUnitNumber, long positionMs, long? durationMs, decimal? progression, MediaAssetType mediaAssetTypeId, long? workUnitId, bool isWatchlisted)
        {
            WorkUnitId = workUnitId;
            IsWatchlisted = isWatchlisted;
            MediaSubtypeId = mediaSubtypeId;
            ReleaseYear = releaseYear;
            Progression = progression;
            MediaAssetTypeId = mediaAssetTypeId;
            WorkId = workId;
            MediaAssetId = mediaAssetId;
            MediaTypeId = mediaTypeId;
            Title = title;
            PosterUrl = posterUrl;
            WorkUnitTypeId = workUnitTypeId;
            UnitNumber = unitNumber;
            ParentUnitNumber = parentUnitNumber;
            PositionMs = positionMs;
            DurationMs = durationMs;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeId))]
        public MediaSubtype? MediaSubtypeId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string Title { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear))]
        public int? ReleaseYear { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ImageUrl))]
        public string? PosterUrl { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitTypeId), false)]
        public WorkUnitType? WorkUnitTypeId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitNumber), false)]
        public decimal? UnitNumber { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitNumber), false)]
        public decimal? ParentUnitNumber { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.PositionMs))]
        public long PositionMs { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.DurationMs))]
        public long? DurationMs { get; }

        // Read share of a book or comic.
        [DataField(typeof(ReadingFields), nameof(ReadingFields.Progression), false)]
        public decimal? Progression { get; }

        // Books continue in the reader.
        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.MediaAssetTypeId))]
        public MediaAssetType MediaAssetTypeId { get; }

        // The episode, volume or track the profile stands at; none for a film or a book that is one piece.
        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitId), false)]
        public long? WorkUnitId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.IsWatchlisted))]
        public bool IsWatchlisted { get; }
    }
}
