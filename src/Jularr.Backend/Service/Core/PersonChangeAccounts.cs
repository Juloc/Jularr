using System.Security;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Account;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Account;
using Jularr.Backend.Logic.Instance;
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

        /// <summary>
        /// A person who joined through base (an invitation finished, a registration approved or signed in at once) gets an account with its main profile and the mapping, in one transaction.
        /// The user name is the person's name, made free when an old account holds it (a number added), so a new person never takes over an old account. The language is the instance's.
        /// A person who has an account keeps it (a repeat makes nothing). Null when no account can be made yet: there is no owner (the setup has not made one).
        /// </summary>
        public Task<long?> JoinAsync(Guid baseUserId, string name, AccountRoleType role, CancellationToken ct) => RunAsync<long?>(async (ctx, token) =>
        {
            if (await ctx.FindAccountOfPersonAsync(new PersonParameters(baseUserId), token) is { } known)
            {
                return known;
            }

            var locale = (await ctx.ReadInitialInstanceSettingsAsync(token)).UiLocaleId;
            var username = await ctx.UniqueUsernameAsync(name, token);
            long? account;
            try
            {
                account = await ctx.CreateAccountAsync(new AccountCreationData(username, null, username, true, null, role), locale, token);
            }
            catch (SecurityException)
            {
                return null;
            }

            if (account is { } id)
            {
                await ctx.MapPersonAsync(new PersonAccountParameters(id, baseUserId), token);
            }

            return account;
        }, ct);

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
