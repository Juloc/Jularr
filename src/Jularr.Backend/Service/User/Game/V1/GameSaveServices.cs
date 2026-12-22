using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.User.Game.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Game.V1
{
    // Every entry is reached through the set of an asset the caller's own profile sees; anything else is not found.
    [ServiceEndpoint("GET", "/api/v1/games/assets/{mediaAssetId:long}/saves")]
    public sealed class ReadGameSaveEntriesV1 : UserService<GameParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<GameSaveEntryV1>>()];
        protected override ModuleRequirement GetInstanceModules(GameParametersV1 parameters) => ModuleRequirement.All("Library", "Emulation");
        protected override ServicePermission GetPermission(GameParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            var asset = new GameSaveAssetData(Auth.ProfileId!.Value, Parameters.MediaAssetId);
            var sql = new SqlStatement();
            sql.Statement = GamePlayLogic.SaveOfAsset +
                """
                SELECT target."MediaAssetId", @ProfileId AS "ProfileId" FROM target;
                """;
            sql.Parameters.Add(asset);
            await Context.ReadSql.ReadRequiredAsync<GameSaveAssetData>(sql, CancellationToken);

            // Bounded by the limits of kept versions and states.
            sql = new SqlStatement();
            sql.Statement = GamePlayLogic.SaveOfAsset +
                """
                SELECT
                    entry."Id",
                    entry."GameSaveTypeId",
                    entry."IsCurrent",
                    entry."IsAutomatic",
                    entry."Name",
                    entry."Picture" IS NOT NULL AS "HasPicture",
                    octet_length(entry."Data") AS "SizeBytes",
                    entry."CreatedAt",
                    entry."UpdatedAt",
                    entry."Revision"
                FROM
                    fitting
                    JOIN "GameSaveEntries" AS entry ON entry."GameSaveId" = fitting."Id"
                ORDER BY
                    entry."UpdatedAt" DESC,
                    entry."Id" DESC;
                """;
            sql.Parameters.Add(asset);
            return new BaseDataList<GameSaveEntryV1>(await Context.ReadSql.ReadListAsync<GameSaveEntryV1>(sql, CancellationToken));
        }
    }

    [ServiceEndpoint("POST", "/api/v1/games/assets/{mediaAssetId:long}/saves/states")]
    public sealed class CreateGameSaveStateV1 : UserService<GameParametersV1, CreateGameSaveStateDataV1>
    {
        private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Create;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<GameSaveWriteResultV1>()];
        protected override ModuleRequirement GetInstanceModules(GameParametersV1 parameters) => ModuleRequirement.All("Library", "Emulation");
        protected override ServicePermission GetPermission(GameParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnCreate()
        {
            if (Data.Picture is { } picture && !picture.AsSpan().StartsWith(PngSignature))
            {
                throw new DataValidationException(nameof(Data.Picture), "invalid_type");
            }

            var written = await Context.WriteGameSaveStateAsync(new GameSaveStateData(Auth.ProfileId!.Value, Parameters.MediaAssetId, Data.Data, Data.Name, Data.Picture,
                Data.Automatic, GameRomMatching.EmulatedPlatforms), CancellationToken);
            return new GameSaveWriteResultV1(written.IsCurrent, written.Revision, written.EntryId);
        }
    }

    [ServiceEndpoint("PUT", "/api/v1/games/assets/{mediaAssetId:long}/saves/entries/{entryId:long}")]
    public sealed class RenameGameSaveStateV1 : UserService<GameSaveEntryParametersV1, RenameGameSaveStateDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(GameSaveEntryParametersV1 parameters) => ModuleRequirement.All("Library", "Emulation");
        protected override ServicePermission GetPermission(GameSaveEntryParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            await Context.RenameGameSaveStateAsync(new GameSaveNameData(Auth.ProfileId!.Value, Parameters.MediaAssetId, Parameters.EntryId, Data.Name), CancellationToken);
            return new UpdateResult(true);
        }
    }

    [ServiceEndpoint("DELETE", "/api/v1/games/assets/{mediaAssetId:long}/saves/entries/{entryId:long}")]
    public sealed class DeleteGameSaveStateV1 : UserService<GameSaveEntryParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(GameSaveEntryParametersV1 parameters) => ModuleRequirement.All("Library", "Emulation");
        protected override ServicePermission GetPermission(GameSaveEntryParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnDelete()
        {
            await Context.DeleteGameSaveStateAsync(new GameSaveEntryLookupData(Auth.ProfileId!.Value, Parameters.MediaAssetId, Parameters.EntryId), CancellationToken);
            return new UpdateResult(true);
        }
    }

    // Also an earlier version of the save memory, so a person can compare before choosing.
    [ServiceEndpoint("GET", "/api/v1/games/assets/{mediaAssetId:long}/saves/entries/{entryId:long}/data")]
    public sealed class ReadGameSaveEntryV1 : UserService<GameSaveEntryParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<GameSaveV1>()];
        protected override ModuleRequirement GetInstanceModules(GameSaveEntryParametersV1 parameters) => ModuleRequirement.All("Library", "Emulation");
        protected override ServicePermission GetPermission(GameSaveEntryParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement = GamePlayLogic.SaveOfAsset +
                """
                SELECT
                    entry."Data",
                    entry."UpdatedAt",
                    entry."Revision"
                FROM
                    fitting
                    JOIN "GameSaveEntries" AS entry ON entry."GameSaveId" = fitting."Id"
                WHERE
                    entry."Id" = @EntryId;
                """;
            sql.Parameters.Add(new GameSaveEntryLookupData(Auth.ProfileId!.Value, Parameters.MediaAssetId, Parameters.EntryId));
            return await Context.ReadSql.ReadRequiredAsync<GameSaveV1>(sql, CancellationToken);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/games/assets/{mediaAssetId:long}/saves/entries/{entryId:long}/picture")]
    public sealed class ReadGameSavePictureV1 : UserService<GameSaveEntryParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<GameSavePictureV1>()];
        protected override ModuleRequirement GetInstanceModules(GameSaveEntryParametersV1 parameters) => ModuleRequirement.All("Library", "Emulation");
        protected override ServicePermission GetPermission(GameSaveEntryParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement = GamePlayLogic.SaveOfAsset +
                """
                SELECT
                    entry."Id" AS "EntryId",
                    entry."Picture",
                    entry."Revision",
                    entry."UpdatedAt"
                FROM
                    fitting
                    JOIN "GameSaveEntries" AS entry ON entry."GameSaveId" = fitting."Id"
                WHERE
                    entry."Id" = @EntryId
                    AND entry."Picture" IS NOT NULL;
                """;
            sql.Parameters.Add(new GameSaveEntryLookupData(Auth.ProfileId!.Value, Parameters.MediaAssetId, Parameters.EntryId));
            var picture = await Context.ReadSql.ReadRequiredAsync<GameSavePictureData>(sql, CancellationToken);
            return new GameSavePictureV1(picture.Picture, FormattableString.Invariant($"\"{picture.EntryId}-{picture.Revision}\""), picture.UpdatedAt);
        }
    }

    // Makes an earlier version of the save memory the current one.
    [ServiceEndpoint("POST", "/api/v1/games/assets/{mediaAssetId:long}/saves/entries/{entryId:long}/current")]
    public sealed class RestoreGameSaveVersionV1 : UserService<GameSaveEntryParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Create;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<GameSaveWriteResultV1>()];
        protected override ModuleRequirement GetInstanceModules(GameSaveEntryParametersV1 parameters) => ModuleRequirement.All("Library", "Emulation");
        protected override ServicePermission GetPermission(GameSaveEntryParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnCreate()
        {
            var written = await Context.RestoreGameSaveVersionAsync(new GameSaveEntryLookupData(Auth.ProfileId!.Value, Parameters.MediaAssetId, Parameters.EntryId),
                CancellationToken);
            return new GameSaveWriteResultV1(written.IsCurrent, written.Revision, written.EntryId);
        }
    }
}
