using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Account.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.Admin.Account.V1
{
    [ServiceEndpoint("GET", "/api/v1/admin/profiles")]
    public sealed class ReadProfileChoicesV1 : AdminService<ReadProfileChoicesParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<ProfileChoiceV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadProfileChoicesParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(ReadProfileChoicesParametersV1 parameters, Type resultType) => new("accounts.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    profile."Id" AS "ProfileId",
                    profile."DisplayName",
                    account."DisplayName" AS "AccountName"
                FROM
                    "Profiles" AS profile
                    JOIN "Accounts" AS account ON account."Id" = profile."OwnerAccountId"
                ORDER BY
                    lower(profile."DisplayName"),
                    profile."Id";
                """;
            return new BaseDataList<ProfileChoiceV1>(await Context.ReadSql.ReadListAsync<ProfileChoiceV1>(sql, CancellationToken));
        }
    }
}
