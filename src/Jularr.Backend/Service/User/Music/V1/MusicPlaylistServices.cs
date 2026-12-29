using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Music.V1
{
    [ServiceEndpoint("PUT", "/api/v1/music/songs/{workUnitId:long}/like")]
    public sealed class LikeSongV1 : UserService<MusicSongParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(MusicSongParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MusicSongParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            await Context.LikeAsync(Auth.ProfileId!.Value, Parameters.WorkUnitId, CancellationToken);
            return new UpdateResult(true);
        }
    }

    [ServiceEndpoint("DELETE", "/api/v1/music/songs/{workUnitId:long}/like")]
    public sealed class UnlikeSongV1 : UserService<MusicSongParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(MusicSongParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MusicSongParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnDelete()
        {
            await Context.UnlikeAsync(Auth.ProfileId!.Value, Parameters.WorkUnitId, CancellationToken);
            return new UpdateResult(true);
        }
    }

    // The profile's liked songs, latest first. A song the library no longer shows is left out.
    [ServiceEndpoint("GET", "/api/v1/music/liked")]
    public sealed class ReadLikedSongsV1 : UserService<ReadLikedSongsParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<SongV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadLikedSongsParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(ReadLikedSongsParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(ReadLikedSongsParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement = MusicQueueLogic.Songs(
                """
                SELECT
                    liked."WorkUnitId",
                    0::bigint AS "ItemId",
                    row_number() OVER (ORDER BY liked."LikedAt" DESC, liked."WorkUnitId" DESC) AS "Place"
                FROM
                    "MusicLikes" AS liked
                WHERE
                    liked."ProfileId" = @ProfileId
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."ProfileId" = @ProfileId AND visible."WorkId" = liked."WorkId")
                ORDER BY
                    "Place"
                LIMIT @PageSize
                OFFSET @Offset
                """);
            sql.Page = Page;
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            var rows = (await Context.ReadSql.ReadPageAsync<SongRowData>(sql, CancellationToken)).Items;
            return new PageResult<SongV1>([.. rows.Select(MusicQueueLogic.Song)], Page);
        }
    }

    // The profile's own playlists first, then the shared ones of others.
    [ServiceEndpoint("GET", "/api/v1/music/playlists")]
    public sealed class ReadPlaylistsV1 : UserService<ReadPlaylistsParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<PlaylistV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadPlaylistsParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(ReadPlaylistsParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(ReadPlaylistsParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement = MusicPlaylistLogic.Summaries("""playlist."ProfileId" = @ProfileId OR playlist."IsShared" """, "LIMIT @PageSize OFFSET @Offset");
            sql.Page = Page;
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            var rows = (await Context.ReadSql.ReadPageAsync<PlaylistSummaryRowData>(sql, CancellationToken)).Items;
            return new PageResult<PlaylistV1>([.. rows.Select(MusicPlaylistLogic.Playlist)], Page);
        }
    }

    // Where a song is in the profile's own playlists, for the window that puts it in and takes it out.
    [ServiceEndpoint("GET", "/api/v1/music/songs/{workUnitId:long}/playlists")]
    public sealed class ReadSongPlaylistsV1 : UserService<MusicSongParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<SongPlaylistV1>>()];
        protected override ModuleRequirement GetInstanceModules(MusicSongParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MusicSongParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    song."PlaylistId",
                    song."Id" AS "ItemId"
                FROM
                    "MusicPlaylistSongs" AS song
                    JOIN "MusicPlaylists" AS playlist ON playlist."Id" = song."PlaylistId"
                WHERE
                    playlist."ProfileId" = @ProfileId
                    AND song."WorkUnitId" = @WorkUnitId;
                """;
            sql.Parameters.Add(new PlaylistKeyData(Auth.ProfileId!.Value, null, Parameters.WorkUnitId));
            var rows = await Context.ReadSql.ReadListAsync<SongPlaylistRowData>(sql, CancellationToken);
            return new BaseDataList<SongPlaylistV1>([.. rows.Select(row => new SongPlaylistV1(row.PlaylistId, row.ItemId))]);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/music/playlists/{playlistId:long}")]
    public sealed class ReadPlaylistV1 : UserService<PlaylistParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlaylistDetailV1>()];
        protected override ModuleRequirement GetInstanceModules(PlaylistParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlaylistParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var profileId = Auth.ProfileId!.Value;
            var key = new PlaylistKeyData(profileId, Parameters.PlaylistId);
            var sql = new SqlStatement();
            sql.Statement = MusicPlaylistLogic.Summaries("""playlist."Id" = @PlaylistId AND (playlist."ProfileId" = @ProfileId OR playlist."IsShared")""", "");
            sql.Parameters.Add(key);
            var playlist = await Context.ReadSql.ReadOptionalAsync<PlaylistSummaryRowData>(sql, CancellationToken) ?? throw new KeyNotFoundException("The playlist was not found.");

            sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    "Id",
                    "AddedAt"
                FROM
                    "MusicPlaylistSongs"
                WHERE
                    "PlaylistId" = @PlaylistId;
                """;
            sql.Parameters.Add(key);
            var added = (await Context.ReadSql.ReadListAsync<PlaylistItemRowData>(sql, CancellationToken)).ToDictionary(row => row.Id, row => row.AddedAt);

            sql = new SqlStatement();
            sql.Statement = MusicQueueLogic.Songs(
                """
                SELECT "WorkUnitId", "Id" AS "ItemId", row_number() OVER (ORDER BY "SortOrder", "Id") AS "Place" FROM "MusicPlaylistSongs" WHERE "PlaylistId" = @PlaylistId
                """);
            sql.Parameters.Add(key);
            var rows = await Context.ReadSql.ReadListAsync<SongRowData>(sql, CancellationToken);
            // A song added between the two reads is not listed yet.
            return new PlaylistDetailV1(MusicPlaylistLogic.Playlist(playlist),
                [.. rows.Where(row => added.ContainsKey(row.ItemId)).Select(row => new PlaylistSongV1(row.ItemId, added[row.ItemId], MusicQueueLogic.Song(row)))]);
        }
    }

    [ServiceEndpoint("POST", "/api/v1/music/playlists")]
    public sealed class CreatePlaylistV1 : UserService<MusicParametersV1, CreatePlaylistDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Create;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<CreatePlaylistResultV1>()];
        protected override ModuleRequirement GetInstanceModules(MusicParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MusicParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnCreate() => new CreatePlaylistResultV1(await Context.CreatePlaylistAsync(Auth.ProfileId!.Value, Data, CancellationToken));
    }

    [ServiceEndpoint("PUT", "/api/v1/music/playlists/{playlistId:long}")]
    public sealed class UpdatePlaylistV1 : UserService<PlaylistParametersV1, UpdatePlaylistDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlaylistVersionV1>()];
        protected override ModuleRequirement GetInstanceModules(PlaylistParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlaylistParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnUpdate() =>
            new PlaylistVersionV1(await Context.UpdatePlaylistAsync(Auth.ProfileId!.Value, Parameters.PlaylistId, Data, CancellationToken));
    }

    [ServiceEndpoint("DELETE", "/api/v1/music/playlists/{playlistId:long}")]
    public sealed class DeletePlaylistV1 : UserService<PlaylistParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(PlaylistParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlaylistParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnDelete()
        {
            await Context.DeletePlaylistAsync(Auth.ProfileId!.Value, Parameters.PlaylistId, CancellationToken);
            return new UpdateResult(true);
        }
    }

    [ServiceEndpoint("POST", "/api/v1/music/playlists/{playlistId:long}/songs")]
    public sealed class AddPlaylistSongsV1 : UserService<PlaylistParametersV1, AddPlaylistSongsDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Create;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<AddPlaylistSongsResultV1>()];
        protected override ModuleRequirement GetInstanceModules(PlaylistParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlaylistParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnCreate() => await Context.AddToPlaylistAsync(Auth.ProfileId!.Value, Parameters.PlaylistId, Data, CancellationToken);
    }

    [ServiceEndpoint("PUT", "/api/v1/music/playlists/{playlistId:long}/songs/{itemId:long}")]
    public sealed class MovePlaylistSongV1 : UserService<PlaylistSongParametersV1, MovePlayQueueItemDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlaylistVersionV1>()];
        protected override ModuleRequirement GetInstanceModules(PlaylistSongParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlaylistSongParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnUpdate() =>
            new PlaylistVersionV1(await Context.MoveInPlaylistAsync(Auth.ProfileId!.Value, Parameters.PlaylistId, Parameters.ItemId, Data.BeforeItemId, CancellationToken));
    }

    [ServiceEndpoint("DELETE", "/api/v1/music/playlists/{playlistId:long}/songs/{itemId:long}")]
    public sealed class RemovePlaylistSongV1 : UserService<PlaylistSongParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlaylistVersionV1>()];
        protected override ModuleRequirement GetInstanceModules(PlaylistSongParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlaylistSongParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnDelete() =>
            new PlaylistVersionV1(await Context.RemoveFromPlaylistAsync(Auth.ProfileId!.Value, Parameters.PlaylistId, Parameters.ItemId, CancellationToken));
    }
}
