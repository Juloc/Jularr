using System.Text.Json.Serialization;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Reading;

namespace Jularr.Backend.Data.User.Library.V1
{
    public sealed class ReadLibraryParametersV1 : BaseParameters
    {
        public ReadLibraryParametersV1(MediaType[]? mediaTypeIds = null, string? query = null, LibrarySortType librarySortTypeId = LibrarySortType.RecentlyAdded, int page = 1, int pageSize = 48,
            MediaSubtype[]? mediaSubtypeIds = null, int? releaseYearFrom = null, int? releaseYearTo = null, LibraryAvailabilityType[]? availabilityTypeIds = null,
            ProgressStateType? progressStateId = null, string[]? genres = null, string[]? audioLanguages = null, string[]? subtitleLanguages = null, decimal? minimumRating = null,
            string[]? excludedGenres = null, bool includeDetails = false)
        {
            ExcludedGenres = excludedGenres ?? [];
            IncludeDetails = includeDetails;
            MediaTypeIds = mediaTypeIds ?? [];
            MediaSubtypeIds = mediaSubtypeIds ?? [];
            ReleaseYearFrom = releaseYearFrom;
            ReleaseYearTo = releaseYearTo;
            Query = query;
            LibrarySortTypeId = librarySortTypeId;
            Page = page;
            PageSize = pageSize;
            AvailabilityTypeIds = availabilityTypeIds is { Length: > 0 } ? availabilityTypeIds : [LibraryAvailabilityType.Available];
            ProgressStateId = progressStateId;
            Genres = genres ?? [];
            AudioLanguages = audioLanguages ?? [];
            SubtitleLanguages = subtitleLanguages ?? [];
            MinimumRating = minimumRating;
        }

