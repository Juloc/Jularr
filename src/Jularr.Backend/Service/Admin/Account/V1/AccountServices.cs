using System.Data;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Account.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Account;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Account;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.Admin.Account.V1
{
    [ServiceEndpoint("GET", "/api/v1/admin/accounts")]
    public sealed class ReadAccountsV1 : AdminService<ReadAccountsParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<AccountDetailsV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadAccountsParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(ReadAccountsParametersV1 parameters, Type resultType) => new("accounts.read");
        protected override PageRequest GetPageRequest(ReadAccountsParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            // Bounded account directory.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    account."Id",
                    account."Username",
                    account."Email",
                    account."DisplayName",
                    account."AccountRoleTypeId",
                    account."IsEnabled",
                    account."EmailVerifiedAt",
                    account."UpdatedAt",
                    account."MayConfirmSources",
                    account."TranscodingPriority",
                    account."MayDownload"
                FROM
                    "Accounts" AS account
                ORDER BY
                    account."DisplayName",
                    account."Id"
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<AccountDetailsV1>(sql, CancellationToken);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/admin/accounts/{accountId:long}")]
    public sealed class ReadAccountV1 : AdminService<AccountParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<AccountDetailsV1>()];
        protected override ModuleRequirement GetInstanceModules(AccountParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(AccountParametersV1 parameters, Type resultType) => new("accounts.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // Keep credentials private.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    account."Id",
                    account."Username",
                    account."Email",
                    account."DisplayName",
                    account."AccountRoleTypeId",
                    account."IsEnabled",
                    account."EmailVerifiedAt",
                    account."UpdatedAt",
                    account."MayConfirmSources",
                    account."TranscodingPriority",
                    account."MayDownload"
                FROM
                    "Accounts" AS account
                WHERE
                    account."Id" = @AccountId;
                """;
            sql.Parameters.Add(Parameters);
            return await Context.ReadRequiredAsync<AccountDetailsV1>(sql, CancellationToken);
        }
    }

    [ServiceEndpoint("PUT", "/api/v1/admin/accounts/{accountId:long}")]
    public sealed class UpdateAccountV1 : AdminService<AccountParametersV1, UpdateAccountDataV1>
    {
        private readonly HostSignIn _signIn;
        private AccountChange? _change;

        internal UpdateAccountV1(HostSignIn signIn)
        {
            _signIn = signIn;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(AccountParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(AccountParametersV1 parameters, Type resultType) => new("accounts.update");
        protected override IsolationLevel? GetTransaction(AccountParametersV1 parameters) => IsolationLevel.Serializable;

        protected override async Task<IServiceOutput> OnUpdate()
        {
            // Complete account replacement.
            var data = new AccountUpdateData(Parameters.AccountId, Data.DisplayName, Data.AccountRoleTypeId, Data.IsEnabled, Data.MayConfirmSources, Data.TranscodingPriority, Data.MayDownload);
            var before = _signIn.IsBase ? await Context.ReadAccountStateAsync(Parameters.AccountId, CancellationToken) : null;
            _change = null;
            await Context.UpdateAccountAsync(data, CancellationToken);

            // base loses what the account loses in the same step (a refusal undoes the change here) and gains only after the commit
            if (before is not null && await Context.FindPersonOfAccountAsync(Parameters.AccountId, CancellationToken) is { } person)
            {
                _change = new AccountChange(person, before.AccountRoleTypeId, before.IsEnabled, Data.AccountRoleTypeId, Data.IsEnabled);
                await _signIn.AccountChangedAsync(_change, CancellationToken);
            }

            return new UpdateResult(true);
        }

        protected override void OnCommitted()
        {
            if (_change is { } change) _signIn.AccountCommittedAsync(change, CancellationToken.None).GetAwaiter().GetResult();
        }
    }

    [ServiceEndpoint("PUT", "/api/v1/admin/accounts/{accountId:long}/flags")]
    public sealed class UpdateAccountFlagsV1 : AdminService<AccountParametersV1, UpdateAccountFlagsDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(AccountParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(AccountParametersV1 parameters, Type resultType) => new("accounts.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            await Context.UpdateAccountFlagsAsync(new AccountFlagsData(Parameters.AccountId, Data.MayConfirmSources, Data.TranscodingPriority, Data.MayDownload), CancellationToken);
            return new UpdateResult(true);
        }
    }
}
