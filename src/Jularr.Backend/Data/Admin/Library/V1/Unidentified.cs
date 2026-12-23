using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Fields.Library;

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
}
