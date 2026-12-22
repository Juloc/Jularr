using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Playback;
using Jularr.Backend.Data.Fields.Reading;

namespace Jularr.Backend.Data.User.Media.V1
{
    // A volume, a chapter or a track of a title: what opens, how far this profile is and its state. Episodes are WorkEpisodeV1.
    public sealed class WorkUnitItemV1 : BaseResponse
    {
        public WorkUnitItemV1(long id, WorkUnitType workUnitTypeId, decimal number, decimal? parentUnitNumber, int? discNumber, string? title, string? overview, string? imageUrl, DateOnly? releasedOn,
            long? mediaAssetId, MediaAssetType? mediaAssetTypeId, long? resumePositionMs, long? durationMs, decimal? progression, bool isCompleted, MediaStateType mediaStateTypeId, bool isUpcoming)
        {
            Id = id;
            WorkUnitTypeId = workUnitTypeId;
            Number = number;
            ParentUnitNumber = parentUnitNumber;
            DiscNumber = discNumber;
            Title = title;
            Overview = overview;
            ImageUrl = imageUrl;
            ReleasedOn = releasedOn;
            MediaAssetId = mediaAssetId;
            MediaAssetTypeId = mediaAssetTypeId;
            ResumePositionMs = resumePositionMs;
            DurationMs = durationMs;
            Progression = progression;
            IsCompleted = isCompleted;
            MediaStateTypeId = mediaStateTypeId;
            IsUpcoming = isUpcoming;
        }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.Id))]
        public long Id { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitTypeId))]
        public WorkUnitType WorkUnitTypeId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitNumber))]
        public decimal Number { get; }

        // The volume of a chapter.
        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitNumber), false)]
        public decimal? ParentUnitNumber { get; }

        [DataField(typeof(WorkManagementFields), nameof(WorkManagementFields.DiscNumber))]
        public int? DiscNumber { get; }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.Title))]
        public string? Title { get; }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.Overview))]
        public string? Overview { get; }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.ImageUrl))]
        public string? ImageUrl { get; }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.ReleasedOn))]
        public DateOnly? ReleasedOn { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id), false)]
        public long? MediaAssetId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.MediaAssetTypeId), false)]
        public MediaAssetType? MediaAssetTypeId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs), false)]
        public long? ResumePositionMs { get; }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.DurationMs))]
        public long? DurationMs { get; }

        // The share of a volume or chapter that was read (0 to 1).
        [DataField(typeof(ReadingFields), nameof(ReadingFields.Progression), false)]
        public decimal? Progression { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsCompleted))]
        public bool IsCompleted { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.MediaStateTypeId))]
        public MediaStateType MediaStateTypeId { get; }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.IsUpcoming))]
        public bool IsUpcoming { get; }
    }

    // What the files of a title are here: the languages heard and shown over all of them, the best picture, and the languages of its text editions.
    public sealed class WorkLanguagesV1 : BaseResponse
    {
        public WorkLanguagesV1(string[] audioLanguages, string[] subtitleLanguages, string[] editionLanguages, int? height)
        {
            AudioLanguages = audioLanguages;
            SubtitleLanguages = subtitleLanguages;
            EditionLanguages = editionLanguages;
            Height = height;
        }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Languages))]
        public string[] AudioLanguages { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Languages))]
        public string[] SubtitleLanguages { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Languages))]
        public string[] EditionLanguages { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Height))]
        public int? Height { get; }
    }

    // What a profile marks as watched, read or heard: the whole title (no unit), one unit, or a unit with every one of its kind before it (a special only with the specials before it).
    public sealed class MarkWorkDataV1 : BaseData
    {
        public MarkWorkDataV1(long? workUnitId = null, bool isUpTo = false)
        {
            WorkUnitId = workUnitId;
            IsUpTo = isUpTo;
        }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.Id), false)]
        public long? WorkUnitId { get; }

        [DataField(typeof(ProgressFields), nameof(ProgressFields.IsUpTo))]
        public bool IsUpTo { get; }
    }

    // When it was marked, and the place in what the profile was in the middle of: all that taking the mark back needs.
    public sealed class WorkMarkV1 : BaseResponse
    {
        public WorkMarkV1(DateTime markedAt, bool hadStarted, long? startedUnitId, long? startedPositionMs, decimal? startedProgression)
        {
            MarkedAt = markedAt;
            HadStarted = hadStarted;
            StartedUnitId = startedUnitId;
            StartedPositionMs = startedPositionMs;
            StartedProgression = startedProgression;
        }

        [DataField(typeof(ProgressFields), nameof(ProgressFields.MarkedAt))]
        public DateTime MarkedAt { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsStarted))]
        public bool HadStarted { get; }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.Id), false)]
        public long? StartedUnitId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs), false)]
        public long? StartedPositionMs { get; }

        [DataField(typeof(ReadingFields), nameof(ReadingFields.Progression), false)]
        public decimal? StartedProgression { get; }
    }

    public sealed class UndoWorkMarkDataV1 : BaseData
    {
        public UndoWorkMarkDataV1(DateTime markedAt, bool hadStarted = false, long? startedUnitId = null, long? startedPositionMs = null, decimal? startedProgression = null)
        {
            MarkedAt = markedAt;
            HadStarted = hadStarted;
            StartedUnitId = startedUnitId;
            StartedPositionMs = startedPositionMs;
            StartedProgression = startedProgression;
        }

        [DataField(typeof(ProgressFields), nameof(ProgressFields.MarkedAt))]
        public DateTime MarkedAt { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsStarted))]
        public bool HadStarted { get; }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.Id), false)]
        public long? StartedUnitId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs), false)]
        public long? StartedPositionMs { get; }

        [DataField(typeof(ReadingFields), nameof(ReadingFields.Progression), false)]
        public decimal? StartedProgression { get; }
    }
}
