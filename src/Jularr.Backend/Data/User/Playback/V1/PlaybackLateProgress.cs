using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Playback;

namespace Jularr.Backend.Data.User.Playback.V1
{
    // What was watched without a network. The phone's clock may be wrong, so it names when it was watched and when it is sent, both by its own
    // clock: only the time between them counts, taken from the server's now.
    public sealed class LatePlaybackProgressDataV1 : BaseData
    {
        private static readonly TimeSpan OldestReport = TimeSpan.FromDays(365);

        public LatePlaybackProgressDataV1(long positionMs, long? durationMs, bool isCompleted, DateTime? watchedAt, DateTime? sentAt)
        {
            PositionMs = positionMs;
            DurationMs = durationMs;
            IsCompleted = isCompleted;
            WatchedAt = watchedAt;
            SentAt = sentAt;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs))]
        public long PositionMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.DurationMs))]
        public long? DurationMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsCompleted))]
        public bool IsCompleted { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.WatchedAt))]
        public DateTime? WatchedAt { get; }

        // Set anew at every sending, also when the same report is sent again.
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.SentAt))]
        public DateTime? SentAt { get; }

        public override void Validate()
        {
            base.Validate();

            if (SentAt - WatchedAt > OldestReport)
            {
                throw new DataValidationException(nameof(WatchedAt), "out_of_range");
            }
        }
    }

    public sealed class LatePlaybackProgressResultV1(bool isTaken) : BaseResponse
    {
        // False when the server's state is as new or newer, or already says the same.
        public bool IsTaken { get; } = isTaken;
    }
}
