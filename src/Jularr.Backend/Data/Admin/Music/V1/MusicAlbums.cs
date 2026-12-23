using Jularr.Backend.Data.Common;

namespace Jularr.Backend.Data.Admin.Music.V1
{
    public sealed class MusicAlbumFileV1(long storedFileId, string name, long sizeBytes, long? durationMs, string quality, long? bitRate) : BaseResponse
    {
        public long StoredFileId { get; } = storedFileId;
        public string Name { get; } = name;
        public long SizeBytes { get; } = sizeBytes;
        public long? DurationMs { get; } = durationMs;
        public string Quality { get; } = quality;
        public long? BitRate { get; } = bitRate;
    }

    // A song in the order of the edition; one the edition does not have was kept for what hangs on it.
    public sealed class MusicAlbumSongV1(long workUnitId, int discNumber, int number, string? title, long? durationMs, bool isInEdition, MusicAlbumFileV1? file) : BaseResponse
    {
        public long WorkUnitId { get; } = workUnitId;
        public int DiscNumber { get; } = discNumber;
        public int Number { get; } = number;
        public string? Title { get; } = title;
        public long? DurationMs { get; } = durationMs;
        public bool IsInEdition { get; } = isInEdition;
        public MusicAlbumFileV1? File { get; } = file;
    }

    // A file of the album on no song, with the song it fits best and whether it is better than the file there now.
    public sealed class MusicLooseFileV1(MusicAlbumFileV1 file, long? bestWorkUnitId, bool isBetter) : BaseResponse
    {
        public MusicAlbumFileV1 File { get; } = file;
        public long? BestWorkUnitId { get; } = bestWorkUnitId;
        public bool IsBetter { get; } = isBetter;
    }

    // SongCount and PresentCount count the edition's songs; ReleaseId is the chosen edition, none while it is not known.
    public sealed class MusicAlbumAdminV1(long workId, string title, IReadOnlyList<string> artists, int? year, string? releaseGroupId, string? releaseId, int songCount, int presentCount,
        long sizeBytes, IReadOnlyList<MusicAlbumSongV1> songs, IReadOnlyList<MusicLooseFileV1> looseFiles) : BaseResponse
    {
        public long WorkId { get; } = workId;
        public string Title { get; } = title;
        public IReadOnlyList<string> Artists { get; } = artists;
        public int? Year { get; } = year;
        public string? ReleaseGroupId { get; } = releaseGroupId;
        public string? ReleaseId { get; } = releaseId;
        public int SongCount { get; } = songCount;
        public int PresentCount { get; } = presentCount;
        public long SizeBytes { get; } = sizeBytes;
        public IReadOnlyList<MusicAlbumSongV1> Songs { get; } = songs;
        public IReadOnlyList<MusicLooseFileV1> LooseFiles { get; } = looseFiles;
    }
}
