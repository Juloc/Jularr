using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.User.Game.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Game.V1
{
    // Always the caller's own profile: no service here takes another one.
    public sealed class ReadGameControlsV1 : UserService<GameControlsParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<GameControlsV1>()];
        protected override ModuleRequirement GetInstanceModules(GameControlsParametersV1 parameters) => ModuleRequirement.All("Library", "Emulation");
        protected override ServicePermission GetPermission(GameControlsParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            GameControlsLogic.RequireSystem(Parameters.Emulator);
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    "Keyboard",
                    "Gamepad"
                FROM
                    "GameControls"
                WHERE
                    "ProfileId" = @ProfileId
                    AND "Emulator" = @Emulator;
                """;
            sql.Parameters.Add(new GameControlsLookupData(Auth.ProfileId!.Value, Parameters.Emulator));
            return await Context.ReadSql.ReadOptionalAsync<GameControlsV1>(sql, CancellationToken) ?? new GameControlsV1([], []);
        }
    }

    public sealed class UpdateGameControlsV1 : UserService<GameControlsParametersV1, GameControlsDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(GameControlsParametersV1 parameters) => ModuleRequirement.All("Library", "Emulation");
        protected override ServicePermission GetPermission(GameControlsParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            GameControlsLogic.RequireSystem(Parameters.Emulator);
            GameControlsLogic.Validate(Data.Keyboard, Data.Gamepad);
            var controls = new GameControlsData(Auth.ProfileId!.Value, Parameters.Emulator, Data.Keyboard, Data.Gamepad);
            await Context.WriteGameControlsAsync(controls, CancellationToken);
            return new UpdateResult(true);
        }
    }

    public sealed class ResetGameControlsV1 : UserService<GameControlsParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(GameControlsParametersV1 parameters) => ModuleRequirement.All("Library", "Emulation");
        protected override ServicePermission GetPermission(GameControlsParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnDelete()
        {
            GameControlsLogic.RequireSystem(Parameters.Emulator);
            var controls = new GameControlsLookupData(Auth.ProfileId!.Value, Parameters.Emulator);
            await Context.DeleteGameControlsAsync(controls, CancellationToken);
            return new UpdateResult(true);
        }
    }
}
