using System.Globalization;
using Jularr.Backend.Data.Admin.Music.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.MusicBrainz;

namespace Jularr.Backend.Service.Admin.Music.V1
{
    // One album as the administrator tidies it: its songs with their files, and the files that hang on no song.
    [ServiceEndpoint("GET", "/api/v1/admin/music/albums/{workId:long}")]
    public sealed class ReadMusicAlbumAdminV1 : AdminService<MusicAlbumParametersV1>
    {
        private readonly StorageAccess _storage;

        internal ReadMusicAlbumAdminV1(StorageAccess storage)
        {
            _storage = storage;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<MusicAlbumAdminV1>()];
        protected override ModuleRequirement GetInstanceModules(MusicAlbumParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicAlbumParametersV1 parameters, Type resultType) => new("media.manual.update");
        protected override async Task<object?> OnPrepareAsync() =>
            await MusicAlbumFiles.ReadClaimsAsync(Context, _storage, Parameters.WorkId, file => file.WorkUnitId is null, CancellationToken);

        protected override async Task<IServiceOutput> OnRead() =>
            await MusicAlbumFiles.ReadAlbumAsync(Context, Parameters.WorkId, (IReadOnlyDictionary<long, MusicFileClaim>)Prepared!, CancellationToken);
    }

    // The releases MusicBrainz has of the album, earliest first.
    [ServiceEndpoint("GET", "/api/v1/admin/music/albums/{workId:long}/editions")]
    public sealed class ReadMusicAlbumEditionsV1 : AdminService<MusicAlbumParametersV1>
    {
        private readonly StorageAccess _storage;
        private readonly MusicMetadata _music;

        internal ReadMusicAlbumEditionsV1(StorageAccess storage, MusicMetadata music)
        {
            _storage = storage;
            _music = music;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<MusicAlbumEditionV1>>()];
        protected override ModuleRequirement GetInstanceModules(MusicAlbumParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicAlbumParametersV1 parameters, Type resultType) => new("media.manual.update");

        // MusicBrainz and the files are asked before the read transaction.
        protected override async Task<object?> OnPrepareAsync()
        {
            var head = await MusicAlbumFiles.ReadHeadAsync(Context, Parameters.WorkId, CancellationToken);
            var editions = await _music.ReadEditionsAsync(head.ReleaseGroupId!, CancellationToken);
            var claims = await MusicAlbumFiles.ReadClaimsAsync(Context, _storage, Parameters.WorkId, _ => true, CancellationToken);
            return new BaseDataList<MusicAlbumEditionV1>([.. editions.OrderBy(edition => edition.Date ?? "9999", StringComparer.Ordinal).ThenBy(edition => edition.Id, StringComparer.Ordinal)
                .Select(edition =>
                {
                    var songs = edition.Tracks.Select(track => new MusicSongData(track.Number, track.Disc, track.Title, track.RecordingId, track.DurationMs)).ToArray();
                    var fitting = MusicTrackMatching.Match(songs, [.. claims.Values], sharesSongs: true).Count;
                    var year = edition.Date is { Length: >= 4 } date ? int.Parse(date.AsSpan(0, 4), CultureInfo.InvariantCulture) : (int?)null;
                    return new MusicAlbumEditionV1(edition.Id, edition.Title, edition.Disambiguation, edition.Format, edition.Country, year, songs.Length, fitting,
                        edition.Id == head.ReleaseId);
                })]);
        }

        protected override Task<IServiceOutput> OnRead() => Task.FromResult((IServiceOutput)Prepared!);
    }

    // Another release names the album's tracklist. Loose files are then matched to the songs without a file.
    [ServiceEndpoint("PUT", "/api/v1/admin/music/albums/{workId:long}/edition")]
    public sealed class ChangeMusicAlbumEditionV1 : AdminService<MusicAlbumParametersV1, ChangeMusicEditionDataV1>
    {
        private readonly StorageAccess _storage;
        private readonly MusicMetadata _music;

