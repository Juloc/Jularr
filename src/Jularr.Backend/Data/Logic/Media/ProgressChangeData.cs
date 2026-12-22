using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Playback;
using Jularr.Backend.Data.Fields.Profile;
using Jularr.Backend.Data.Fields.Reading;

namespace Jularr.Backend.Data.Logic.Media
{
    // The profile's progress of a Work, or of one of its units with everything below it.
    internal sealed class ProgressChangeData : BaseData
    {
        public ProgressChangeData(long profileId, long workId, long? workUnitId)
        {
            ProfileId = profileId;
            WorkId = workId;
            WorkUnitId = workUnitId;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.Id), false)]
        public long? WorkUnitId { get; }
    }

    internal sealed class ProgressWorkData : BaseData
    {
        public ProgressWorkData(long id)
        {
            Id = id;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long Id { get; }
    }
    internal sealed class ProgressUpToData : BaseData
    {
        public ProgressUpToData(bool isUpTo)
        {
            IsUpTo = isUpTo;
        }

        [DataField(typeof(ProgressFields), nameof(ProgressFields.IsUpTo))]
        public bool IsUpTo { get; }
    }

    // One mark to take back, with the place of what was begun before it.
    internal sealed class ProgressMarkData : BaseData
    {
        public ProgressMarkData(DateTime markedAt, bool hadStarted, long? startedPositionMs, decimal? startedProgression)
        {
            MarkedAt = markedAt;
            HadStarted = hadStarted;
            StartedPositionMs = startedPositionMs;
            StartedProgression = startedProgression;
        }

        [DataField(typeof(ProgressFields), nameof(ProgressFields.MarkedAt))]
        public DateTime MarkedAt { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsStarted))]
        public bool HadStarted { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs), false)]
        public long? StartedPositionMs { get; }

        [DataField(typeof(ReadingFields), nameof(ReadingFields.Progression), false)]
        public decimal? StartedProgression { get; }
    }
}
