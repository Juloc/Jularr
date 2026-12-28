using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.Admin.Library.V1
{
    public sealed class ReadUnidentifiedParametersV1 : BaseParameters
    {
        public ReadUnidentifiedParametersV1(UnidentifiedKind? kind = null, UnidentifiedLevel? level = null, int page = 1, int pageSize = 25)
        {
            Kind = kind;
            Level = level;
            Page = page;
            PageSize = pageSize;
        }

        [DataField(typeof(UnidentifiedFields), nameof(UnidentifiedFields.Kind), false)]
        public UnidentifiedKind? Kind { get; }

        [DataField(typeof(UnidentifiedFields), nameof(UnidentifiedFields.Level), false)]
        public UnidentifiedLevel? Level { get; }

        public int Page { get; }
        public int PageSize { get; }
    }

    // A work of our library the files of a row may belong to.
    public sealed class UnidentifiedWorkV1(long workId, string title, string? creator, string? coverUrl) : BaseResponse
    {
        public long WorkId { get; } = workId;
        public string Title { get; } = title;
        public string? Creator { get; } = creator;
        public string? CoverUrl { get; } = coverUrl;
    }

    // The files that belong together: the audio files of one folder (with its disc folders), or one file directly in the library. The length is null when a file's is unknown.
    public sealed class UnidentifiedRowV1(long libraryRootId, UnidentifiedKind kind, string name, string folder, IReadOnlyList<long> storedFileIds, long? durationMs,
        UnidentifiedLevel level, UnidentifiedWorkV1? suggestion, IReadOnlyList<UnidentifiedWorkV1> alternatives, IReadOnlyList<UnidentifiedReason> reasons,
        IReadOnlyList<int> missingPartNumbers, int? missingSongCount) : BaseResponse
    {
        public long LibraryRootId { get; } = libraryRootId;
        public UnidentifiedKind Kind { get; } = kind;
        public string Name { get; } = name;
        public string Folder { get; } = folder;
        public IReadOnlyList<long> StoredFileIds { get; } = storedFileIds;
        public int FileCount { get; } = storedFileIds.Count;
        public long? DurationMs { get; } = durationMs;
        public UnidentifiedLevel Level { get; } = level;
        public UnidentifiedWorkV1? Suggestion { get; } = suggestion;
        public IReadOnlyList<UnidentifiedWorkV1> Alternatives { get; } = alternatives;
        public IReadOnlyList<UnidentifiedReason> Reasons { get; } = reasons;
        public IReadOnlyList<int> MissingPartNumbers { get; } = missingPartNumbers;
        public int? MissingSongCount { get; } = missingSongCount;
    }

    // The files of one row and the work it showed: its suggestion or one of its alternatives.
    public sealed class UnidentifiedAcceptRowV1 : BaseData
    {
        public UnidentifiedAcceptRowV1(long[] storedFileIds, long workId)
        {
            StoredFileIds = storedFileIds;
            WorkId = workId;
        }

        [DataField(typeof(UnidentifiedFields), nameof(UnidentifiedFields.StoredFileIds))]
        public long[] StoredFileIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }
    }

    public sealed class AcceptUnidentifiedParametersV1 : BaseParameters
    {
    }

    public sealed class AcceptUnidentifiedDataV1 : BaseData
    {
        public AcceptUnidentifiedDataV1(BaseDataList<UnidentifiedAcceptRowV1> rows)
        {
            Rows = rows;
        }

        public BaseDataList<UnidentifiedAcceptRowV1> Rows { get; }
    }

    // A row that was not taken. Reason: row_changed, unknown_reference or the code of the refusal.
    public sealed class UnidentifiedFailureV1(IReadOnlyList<long> storedFileIds, long workId, string reason) : BaseResponse
    {
        public IReadOnlyList<long> StoredFileIds { get; } = storedFileIds;
        public long WorkId { get; } = workId;
        public string Reason { get; } = reason;
    }

    public sealed class AcceptUnidentifiedResultV1(int acceptedCount, IReadOnlyList<UnidentifiedFailureV1> failed) : BaseResponse
    {
        public int AcceptedCount { get; } = acceptedCount;
        public IReadOnlyList<UnidentifiedFailureV1> Failed { get; } = failed;
    }
}
