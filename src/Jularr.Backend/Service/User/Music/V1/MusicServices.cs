using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Music.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Music.V1
{
    // The profile's queue with its songs, in the order of play. A song of a Work the library no longer shows is left out.
    [ServiceEndpoint("GET", "/api/v1/music/queue")]
    public sealed class ReadPlayQueueV1 : UserService<MusicParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlayQueueV1>()];
        protected override ModuleRequirement GetInstanceModules(MusicParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MusicParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var profile = new ProfileParameters(Auth.ProfileId!.Value);
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    "CurrentItemId",
                    "PositionMs",
                    "IsShuffled",
                    "RepeatModeId",
                    "Version",
                    "ReplacedVersion"
                FROM
                    "PlayQueues"
                WHERE
                    "ProfileId" = @ProfileId;
                """;
            sql.Parameters.Add(profile);
            var queue = await Context.ReadSql.ReadOptionalAsync<PlayQueueRowData>(sql, CancellationToken);
            if (queue is null)
            {
                return new PlayQueueV1(0, null, 0, false, RepeatMode.None, []);
            }

            sql = new SqlStatement();
            sql.Statement = MusicQueueLogic.Songs(
                """
                SELECT "WorkUnitId", "Id" AS "ItemId", "SortOrder"::bigint AS "Place" FROM "PlayQueueItems" WHERE "ProfileId" = @ProfileId
                """);
            sql.Parameters.Add(profile);
            var items = (await Context.ReadSql.ReadListAsync<SongRowData>(sql, CancellationToken)).Select(row => new PlayQueueItemV1(row.ItemId, MusicQueueLogic.Song(row))).ToList();
            // A current song that is gone, or that the library no longer shows, is none.
            var isListed = items.Any(item => item.ItemId == queue.CurrentItemId);
            return new PlayQueueV1(queue.Version, isListed ? queue.CurrentItemId : null, isListed ? queue.PositionMs : 0, queue.IsShuffled, queue.RepeatModeId, items);
        }
    }

    [ServiceEndpoint("PUT", "/api/v1/music/queue")]
    public sealed class StartPlayQueueV1 : UserService<MusicParametersV1, StartPlayQueueDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlayQueueVersionV1>()];
        protected override ModuleRequirement GetInstanceModules(MusicParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MusicParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnUpdate() => new PlayQueueVersionV1(await Context.StartQueueAsync(Auth.ProfileId!.Value, Data, CancellationToken));
    }

    [ServiceEndpoint("POST", "/api/v1/music/queue/items")]
    public sealed class AddPlayQueueItemsV1 : UserService<MusicParametersV1, AddPlayQueueDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Create;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlayQueueVersionV1>()];
        protected override ModuleRequirement GetInstanceModules(MusicParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MusicParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnCreate() => new PlayQueueVersionV1(await Context.AddToQueueAsync(Auth.ProfileId!.Value, Data, CancellationToken));
    }

    [ServiceEndpoint("PUT", "/api/v1/music/queue/items/{itemId:long}")]
    public sealed class MovePlayQueueItemV1 : UserService<PlayQueueItemParametersV1, MovePlayQueueItemDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlayQueueVersionV1>()];
        protected override ModuleRequirement GetInstanceModules(PlayQueueItemParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlayQueueItemParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnUpdate() =>
            new PlayQueueVersionV1(await Context.MoveInQueueAsync(Auth.ProfileId!.Value, Parameters.ItemId, Data.BeforeItemId, CancellationToken));
    }

    [ServiceEndpoint("DELETE", "/api/v1/music/queue/items/{itemId:long}")]
    public sealed class RemovePlayQueueItemV1 : UserService<PlayQueueItemParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlayQueueVersionV1>()];
        protected override ModuleRequirement GetInstanceModules(PlayQueueItemParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlayQueueItemParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnDelete() => new PlayQueueVersionV1(await Context.RemoveFromQueueAsync(Auth.ProfileId!.Value, Parameters.ItemId, CancellationToken));
    }

    [ServiceEndpoint("DELETE", "/api/v1/music/queue")]
    public sealed class EmptyPlayQueueV1 : UserService<MusicParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlayQueueVersionV1>()];
        protected override ModuleRequirement GetInstanceModules(MusicParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MusicParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnDelete() => new PlayQueueVersionV1(await Context.EmptyQueueAsync(Auth.ProfileId!.Value, CancellationToken));
    }

    [ServiceEndpoint("PUT", "/api/v1/music/queue/state")]
    public sealed class SavePlayQueueStateV1 : UserService<MusicParametersV1, SavePlayQueueStateDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlayQueueVersionV1>()];
        protected override ModuleRequirement GetInstanceModules(MusicParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MusicParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnUpdate() => new PlayQueueVersionV1(await Context.SaveQueueStateAsync(Auth.ProfileId!.Value, Data, CancellationToken));
    }

    // Every song of an album, with those no file is here for.
    [ServiceEndpoint("GET", "/api/v1/music/albums/{workId:long}/songs")]
    public sealed class ReadAlbumSongsV1 : UserService<MusicAlbumParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<SongV1>>()];
        protected override ModuleRequirement GetInstanceModules(MusicAlbumParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MusicAlbumParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement = MusicQueueLogic.Songs(
                """
                SELECT
                    unit."Id" AS "WorkUnitId",
                    0::bigint AS "ItemId",
                    row_number() OVER (ORDER BY unit."DiscNumber" NULLS FIRST, unit."Number") AS "Place"
                FROM
                    "WorkUnits" AS unit
                    JOIN "Works" AS work ON work."Id" = unit."WorkId" AND work."MediaTypeId" = 6
                WHERE
                    unit."WorkId" = @WorkId
                    AND unit."WorkUnitTypeId" = 5
                    -- A song kept behind the edition (MusicEditionLogic.LeftOverNumber) only shows with a file.
                    AND (unit."Number" <= 1000 OR EXISTS (SELECT 1 FROM "MediaAssetUnitCoverage" AS held WHERE held."WorkUnitId" = unit."Id"))
                ORDER BY
                    "Place"
                LIMIT 1000
                """);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            sql.Parameters.Add(Parameters);
            var rows = await Context.ReadSql.ReadListAsync<SongRowData>(sql, CancellationToken);
            return new BaseDataList<SongV1>([.. rows.Select(MusicQueueLogic.Song)]);
        }
    }

    // The albums the profile played songs of, latest first.
    [ServiceEndpoint("GET", "/api/v1/music/recent")]
    public sealed class ReadRecentMusicV1 : UserService<ReadRecentMusicParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<RecentAlbumV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadRecentMusicParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(ReadRecentMusicParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(ReadRecentMusicParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    played."WorkId",
                    visible."Title",
                    {MusicQueueLogic.Artists("played.\"WorkId\"")} AS "Artists",
                    work."ReleaseYear"::integer AS "ReleaseYear",
                    {MusicQueueLogic.Cover("played.\"WorkId\"")} AS "CoverUrl",
                    played."PlayedAt",
                    EXISTS (SELECT 1 FROM "WatchlistEntries" AS entry WHERE entry."ProfileId" = @ProfileId AND entry."WorkId" = played."WorkId") AS "IsWatchlisted"
                FROM
                    (
                        SELECT "WorkId", max("PlayedAt") AS "PlayedAt" FROM "MusicPlays" WHERE "ProfileId" = @ProfileId GROUP BY "WorkId"
                    ) AS played
                    JOIN "Works" AS work ON work."Id" = played."WorkId"
                    JOIN "ProfileWorks" AS visible ON visible."ProfileId" = @ProfileId AND visible."WorkId" = played."WorkId" AND NOT visible."IsHidden"
                ORDER BY
                    played."PlayedAt" DESC,
                    played."WorkId" DESC
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Page = Page;
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            var rows = (await Context.ReadSql.ReadPageAsync<RecentAlbumRowData>(sql, CancellationToken)).Items;
            return new PageResult<RecentAlbumV1>([.. rows.Select(row => new RecentAlbumV1(row.WorkId, row.Title, row.Artists, row.ReleaseYear, MusicQueueLogic.CoverAddress(row.CoverUrl), row.PlayedAt, row.IsWatchlisted))], Page);
        }
    }
}
