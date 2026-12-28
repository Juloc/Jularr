using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;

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

    public sealed class ChangeMusicEditionDataV1 : BaseData
    {
        public ChangeMusicEditionDataV1(string releaseId)
        {
            ReleaseId = releaseId;
        }

        [DataField(typeof(WorkUnitFields), nameof(WorkUnitFields.AlbumReleaseId), true)]
        public string ReleaseId { get; }
    }

    public sealed class MusicAlbumSongParametersV1 : BaseParameters
    {
        public MusicAlbumSongParametersV1(long workId, long workUnitId)
        {
            WorkId = workId;
            WorkUnitId = workUnitId;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkUnitId { get; }
    }

    public sealed class SetMusicSongFileDataV1 : BaseData
    {
        public SetMusicSongFileDataV1(long storedFileId)
        {
            StoredFileId = storedFileId;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id))]
        public long StoredFileId { get; }
    }

    public sealed class MusicKeptSongV1(long workUnitId, string? title) : BaseResponse
    {
        public long WorkUnitId { get; } = workUnitId;
        public string? Title { get; } = title;
    }

    // KeptSongs are those only the old edition has that stay because something hangs on them.
    public sealed class MusicEditionChangeV1(MusicAlbumAdminV1 album, int removedSongCount, IReadOnlyList<MusicKeptSongV1> keptSongs, int boundFileCount) : BaseResponse
    {
        public MusicAlbumAdminV1 Album { get; } = album;
        public int RemovedSongCount { get; } = removedSongCount;
        public IReadOnlyList<MusicKeptSongV1> KeptSongs { get; } = keptSongs;
        public int BoundFileCount { get; } = boundFileCount;
    }

    // A release of the album. FittingFiles counts the album's files that would sit on one of its songs.
    public sealed class MusicAlbumEditionV1(string releaseId, string title, string? disambiguation, string? format, string? country, int? year, int songCount, int fittingFiles,
        bool isChosen) : BaseResponse
    {
        public string ReleaseId { get; } = releaseId;
        public string Title { get; } = title;
        public string? Disambiguation { get; } = disambiguation;
        public string? Format { get; } = format;
        public string? Country { get; } = country;
        public int? Year { get; } = year;
        public int SongCount { get; } = songCount;
        public int FittingFiles { get; } = fittingFiles;
        public bool IsChosen { get; } = isChosen;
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
