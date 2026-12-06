using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Home.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Home.V1
{
    /// <summary>
    /// The TV's colours: the current profile's accent, the one chosen in the web's settings. So the TV follows the web with no app update.
    /// </summary>
    [ServiceEndpoint("GET", "/api/v1/tv/look")]
    public sealed class ReadTvLookV1 : UserService<TvLookParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<TvLookV1>()];
        protected override ModuleRequirement GetInstanceModules(TvLookParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(TvLookParametersV1 parameters, Type resultType) => new("profile.self.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    profile."AccentHex"
                FROM
                    "Profiles" AS profile
                WHERE
                    profile."Id" = @ProfileId;
                """;
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            return await Context.ReadSql.ReadRequiredAsync<TvLookV1>(sql, CancellationToken);
        }
    }
}
