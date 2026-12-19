using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Account;
using Jularr.Backend.Data.Logic.Session;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Session;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Profile.V1
{
    // The TV and phone apps still read the profile list and select what they find: an account has exactly one profile, its hidden main profile.
    [ServiceEndpoint("GET", "/api/v1/profiles")]
    public sealed class ReadProfilesV1 : UserService<ReadProfilesParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<ProfileSelectionDetailsV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadProfilesParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(ReadProfilesParametersV1 parameters, Type resultType) => new("session.profile.read");
        protected override PageRequest GetPageRequest(ReadProfilesParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    profile."Id",
                    profile."DisplayName",
                    FALSE AS "IsLocked",
                    NULL::integer AS "PinLength",
                    (profile."OwnerAccountId" = @AccountId) AS "IsOwned"
                FROM
                    (
                        SELECT
                            accountProfile."ProfileId"
                        FROM
                            "AccountProfiles" AS accountProfile
                        INNER JOIN
                            "Profiles" AS candidate ON candidate."Id" = accountProfile."ProfileId"
                        WHERE
                            accountProfile."AccountId" = @AccountId
                        ORDER BY
                            (candidate."OwnerAccountId" = @AccountId) DESC,
                            candidate."Id"
                        LIMIT 1
                    ) AS main
                INNER JOIN
                    "Profiles" AS profile ON profile."Id" = main."ProfileId"
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Parameters.Add(new AccountParameters(Auth.AccountId!.Value));
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<ProfileSelectionDetailsV1>(sql, CancellationToken);
        }
    }

    // Selecting the main profile renews the session as before; any other profile does not exist for the account.
    [ServiceEndpoint("PUT", "/api/v1/auth/profile/{profileId:long}")]
    public sealed class SelectProfileV1 : UserService<SelectProfileParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<SelectProfileResultV1>()];
        protected override ModuleRequirement GetInstanceModules(SelectProfileParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(SelectProfileParametersV1 parameters, Type resultType) => new("session.profile.select");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            // Rotate the verified session context.
            var proof = new SessionParameters(Auth.SessionPublicId!.Value, Auth.SessionRevision!.Value, Auth.SessionTokenHash ?? throw new UnauthorizedAccessException("A session of the base host does not rotate."));
            var target = new AccountProfileData(Auth.AccountId!.Value, Parameters.ProfileId);
            var session = await Context.SelectMainSessionProfileAsync(proof, target, CancellationToken);
            return new SelectProfileResultV1(session);
        }
    }
}
