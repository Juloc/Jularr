using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Account;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Playback;
using Jularr.Backend.Data.Fields.Profile;

namespace Jularr.Backend.Data.Logic.Playback
{
    // One report of where a profile stands in a video. Without the two times it is a report of now (a playback session); with them it was
    // watched earlier, on a device that had no network then.
    internal sealed class MediaProgressData : BaseData
    {
        public MediaProgressData(long id, long profileId, long positionMs, long? durationMs, bool isCompleted, DateTime? watchedAt = null, DateTime? sentAt = null)
        {
            Id = id;
            ProfileId = profileId;
            PositionMs = positionMs;
            DurationMs = durationMs;
            IsCompleted = isCompleted;
            WatchedAt = watchedAt;
            SentAt = sentAt;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long Id { get; }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs))]
        public long PositionMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.DurationMs))]
        public long? DurationMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsCompleted))]
        public bool IsCompleted { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.WatchedAt), false)]
        public DateTime? WatchedAt { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.SentAt), false)]
        public DateTime? SentAt { get; }
    }

    // When the written progress counts as watched.
    internal sealed class MediaProgressSavedData : BaseData
    {
        public MediaProgressSavedData(DateTime updatedAt)
        {
            UpdatedAt = updatedAt;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.WatchedAt))]
        public DateTime UpdatedAt { get; }
    }
}