        // A type lists its Works without subtype, a subtype lists that subtype across types; none lists everything.
        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeIds))]
        public MediaType[] MediaTypeIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeIds))]
        public MediaSubtype[] MediaSubtypeIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear), false)]
        public int? ReleaseYearFrom { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear), false)]
        public int? ReleaseYearTo { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Query), false)]
        public string? Query { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.LibrarySortTypeId))]
        public LibrarySortType LibrarySortTypeId { get; }

        [DataField(typeof(LibraryFilterFields), nameof(LibraryFilterFields.AvailabilityTypeIds))]
        public LibraryAvailabilityType[] AvailabilityTypeIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ProgressStateId), false)]
        public ProgressStateType? ProgressStateId { get; }

        [DataField(typeof(LibraryFilterFields), nameof(LibraryFilterFields.Genres))]
        public string[] Genres { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Languages))]
        public string[] AudioLanguages { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Languages))]
        public string[] SubtitleLanguages { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Rating), false)]
        public decimal? MinimumRating { get; }

        // Titles with one of these genres are left out.
        [DataField(typeof(LibraryFilterFields), nameof(LibraryFilterFields.Genres))]
        public string[] ExcludedGenres { get; }

        // Fills the detail fields of the items; off, they are absent from the answer.
        public bool IncludeDetails { get; }

        public int Page { get; }
        public int PageSize { get; }
    }

    public sealed class LibraryFilterOptionsV1 : BaseResponse
    {
        public LibraryFilterOptionsV1(string[] genres, string[] audioLanguages, string[] subtitleLanguages)
        {
            Genres = genres;
            AudioLanguages = audioLanguages;
            SubtitleLanguages = subtitleLanguages;
        }

        [DataField(typeof(LibraryFilterFields), nameof(LibraryFilterFields.Genres))]
        public string[] Genres { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Languages))]
        public string[] AudioLanguages { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Languages))]
        public string[] SubtitleLanguages { get; }
    }

    public class LibraryItemV1 : BaseResponse
    {
        [JsonConstructor]
        public LibraryItemV1(long id, MediaType mediaTypeId, MediaSubtype? mediaSubtypeId, string title, int? releaseYear, string? posterUrl, decimal? rating, MediaStateType mediaStateTypeId, bool isWatchlisted,
            MediaAvailabilityState availabilityStateId, int availableUnits, int monitoredUnits, string[] audioLanguages, string[] subtitleLanguages, string[] readingLanguages, ProgressStateType progressStateId, int progressPercent,
            string? overview, string[]? genres, int? runtimeMinutes, int? seasonCount, int? unitCount, DateTime? addedAt, long? playAssetId, MediaAssetType? playAssetTypeId, WorkUnitType? playUnitTypeId,
            decimal? playUnitNumber, decimal? playParentUnitNumber, long? positionMs, long? durationMs, decimal? progression)
            : this(id, mediaTypeId, mediaSubtypeId, title, releaseYear, posterUrl, rating, mediaStateTypeId, isWatchlisted, availabilityStateId, availableUnits, monitoredUnits, audioLanguages, subtitleLanguages,
                readingLanguages, progressStateId, progressPercent)
        {
            Overview = overview;
            Genres = genres;
            RuntimeMinutes = runtimeMinutes;
            SeasonCount = seasonCount;
            UnitCount = unitCount;
            AddedAt = addedAt;
            PlayAssetId = playAssetId;
            PlayAssetTypeId = playAssetTypeId;
            PlayUnitTypeId = playUnitTypeId;
            PlayUnitNumber = playUnitNumber;
            PlayParentUnitNumber = playParentUnitNumber;
            PositionMs = positionMs;
            DurationMs = durationMs;
            Progression = progression;
        }

        public LibraryItemV1(long id, MediaType mediaTypeId, MediaSubtype? mediaSubtypeId, string title, int? releaseYear, string? posterUrl, decimal? rating, MediaStateType mediaStateTypeId, bool isWatchlisted,
            MediaAvailabilityState availabilityStateId, int availableUnits, int monitoredUnits, string[] audioLanguages, string[] subtitleLanguages, string[] readingLanguages, ProgressStateType progressStateId, int progressPercent)
        {
            Id = id;
            MediaTypeId = mediaTypeId;
            MediaSubtypeId = mediaSubtypeId;
            Title = title;
            ReleaseYear = releaseYear;
            PosterUrl = posterUrl;
            Rating = rating;
            MediaStateTypeId = mediaStateTypeId;
            IsWatchlisted = isWatchlisted;
            AvailabilityStateId = availabilityStateId;
            AvailableUnits = availableUnits;
            MonitoredUnits = monitoredUnits;
            AudioLanguages = audioLanguages;
            SubtitleLanguages = subtitleLanguages;
            ReadingLanguages = readingLanguages;
            ProgressStateId = progressStateId;
            ProgressPercent = progressPercent;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long Id { get; }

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

        // The catalog's rating on a scale of ten; null while no catalog entry of the title has one.
        [DataField(typeof(WorkFields), nameof(WorkFields.Rating))]
        public decimal? Rating { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.MediaStateTypeId))]
        public MediaStateType MediaStateTypeId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.IsWatchlisted))]
        public bool IsWatchlisted { get; }

        // What the title offers the profile: the library, its acquisition and the audio language.
        [DataField(typeof(WorkFields), nameof(WorkFields.AvailabilityStateId))]
        public MediaAvailabilityState AvailabilityStateId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.AvailableUnits))]
        public int AvailableUnits { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MonitoredUnits))]
        public int MonitoredUnits { get; }

        // The languages of the tracks that are really there.
        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Languages))]
        public string[] AudioLanguages { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Languages))]
        public string[] SubtitleLanguages { get; }

        // The languages of the books that are there ("de"); a book has no tracks.
        public string[] ReadingLanguages { get; }

        // Where the profile stands with the title; the percentage is of its units or of its position.
        [DataField(typeof(WorkFields), nameof(WorkFields.ProgressStateId))]
        public ProgressStateType ProgressStateId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ProgressPercent))]
        public int ProgressPercent { get; }

        // The details below are filled only when asked for (IncludeDetails), and each only when the title has it.
        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.Overview), false)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Overview { get; }

        [DataField(typeof(LibraryFilterFields), nameof(LibraryFilterFields.Genres), false)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string[]? Genres { get; }

        // A film's length, or that of the episode that plays.
        [DataField(typeof(WorkFields), nameof(WorkFields.RuntimeMinutes), false)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? RuntimeMinutes { get; }

        // Seasons and episodes, volumes or tracks as the catalog knows them; specials are not counted.
        [DataField(typeof(WorkFields), nameof(WorkFields.SeasonCount), false)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? SeasonCount { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.UnitCount), false)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? UnitCount { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.AddedAt), false)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public DateTime? AddedAt { get; }

        // The file that plays or is read now: the started one, else the first unwatched one.
        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id), false)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public long? PlayAssetId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.MediaAssetTypeId), false)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public MediaAssetType? PlayAssetTypeId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitTypeId), false)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public WorkUnitType? PlayUnitTypeId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitNumber), false)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public decimal? PlayUnitNumber { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitNumber), false)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public decimal? PlayParentUnitNumber { get; }

        // Where that file was left, when it is started.
        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.PositionMs), false)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public long? PositionMs { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.DurationMs), false)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public long? DurationMs { get; }

        [DataField(typeof(ReadingFields), nameof(ReadingFields.Progression), false)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public decimal? Progression { get; }
    }
}
