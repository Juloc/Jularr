using System.Globalization;
using Jularr.Backend.Data.Admin.Music.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Core;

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

        protected override async Task<IServiceOutput> OnRead() => await ReadAsync(Context, _storage, Parameters.WorkId, CancellationToken);

        public static async Task<MusicAlbumAdminV1> ReadAsync(LogicContext context, StorageAccess storage, long workId, CancellationToken ct)
        {
            var work = new WorkIdData(workId);
            var (head, units, files) = await context.ExecuteBatchAsync(async (ctx, token) =>
                (await ctx.ReadMusicAlbumHeadAsync(work, token) ?? throw new KeyNotFoundException("This album does not exist."),
                    await ctx.ReadMusicUnitsAsync(work, token), await ctx.ReadMusicAlbumFilesAsync(work, token)), ct, mode: SqlAccessMode.ReadOnly);

            var songs = units.Select(MusicAlbumFiles.Song).ToArray();
            var positions = MusicTrackMatching.Positions(songs);
            var unitIds = units.Select(unit => unit.Id).ToHashSet();

            // A song shows its best file.
            var current = files.Where(file => file.WorkUnitId is not null).GroupBy(file => file.WorkUnitId!.Value)
                .ToDictionary(group => group.Key, group => group.Aggregate((best, file) => MusicAlbumFiles.IsBetter(file, best) ? file : best));
            var loose = files.Where(file => file.WorkUnitId is not { } unit || !unitIds.Contains(unit)).ToArray();
            var claims = await MusicAlbumFiles.ReadClaimsAsync(context, storage, loose, ct);
            var looseFiles = loose.Select(file =>
            {
                var claim = claims[file.Id];
                var match = MusicTrackMatching.Match(songs, [claim], sharesSongs: false);
                var unit = match.TryGetValue(claim.Path, out var number) ? units.First(entry => entry.Number == number) : null;
                var isBetter = unit is not null && current.TryGetValue(unit.Id, out var there) && MusicAlbumFiles.IsBetter(file, there);
                return new MusicLooseFileV1(MusicAlbumFiles.Describe(file, claim.DurationMs), unit?.Id, isBetter);
            }).ToArray();

            var list = units.OrderBy(unit => positions[unit.Number].Disc).ThenBy(unit => unit.Number).Select(unit => new MusicAlbumSongV1(unit.Id, positions[unit.Number].Disc,
                positions[unit.Number].Track, unit.Title, unit.DurationMs, unit.Number <= MusicEditionLogic.LeftOverNumber,
                current.TryGetValue(unit.Id, out var file) ? MusicAlbumFiles.Describe(file) : null)).ToArray();
            var edition = list.Where(song => song.IsInEdition).ToArray();
            return new MusicAlbumAdminV1(workId, head.Title, head.Artists, head.Year, head.ReleaseGroupId, head.ReleaseId, edition.Length, edition.Count(song => song.File is not null),
                files.Sum(file => file.SizeBytes), list, looseFiles);
        }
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

        protected override async Task<IServiceOutput> OnRead()
        {
            var work = new WorkIdData(Parameters.WorkId);
            var (head, files) = await Context.ExecuteBatchAsync(async (ctx, ct) =>
                (await ctx.ReadMusicAlbumHeadAsync(work, ct) ?? throw new KeyNotFoundException("This album does not exist."), await ctx.ReadMusicAlbumFilesAsync(work, ct)),
                CancellationToken, mode: SqlAccessMode.ReadOnly);
            var editions = await _music.ReadEditionsAsync(head.ReleaseGroupId ?? throw new KeyNotFoundException("MusicBrainz does not know this album."), CancellationToken);
            var claims = await MusicAlbumFiles.ReadClaimsAsync(Context, _storage, files, CancellationToken);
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

        protected override async Task<IServiceOutput> OnUpdate()
        {
            var work = new WorkIdData(Parameters.WorkId);
            var head = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadMusicAlbumHeadAsync(work, ct), CancellationToken, mode: SqlAccessMode.ReadOnly);
            var group = head?.ReleaseGroupId ?? throw new KeyNotFoundException("This album does not exist.");

            // Read before the write batch; the release must be one of this album.
            var details = await _music.ReadAsync(group, CancellationToken, Data.ReleaseId);
            if (details.ReleaseGroupId != group || details.Tracks.Count == 0)
            {
                throw new DataValidationException(nameof(ChangeMusicEditionDataV1.ReleaseId), "unknown_reference");
            }

            var tracks = details.Tracks.Select(track => new MusicSongData(track.Number, track.Disc, track.Title, track.RecordingId, track.DurationMs)).ToArray();
            var (removed, kept) = await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                var moved = await ctx.MoveToEditionAsync(work, tracks, ct);
                await MusicMetadata.SaveAsync(ctx, details, ct);
                await ctx.RequestLibraryRenamePlanAsync(ct);
                return moved;
            }, CancellationToken);

            var bound = await BindAsync(work);
            var album = await ReadMusicAlbumAdminV1.ReadAsync(Context, _storage, Parameters.WorkId, CancellationToken);
            return new MusicEditionChangeV1(album, removed, [.. kept.Select(unit => new MusicKeptSongV1(unit.Id, unit.Title))], bound);
        }

        // Only files Jularr placed itself move; what a person assigned stays.
        private async Task<int> BindAsync(WorkIdData work)
        {
            var (units, files) = await Context.ExecuteBatchAsync(async (ctx, ct) => (await ctx.ReadMusicUnitsAsync(work, ct), await ctx.ReadMusicAlbumFilesAsync(work, ct)),
                CancellationToken, mode: SqlAccessMode.ReadOnly);
            var loose = files.Where(file => file.WorkUnitId is null && file.IsFree).ToArray();
            var claims = await MusicAlbumFiles.ReadClaimsAsync(Context, _storage, loose, CancellationToken);
            var match = MusicTrackMatching.Match([.. units.Select(MusicAlbumFiles.Song)], [.. claims.Values], sharesSongs: true);
            var taken = files.Where(file => file.WorkUnitId is not null).Select(file => file.WorkUnitId!.Value).ToHashSet();
            var open = units.Where(unit => !taken.Contains(unit.Id) && unit.Number <= MusicEditionLogic.LeftOverNumber).Select(unit => unit.Number).ToHashSet();
            var bound = 0;
            foreach (var file in loose)
            {
                if (match.TryGetValue(claims[file.Id].Path, out var number) && open.Contains(number))
                {
                    await Context.ExecuteBatchAsync(async (ctx, ct) =>
                    {
                        await ctx.UnassignStoredFileAsync(new StoredFileParameters(file.Id), ct);
                        return await ctx.AssignStoredFileAsync(new StoredFileAssignmentData(file.Id, work.Id, null, WorkUnitType.Track, number, null, null, false), ct);
                    }, CancellationToken);
                    bound++;
                }
            }

            return bound;
        }
    }

    // Puts one of the album's files on a song; the file that was there stays with the album.
    [ServiceEndpoint("PUT", "/api/v1/admin/music/albums/{workId:long}/songs/{workUnitId:long}/file")]
    public sealed class SetMusicSongFileV1 : AdminService<MusicSongParametersV1, SetMusicSongFileDataV1>
    {
        private readonly StorageAccess _storage;

        internal SetMusicSongFileV1(StorageAccess storage)
        {
            _storage = storage;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<MusicAlbumAdminV1>()];
        protected override ModuleRequirement GetInstanceModules(MusicSongParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicSongParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await ctx.SetSongFileAsync(new WorkIdData(Parameters.WorkId), Parameters.WorkUnitId, Data.StoredFileId, Auth.AccountId, ct);
                return true;
            }, CancellationToken);
            return await ReadMusicAlbumAdminV1.ReadAsync(Context, _storage, Parameters.WorkId, CancellationToken);
        }
    }

    [ServiceEndpoint("DELETE", "/api/v1/admin/music/albums/{workId:long}/songs/{workUnitId:long}/file")]
    public sealed class RemoveMusicSongFileV1 : AdminService<MusicSongParametersV1, NoData>
    {
        private readonly StorageAccess _storage;

        internal RemoveMusicSongFileV1(StorageAccess storage)
        {
            _storage = storage;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<MusicAlbumAdminV1>()];
        protected override ModuleRequirement GetInstanceModules(MusicSongParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicSongParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<IServiceOutput> OnDelete()
        {
            await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await ctx.SetSongFileAsync(new WorkIdData(Parameters.WorkId), Parameters.WorkUnitId, null, Auth.AccountId, ct);
                return true;
            }, CancellationToken);
            return await ReadMusicAlbumAdminV1.ReadAsync(Context, _storage, Parameters.WorkId, CancellationToken);
        }
    }
}
