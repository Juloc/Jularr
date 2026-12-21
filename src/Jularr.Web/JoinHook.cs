using Base.Accounts;
using Base.Core;
using Base.Data;
using Jularr.Backend.Service.Core;
using Microsoft.Extensions.Logging;

namespace Jularr.Web;

/// <summary>
/// Stage 1.5: a person who joins through base (an invitation finished, a registration approved or signed in at once) gets a Jularr account with its main profile and the mapping, so the pages work for them at once.
/// A registration that still waits for the owner's approval makes nothing; the approval does. The account is written in Jularr's own transaction while base's is open: when base's is undone after it, the account
/// stays unmapped to any real person and harms nothing (its user name was made free, so it never blocks a later try). Refused (nothing of the person is kept) when Jularr cannot make the account yet.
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

        if (await accounts.JoinAsync(joined.UserId, joined.Name, role, ct) is null)
        {
            log.LogWarning("The person {Person} joined, but Jularr could not make the account (no owner yet, or the name was taken at the same moment).", joined.UserId);
            return Error.Conflict(NotReady, "Jularr cannot make the account right now.");
        }

        return null;
    }
}
