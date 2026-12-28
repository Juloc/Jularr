using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.Logic.Library
{
    internal sealed class MusicReleaseData : BaseData
    {
        public MusicReleaseData(string? releaseId, long workId)
        {
            ReleaseId = releaseId;
            WorkId = workId;
        }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.AlbumReleaseId))]
        public string? ReleaseId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }
    }
}

namespace Jularr.Backend.Data.Logic.Library
{
    internal sealed record MusicAlbumHeadData(string Title, int? Year, string[] Artists, string? ReleaseGroupId, string? ReleaseId);

    // A song of an album; IsHeld says something hangs on it that keeps it.
    internal sealed record MusicUnitData(long Id, int Number, int? Disc, string? Title, string? RecordingId, long? DurationMs, bool IsHeld);

    // An audio file of an album; no unit means it is loose.
    internal sealed record MusicAlbumFileData(long Id, long LibraryRootId, string RelativePath, long SizeBytes, long? DurationMs, string? QualityKey, long? BitRate, long? WorkUnitId,
        bool IsFree);

    // Units of an album as JSON rows.
    internal sealed class MusicUnitRowsData : BaseData
    {
        public MusicUnitRowsData(long id, string units)
        {
            Id = id;
            Units = units;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long Id { get; }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.Rows))]
        public string Units { get; }
    }
}
