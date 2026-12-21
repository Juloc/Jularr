using Base.Accounts;
using Base.Core;
using Base.Data;
using Jularr.Backend.Service.Core;
using Microsoft.Extensions.Logging;

namespace Jularr.Web;

/// <summary>
/// Stage 1.5: a person who joins through base (an invitation finished, a registration approved or signed in at once) gets a Jularr account with its main profile and the mapping, so the pages work for them at once.
/// A registration that still waits for the owner's approval makes nothing; the approval does. The backend's own account logic runs INSIDE base's transaction (<see cref="SqlTx.Borrowed"/>,
/// <see cref="PersonChangeAccounts.JoinAsync"/>), so the person and the account commit or roll back together. Refused (nothing of the person is kept) while Jularr has no first owner:
/// only the setup's start makes the first owner (<c>SetupStartPage</c>), never an invitation.
/// </summary>
public sealed class JoinHook(PersonChangeAccounts accounts, ILogger<JoinHook> log) : IRegistrationHook
{
    public const string NotReady = "jularr_not_ready";

    public async ValueTask<Error?> JoinedAsync(SqlTx tx, PersonJoined joined, CancellationToken ct)
    {
        if (joined.Pending) return null;
        if (AccountRoles.TypeFromBase(joined.Role) is not { } role)
        {
            log.LogWarning("The person {Person} joined with the role {Role}, which Jularr does not know; no account.", joined.UserId, joined.Role);
            return Error.Conflict(NotReady, "Jularr cannot make an account for this role.");
        }

        var (connection, transaction) = tx.Borrowed;
        if (await accounts.JoinAsync(connection, transaction, joined.UserId, joined.Name, role, ct) is null)
        {
            log.LogWarning("The person {Person} joined before Jularr's first owner exists; refused.", joined.UserId);
            return Error.Conflict(NotReady, "Jularr cannot make the account right now.");
        }

        return null;
    }
}
