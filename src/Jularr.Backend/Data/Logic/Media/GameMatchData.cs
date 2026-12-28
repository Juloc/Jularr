using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.Logic.Media
{
    // A game without an IGDB entry and the IGDB platforms its files run on.
    internal sealed class GameMatchCandidateData : BaseData
    {
        public GameMatchCandidateData(long workId, string canonicalTitle, int[] igdbPlatformIds)
        {
            WorkId = workId;
            CanonicalTitle = canonicalTitle;
            IgdbPlatformIds = igdbPlatformIds;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string CanonicalTitle { get; }

        [DataField(typeof(IdentityMatchFields), nameof(IdentityMatchFields.ProviderIds))]
        public int[] IgdbPlatformIds { get; }
    }

    internal sealed class GameMatchTargetData : BaseData
    {
        public GameMatchTargetData(long workId, long version)
        {
            WorkId = workId;
            Version = version;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Version))]
        public long Version { get; }
    }

    internal sealed class GameVersionMoveData : BaseData
    {
        public GameVersionMoveData(long id, long keptWorkId)
        {
            Id = id;
            KeptWorkId = keptWorkId;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long Id { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long KeptWorkId { get; }
    }
}
