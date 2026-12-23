using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Acquisition;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.Logic.Library
{
    internal sealed class UnidentifiedFileData : BaseData
    {
        public UnidentifiedFileData(long id, long libraryRootId, MediaType mediaTypeId, MediaSubtype? mediaSubtypeId, string relativePath, long? durationMs)
        {
            Id = id;
            LibraryRootId = libraryRootId;
            MediaTypeId = mediaTypeId;
            MediaSubtypeId = mediaSubtypeId;
            RelativePath = relativePath;
            DurationMs = durationMs;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id))]
        public long Id { get; }

        [DataField(typeof(LibraryRootFields), nameof(LibraryRootFields.Id))]
        public long LibraryRootId { get; }

        [DataField(typeof(LibraryRootFields), nameof(LibraryRootFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }

        [DataField(typeof(LibraryRootFields), nameof(LibraryRootFields.MediaSubtypeId), false)]
        public MediaSubtype? MediaSubtypeId { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.RelativePath))]
        public string RelativePath { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.DurationMs))]
        public long? DurationMs { get; }
    }

    // One title (its own or another of its names) of a book or album.
    internal sealed class UnidentifiedWorkData : BaseData
    {
        public UnidentifiedWorkData(long workId, MediaType mediaTypeId, MediaSubtype? mediaSubtypeId, string title, string canonicalTitle, string? creator, string? coverUrl)
        {
            WorkId = workId;
            MediaTypeId = mediaTypeId;
            MediaSubtypeId = mediaSubtypeId;
            Title = title;
            CanonicalTitle = canonicalTitle;
            Creator = creator;
            CoverUrl = coverUrl;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(LibraryRootFields), nameof(LibraryRootFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }

        [DataField(typeof(LibraryRootFields), nameof(LibraryRootFields.MediaSubtypeId), false)]
        public MediaSubtype? MediaSubtypeId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string Title { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string CanonicalTitle { get; }

        [DataField(typeof(UnidentifiedFields), nameof(UnidentifiedFields.Creator), false)]
        public string? Creator { get; }

        [DataField(typeof(UnidentifiedFields), nameof(UnidentifiedFields.CoverUrl), false)]
        public string? CoverUrl { get; }
    }

    internal sealed class UnidentifiedSongData : BaseData
    {
        public UnidentifiedSongData(long workId, int number, int? disc, string? title, long? durationMs)
        {
            WorkId = workId;
            Number = number;
            Disc = disc;
            Title = title;
            DurationMs = durationMs;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.UnitStart), true)]
        public int Number { get; }

        [DataField(typeof(WorkManagementFields), nameof(WorkManagementFields.DiscNumber), false)]
        public int? Disc { get; }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.Title))]
        public string? Title { get; }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.DurationMs))]
        public long? DurationMs { get; }
    }

    internal sealed class UnidentifiedWorkIdsData : BaseData
    {
        public UnidentifiedWorkIdsData(long[] workIds)
        {
            WorkIds = workIds;
        }

        [DataField(typeof(UnidentifiedFields), nameof(UnidentifiedFields.WorkIds))]
        public long[] WorkIds { get; }
    }
}