        internal ChangeMusicAlbumEditionV1(StorageAccess storage, MusicMetadata music)
        {
            _storage = storage;
            _music = music;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<MusicEditionChangeV1>()];
        protected override ModuleRequirement GetInstanceModules(MusicAlbumParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicAlbumParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<object?> OnPrepareAsync()
        {
            // The release must be one of this album.
            var group = (await MusicAlbumFiles.ReadHeadAsync(Context, Parameters.WorkId, CancellationToken)).ReleaseGroupId!;
            var details = await _music.ReadAsync(group, CancellationToken, Data.ReleaseId);
            if (details.ReleaseGroupId != group || details.Tracks.Count == 0)
            {
                throw new DataValidationException(nameof(ChangeMusicEditionDataV1.ReleaseId), "unknown_reference");
            }

            return (details, await MusicAlbumFiles.ReadClaimsAsync(Context, _storage, Parameters.WorkId, _ => true, CancellationToken));
        }

        protected override async Task<IServiceOutput> OnUpdate()
        {
            var (details, claims) = ((MusicBrainzAlbumDetails, IReadOnlyDictionary<long, MusicFileClaim>))Prepared!;
            var work = new WorkIdData(Parameters.WorkId);
            var tracks = MusicMetadata.Songs(details);
            var (removed, kept) = await Context.MoveToEditionAsync(work, tracks, CancellationToken);
            await MusicMetadata.SaveAsync(Context, details, CancellationToken);
            var bound = await Context.BindLooseFilesAsync(work, claims, CancellationToken);
            await Context.RequestLibraryRenamePlanAsync(CancellationToken);
            var album = await MusicAlbumFiles.ReadAlbumAsync(Context, Parameters.WorkId, claims, CancellationToken);
            return new MusicEditionChangeV1(album, removed, [.. kept.Select(unit => new MusicKeptSongV1(unit.Id, unit.Title))], bound);
        }
    }

    // Puts one of the album's files on a song; the file that was there stays with the album.
    [ServiceEndpoint("PUT", "/api/v1/admin/music/albums/{workId:long}/songs/{workUnitId:long}/file")]
    public sealed class SetMusicSongFileV1 : AdminService<MusicAlbumSongParametersV1, SetMusicSongFileDataV1>
    {
        private readonly StorageAccess _storage;

        internal SetMusicSongFileV1(StorageAccess storage)
        {
            _storage = storage;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<MusicAlbumAdminV1>()];
        protected override ModuleRequirement GetInstanceModules(MusicAlbumSongParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicAlbumSongParametersV1 parameters, Type resultType) => new("media.manual.update");
        // The song's files become loose ones, so their tags are read with those.
        protected override async Task<object?> OnPrepareAsync() =>
            await MusicAlbumFiles.ReadClaimsAsync(Context, _storage, Parameters.WorkId, file => file.WorkUnitId is null || file.WorkUnitId == Parameters.WorkUnitId, CancellationToken);

        protected override async Task<IServiceOutput> OnUpdate()
        {
            await Context.SetSongFileAsync(new WorkIdData(Parameters.WorkId), Parameters.WorkUnitId, Data.StoredFileId, Auth.AccountId, CancellationToken);
            return await MusicAlbumFiles.ReadAlbumAsync(Context, Parameters.WorkId, (IReadOnlyDictionary<long, MusicFileClaim>)Prepared!, CancellationToken);
        }
    }

    // Takes a song's file off; it stays with the album.
    [ServiceEndpoint("DELETE", "/api/v1/admin/music/albums/{workId:long}/songs/{workUnitId:long}/file")]
    public sealed class RemoveMusicSongFileV1 : AdminService<MusicAlbumSongParametersV1, NoData>
    {
        private readonly StorageAccess _storage;

        internal RemoveMusicSongFileV1(StorageAccess storage)
        {
            _storage = storage;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<MusicAlbumAdminV1>()];
        protected override ModuleRequirement GetInstanceModules(MusicAlbumSongParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicAlbumSongParametersV1 parameters, Type resultType) => new("media.manual.update");
        // The song's files become loose ones, so their tags are read with those.
        protected override async Task<object?> OnPrepareAsync() =>
            await MusicAlbumFiles.ReadClaimsAsync(Context, _storage, Parameters.WorkId, file => file.WorkUnitId is null || file.WorkUnitId == Parameters.WorkUnitId, CancellationToken);

        protected override async Task<IServiceOutput> OnDelete()
        {
            await Context.SetSongFileAsync(new WorkIdData(Parameters.WorkId), Parameters.WorkUnitId, null, Auth.AccountId, CancellationToken);
            return await MusicAlbumFiles.ReadAlbumAsync(Context, Parameters.WorkId, (IReadOnlyDictionary<long, MusicFileClaim>)Prepared!, CancellationToken);
        }
    }
}
