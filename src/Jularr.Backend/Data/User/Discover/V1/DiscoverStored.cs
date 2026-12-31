using System.Text.Json.Serialization;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.User.Library.V1;

namespace Jularr.Backend.Data.User.Discover.V1
{
    // What of the stored titles is wanted: there, open to a request, or asked for by the profile. Several widen the choice.
    public enum DiscoverAvailabilityType : byte
    {
        Available = 1,
        Requestable = 2,
        MyRequests = 3
    }

    // One page of the titles Discover holds, over the given scopes (none: every listed one). A list (Trending, Top or New) narrows to it; no list is everything held.
    // No sort is the list's own order; Reverse turns a chosen sort, and then leaves out the titles without the value it sorts by.
    public sealed class ReadDiscoverStoredDataV1 : BaseData
    {
        public const int PageSize = 50;

        public ReadDiscoverStoredDataV1(string[]? scopeSlugs = null, DiscoverFeedType? discoverFeedTypeId = null, Genre[]? genreIds = null, Genre[]? excludedGenreIds = null,
            int? releaseYearFrom = null, int? releaseYearTo = null, decimal? minimumRating = null, DiscoverAvailabilityType[]? discoverAvailabilityTypeIds = null, string? query = null,
            string[]? audioLanguages = null, string[]? subtitleLanguages = null, ProgressStateType? progressStateId = null, DiscoverSort? discoverSortId = null, bool isReversed = false, int page = 1,
            bool includeDetails = false, long[]? workIds = null)
        {
            ScopeSlugs = scopeSlugs ?? [];
            DiscoverFeedTypeId = discoverFeedTypeId;
            GenreIds = genreIds ?? [];
            ExcludedGenreIds = excludedGenreIds ?? [];
            ReleaseYearFrom = releaseYearFrom;
            ReleaseYearTo = releaseYearTo;
            MinimumRating = minimumRating;
            DiscoverAvailabilityTypeIds = discoverAvailabilityTypeIds ?? [];
            Query = query;
            AudioLanguages = audioLanguages ?? [];
            SubtitleLanguages = subtitleLanguages ?? [];
            ProgressStateId = progressStateId;
            DiscoverSortId = discoverSortId;
            IsReversed = isReversed;
            Page = page;
            IncludeDetails = includeDetails;
            WorkIds = workIds ?? [];
        }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.ScopeSlugs))]
        public string[] ScopeSlugs { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.DiscoverFeedTypeId), false)]
        public DiscoverFeedType? DiscoverFeedTypeId { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.GenreIds))]
        public Genre[] GenreIds { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.GenreIds))]
        public Genre[] ExcludedGenreIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear), false)]
        public int? ReleaseYearFrom { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear), false)]
        public int? ReleaseYearTo { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Rating), false)]
        public decimal? MinimumRating { get; }

        public DiscoverAvailabilityType[] DiscoverAvailabilityTypeIds { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Query), false)]
        public string? Query { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Languages))]
        public string[] AudioLanguages { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Languages))]
        public string[] SubtitleLanguages { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ProgressStateId), false)]
        public ProgressStateType? ProgressStateId { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.DiscoverSortId), false)]
        public DiscoverSort? DiscoverSortId { get; }

        public bool IsReversed { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.Page))]
        public int Page { get; }

        // Also what a row says about a title (the library's details).
        public bool IncludeDetails { get; }

        // Only these titles, also those in no kept list; empty for all of the lists.
        [DataField(typeof(ExternalWorkFields), nameof(ExternalWorkFields.WorkIds))]
        public long[] WorkIds { get; }
    }

    // A title with everything its card shows: the library's card of it and, on top, the backdrop and the genres.
    public sealed class DiscoverStoredItemV1 : LibraryItemV1
    {
        public DiscoverStoredItemV1(long id, MediaType mediaTypeId, MediaSubtype? mediaSubtypeId, string title, int? releaseYear, string? posterUrl, decimal? rating, MediaStateType mediaStateTypeId,
            bool isWatchlisted, MediaAvailabilityState availabilityStateId, int availableUnits, int monitoredUnits, string[] audioLanguages, string[] subtitleLanguages, string[] readingLanguages, ProgressStateType progressStateId,
            int progressPercent, string? backdropUrl, Genre[] genreIds)
            : base(id, mediaTypeId, mediaSubtypeId, title, releaseYear, posterUrl, rating, mediaStateTypeId, isWatchlisted, availabilityStateId, availableUnits, monitoredUnits, audioLanguages,
                subtitleLanguages, readingLanguages, progressStateId, progressPercent)
        {
            BackdropUrl = backdropUrl;
            GenreIds = genreIds;
        }

        [JsonConstructor]
        public DiscoverStoredItemV1(long id, MediaType mediaTypeId, MediaSubtype? mediaSubtypeId, string title, int? releaseYear, string? posterUrl, decimal? rating, MediaStateType mediaStateTypeId,
            bool isWatchlisted, MediaAvailabilityState availabilityStateId, int availableUnits, int monitoredUnits, string[] audioLanguages, string[] subtitleLanguages, string[] readingLanguages, ProgressStateType progressStateId,
            int progressPercent, string? overview, string[]? genres, int? runtimeMinutes, int? seasonCount, int? unitCount, DateTime? addedAt, long? playAssetId, MediaAssetType? playAssetTypeId,
            WorkUnitType? playUnitTypeId, decimal? playUnitNumber, decimal? playParentUnitNumber, long? positionMs, long? durationMs, decimal? progression, string? backdropUrl, Genre[] genreIds)
            : base(id, mediaTypeId, mediaSubtypeId, title, releaseYear, posterUrl, rating, mediaStateTypeId, isWatchlisted, availabilityStateId, availableUnits, monitoredUnits, audioLanguages,
                subtitleLanguages, readingLanguages, progressStateId, progressPercent, overview, genres, runtimeMinutes, seasonCount, unitCount, addedAt, playAssetId, playAssetTypeId, playUnitTypeId, playUnitNumber,
                playParentUnitNumber, positionMs, durationMs, progression)
        {
            BackdropUrl = backdropUrl;
            GenreIds = genreIds;
        }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ImageUrl), false)]
        public string? BackdropUrl { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.GenreIds))]
        public Genre[] GenreIds { get; }
    }

    // The genres the stored titles of the scopes can be narrowed by (none: every listed scope).
    public sealed class ReadDiscoverStoredOptionsDataV1 : BaseData
    {
        public ReadDiscoverStoredOptionsDataV1(string[]? scopeSlugs = null)
        {
            ScopeSlugs = scopeSlugs ?? [];
        }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.ScopeSlugs))]
        public string[] ScopeSlugs { get; }
    }

    public sealed class DiscoverStoredOptionsV1 : BaseResponse
    {
        public DiscoverStoredOptionsV1(Genre[] genreIds)
        {
            GenreIds = genreIds;
        }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.GenreIds))]
        public Genre[] GenreIds { get; }
    }
}
