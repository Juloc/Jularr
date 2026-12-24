using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.User.Calendar.V1
{
    public sealed class ReadCalendarParametersV1 : BaseParameters
    {
        public ReadCalendarParametersV1(DateOnly from, int days, string? timeZone = null)
        {
            From = from;
            Days = days;
            TimeZone = timeZone;
        }

        [DataField(typeof(CalendarFields), nameof(CalendarFields.Day))]
        public DateOnly From { get; }

        [DataField(typeof(CalendarFields), nameof(CalendarFields.Days))]
        public int Days { get; }

        // With a time zone a release with a known moment stands on that zone's day of it; without one every release stands on the day its provider names.
        [DataField(typeof(CalendarFields), nameof(CalendarFields.TimeZone))]
        public string? TimeZone { get; }
    }

    public sealed class CalendarEntryV1 : BaseResponse
    {
        public CalendarEntryV1(DateOnly day, long workId, MediaType mediaTypeId, MediaSubtype? mediaSubtypeId, string title, string? posterUrl, WorkUnitType? workUnitTypeId, decimal? unitNumber, decimal? parentUnitNumber,
            string? unitTitle, bool isAvailable, bool isWatchlisted, bool isRequested, bool isMonitored,
            long? mediaAssetId, MediaAssetType? mediaAssetTypeId, string[] audioLanguages, string[] subtitleLanguages, DateTime? releasedAt = null, string? backdropUrl = null)
        {
            Day = day;
            WorkId = workId;
            MediaTypeId = mediaTypeId;
            MediaSubtypeId = mediaSubtypeId;
            Title = title;
            PosterUrl = posterUrl;
            WorkUnitTypeId = workUnitTypeId;
            UnitNumber = unitNumber;
            ParentUnitNumber = parentUnitNumber;
            UnitTitle = unitTitle;
            IsAvailable = isAvailable;
            IsWatchlisted = isWatchlisted;
            IsRequested = isRequested;
            IsMonitored = isMonitored;
            MediaAssetId = mediaAssetId;
            MediaAssetTypeId = mediaAssetTypeId;
            AudioLanguages = audioLanguages;
            SubtitleLanguages = subtitleLanguages;
            ReleasedAt = releasedAt;
            BackdropUrl = backdropUrl;
        }

        [DataField(typeof(CalendarFields), nameof(CalendarFields.Day))]
        public DateOnly Day { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }

        // Anime, Manga or Light novel of a Movie, Series or Book.
        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeId))]
        public MediaSubtype? MediaSubtypeId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string Title { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ImageUrl))]
        public string? PosterUrl { get; }

        // None for a Work released as a whole, such as a movie.
        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitTypeId), false)]
        public WorkUnitType? WorkUnitTypeId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitNumber), false)]
        public decimal? UnitNumber { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitNumber), false)]
        public decimal? ParentUnitNumber { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitTitle))]
        public string? UnitTitle { get; }

        // Already in the library.
        [DataField(typeof(CalendarFields), nameof(CalendarFields.IsAvailable))]
        public bool IsAvailable { get; }

        [DataField(typeof(CalendarFields), nameof(CalendarFields.IsWatchlisted))]
        public bool IsWatchlisted { get; }

        // Requested by the profile.
        [DataField(typeof(CalendarFields), nameof(CalendarFields.IsRequested))]
        public bool IsRequested { get; }

        // Comes by itself once it is out: the release is monitored and the title is searched (not paused).
        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.IsMonitored))]
        public bool IsMonitored { get; }

        // The present file to play or read now; none while the release is missing or its module (Playback, Reading) is off.
        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id), false)]
        public long? MediaAssetId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.MediaAssetTypeId), false)]
        public MediaAssetType? MediaAssetTypeId { get; }

        // The languages of that file.
        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Languages))]
        public string[] AudioLanguages { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Languages))]
        public string[] SubtitleLanguages { get; }

        // The moment of release (UTC); none while only the day is known.
        [DataField(typeof(CalendarFields), nameof(CalendarFields.ReleasedAt))]
        public DateTime? ReleasedAt { get; }

        // A wide picture of the title; none when it has only its cover.
        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ImageUrl))]
        public string? BackdropUrl { get; }
    }

    public sealed class ReadCalendarSeasonParametersV1 : BaseParameters
    {
        public ReadCalendarSeasonParametersV1(DateOnly from, int days, bool includesCatalog, string? timeZone = null)
        {
            From = from;
            Days = days;
            IncludesCatalog = includesCatalog;
            TimeZone = timeZone;
        }

        [DataField(typeof(CalendarFields), nameof(CalendarFields.Day))]
        public DateOnly From { get; }

        [DataField(typeof(CalendarFields), nameof(CalendarFields.SeasonDays))]
        public int Days { get; }

        [DataField(typeof(CalendarFields), nameof(CalendarFields.IncludesCatalog))]
        public bool IncludesCatalog { get; }

        [DataField(typeof(CalendarFields), nameof(CalendarFields.TimeZone))]
        public string? TimeZone { get; }
    }

    // A series with episodes in a season of the year: the day its episodes mostly come out and the next one (the last one when none follows).
    public sealed class CalendarSeasonTitleV1 : BaseResponse
    {
        public CalendarSeasonTitleV1(long workId, MediaSubtype? mediaSubtypeId, string title, string? posterUrl, DateOnly day, DateTime? releasedAt, int releases, int outReleases, int availableReleases, bool isWatchlisted, bool isRequested, bool isMonitored)
        {
            WorkId = workId;
            MediaSubtypeId = mediaSubtypeId;
            Title = title;
            PosterUrl = posterUrl;
            Day = day;
            ReleasedAt = releasedAt;
            Releases = releases;
            OutReleases = outReleases;
            AvailableReleases = availableReleases;
            IsWatchlisted = isWatchlisted;
            IsRequested = isRequested;
            IsMonitored = isMonitored;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeId))]
        public MediaSubtype? MediaSubtypeId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string Title { get; }

        [DataField(typeof(WorkMetadataFields), nameof(WorkMetadataFields.ImageUrl))]
        public string? PosterUrl { get; }

        // Its weekday is the title's weekday.
        [DataField(typeof(CalendarFields), nameof(CalendarFields.Day))]
        public DateOnly Day { get; }

        [DataField(typeof(CalendarFields), nameof(CalendarFields.ReleasedAt))]
        public DateTime? ReleasedAt { get; }

        // Its episodes in the season; 0 for a catalog title that has no episodes here yet.
        [DataField(typeof(CalendarFields), nameof(CalendarFields.Releases))]
        public int Releases { get; }

        // How many of them are out, and how many are in the library.
        [DataField(typeof(CalendarFields), nameof(CalendarFields.OutReleases))]
        public int OutReleases { get; }

        [DataField(typeof(CalendarFields), nameof(CalendarFields.AvailableReleases))]
        public int AvailableReleases { get; }

        [DataField(typeof(CalendarFields), nameof(CalendarFields.IsWatchlisted))]
        public bool IsWatchlisted { get; }

        [DataField(typeof(CalendarFields), nameof(CalendarFields.IsRequested))]
        public bool IsRequested { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.IsMonitored))]
        public bool IsMonitored { get; }
    }
}
