using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.User.Calendar.V1
{
    public sealed class ReadCalendarParametersV1 : BaseParameters
    {
        public ReadCalendarParametersV1(DateOnly from, int days)
        {
            From = from;
            Days = days;
        }

        [DataField(typeof(CalendarFields), nameof(CalendarFields.Day))]
        public DateOnly From { get; }

        [DataField(typeof(CalendarFields), nameof(CalendarFields.Days))]
        public int Days { get; }
    }

    public sealed class CalendarEntryV1 : BaseResponse
    {
        public CalendarEntryV1(DateOnly day, long workId, MediaType mediaTypeId, MediaSubtype? mediaSubtypeId, string title, string? posterUrl, WorkUnitType? workUnitTypeId, decimal? unitNumber, decimal? parentUnitNumber,
            string? unitTitle, bool isAvailable, bool isWatchlisted, bool isRequested, bool isMonitored,
            long? mediaAssetId, MediaAssetType? mediaAssetTypeId, string[] audioLanguages, string[] subtitleLanguages)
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
    }
}
