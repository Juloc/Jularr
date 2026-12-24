using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.Logic.Session;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Session;

namespace Jularr.Backend.Service.Core
{
    // Who signs browsers in. This is the default: this host's own sign-in, and nothing to tell anybody. The program that serves base's pages too registers
    // its own (Jularr.Web): then there is one sign-in, base's, and what ends a session or changes an account here reaches base in the same step.
    public class HostSignIn
    {
        /// <summary>True when base is the one sign-in: this host writes no password, and its own cookie signs in nothing but a paired device.</summary>
        public virtual bool IsBase => false;

        /// <summary>Asked by every service that would write or take a password, or sign a browser in by itself.</summary>
        public void RequireOwnSignIn()
        {
            if (IsBase)
            {
                throw new DataValidationException("Password", "sign_in_elsewhere");
            }
        }

        /// <summary>Ends a session of base (only asked when <see cref="IsBase"/>).</summary>
        protected virtual Task EndBaseSessionAsync(Guid basePersonId, Guid baseSessionId, CancellationToken ct) => Task.CompletedTask;

        /// <summary>
        /// An administrator changes the role or the state of an account that has a base person: what the change takes away reaches base now, before the
        /// account is committed. A refusal (base's last administrator) throws and undoes the change.
        /// </summary>
        public virtual Task AccountChangedAsync(AccountChange change, CancellationToken ct) => Task.CompletedTask;

        /// <summary>The same change once the account is committed: only now does base give the person more (a higher role, an unblock).</summary>
        public virtual Task AccountCommittedAsync(AccountChange change, CancellationToken ct) => Task.CompletedTask;

        // The base session behind a revoked row ends with it.
        internal async Task RowRevokedAsync(LogicContext context, SessionRevocationData row, CancellationToken ct)
        {
            if (IsBase && await context.ReadBaseSessionOfRowAsync(row, ct) is { } behind)
            {
                await EndBaseSessionAsync(behind.BaseUserId, behind.BaseSessionId, ct);
            }
        }
    }

    /// <summary>A change of an account's role or state: what it was, what it is now, and the base person of the account.</summary>
    public sealed record AccountChange(Guid BasePersonId, AccountRoleType OldRole, bool WasEnabled, AccountRoleType Role, bool IsEnabled);
}
