using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Account;
using Jularr.Backend.Data.Logic.Session;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Account;
using Jularr.Backend.Logic.Session;

namespace Jularr.Backend.Service.Core
{
    // What a change of a base person does to Jularr's own account, as the backend's own logic (Jularr.Web's person-changed hook calls this; the logic stays internal). One transaction per act;
    // every act can run again with the same result.
    public sealed class PersonChangeAccounts
    {
        private readonly SqlDatabase _database;

        internal PersonChangeAccounts(SqlDatabase database)
        {
            _database = database;
        }

        /// <summary>The account the person is mapped to; null when the person has none.</summary>
        public Task<long?> FindAccountAsync(Guid baseUserId, CancellationToken ct) =>
            RunAsync((ctx, token) => ctx.FindAccountOfPersonAsync(new PersonParameters(baseUserId), token), ct);

        /// <summary>Every base person that has an account, with that account's role and state.</summary>
        public Task<IReadOnlyList<MappedPersonData>> ReadMappedPeopleAsync(CancellationToken ct) => RunAsync((ctx, token) => ctx.ReadMappedPeopleAsync(token), ct);

        public Task<bool> HasAccountsAsync(CancellationToken ct) => RunAsync((ctx, token) => ctx.HasAccountsAsync(token), ct);

        /// <summary>The password this host holds for every mapped base person that has one.</summary>
        public Task<IReadOnlyList<MappedPasswordData>> ReadMappedPasswordsAsync(CancellationToken ct) => RunAsync((ctx, token) => ctx.ReadMappedPasswordsAsync(token), ct);

        /// <summary>Whether the person set or changed a password on base after that moment.</summary>
        public Task<bool> HasPasswordSetOnBaseSinceAsync(Guid baseUserId, DateTime since, CancellationToken ct) =>
            RunAsync((ctx, token) => ctx.HasPasswordSetOnBaseSinceAsync(new PersonSinceParameters(baseUserId, since), token), ct);

        /// <summary>The base sessions that are still live although their row here is revoked.</summary>
        public Task<IReadOnlyList<BaseSessionRefData>> ReadRevokedLiveBaseSessionsAsync(CancellationToken ct) => RunAsync((ctx, token) => ctx.ReadRevokedLiveBaseSessionsAsync(token), ct);

        /// <summary>The accounts whose person replaced the password on base since it was last set here; empty where base never ran.</summary>
        public Task<IReadOnlyList<long>> ReadAccountsWithPasswordReplacedOnBaseAsync(CancellationToken ct) =>
            RunAsync((ctx, token) => ctx.ReadAccountsWithPasswordReplacedOnBaseAsync(token), ct);

        /// <summary>Whether this is the only enabled Owner account.</summary>
        public Task<bool> IsLastOwnerAsync(long accountId, CancellationToken ct) => RunAsync((ctx, token) => ctx.IsLastOwnerAsync(accountId, token), ct);

        /// <summary>Revokes the rows whose base session base no longer holds.</summary>
        public Task RevokeEndedBaseSessionsAsync(CancellationToken ct) => RunAsync(async (ctx, token) =>
        {
            await ctx.RevokeEndedBaseSessionsAsync(token);
            return 0;
        }, ct);

        /// <summary>
        /// A person who joined through base gets an account, its profile and the mapping INSIDE base's transaction (the transaction base's hook hands over, read through <c>SqlTx.Borrowed</c> here):
        /// the person and the account commit or roll back together. Null while Jularr has no first owner (nothing is written; the hook refuses the join).
        /// </summary>
        public async Task<long?> JoinAsync(Base.Data.SqlTx baseTransaction, Guid baseUserId, string name, AccountRoleType role, CancellationToken ct)
        {
            // base's own view of the hook's transaction; its connection stays inside the backend (no Npgsql type in this contract)
            var (connection, transaction) = baseTransaction.Borrowed;
            await using var borrowed = await SqlContext.BorrowAsync(connection, transaction, ct);
            var account = await new LogicContext(borrowed).JoinPersonAsync(baseUserId, name, role, ct);
            await borrowed.CommitAsync(ct);
            return account;
        }

        /// <summary>Disables the account (the credential revision rises once, which ends the paired devices) and ends every session row.</summary>
        public Task BlockAsync(long accountId, CancellationToken ct) => RunAsync(async (ctx, token) =>
        {
            var account = new AccountParameters(accountId);
            await ctx.DisableAccountAsync(account, token);
            await ctx.EndAccountSessionsAsync(account, false, token);
            return 0;
        }, ct);

        public Task UnblockAsync(long accountId, CancellationToken ct) => RunAsync(async (ctx, token) =>
        {
            await ctx.EnableAccountAsync(new AccountParameters(accountId), token);
            return 0;
        }, ct);

        public Task SetRoleAsync(long accountId, AccountRoleType role, CancellationToken ct) => RunAsync(async (ctx, token) =>
        {
            await ctx.SetAccountRoleAsync(new AccountRoleParameters(accountId, role), token);
            return 0;
        }, ct);

        /// <summary>Ends every session row of the account; the credential revision rises only when something was live.</summary>
        public Task EndSessionsAsync(long accountId, CancellationToken ct) => RunAsync(async (ctx, token) =>
        {
            await ctx.EndAccountSessionsAsync(new AccountParameters(accountId), true, token);
            return 0;
        }, ct);

        private async Task<T> RunAsync<T>(Func<LogicContext, CancellationToken, Task<T>> act, CancellationToken ct)
        {
            await using var transaction = new SqlContext(_database);
            await transaction.BeginAsync(SqlAccessMode.ReadWrite, cancellationToken: ct);
            var result = await act(new LogicContext(transaction), ct);
            await transaction.CommitAsync(ct);
            return result;
        }
    }
}
