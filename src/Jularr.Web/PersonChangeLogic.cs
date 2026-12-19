using Base.Accounts;
using Microsoft.Extensions.Logging;

namespace Jularr.Web;

/// <summary>What a change of a base person does to Jularr's own account (stage 1.3b). Every branch can run again with the same result.</summary>
public sealed class PersonChangeLogic(PersonChangeData data, ILogger<PersonChangeLogic> log)
{
    public async Task ApplyAsync(PersonChange change, CancellationToken ct)
    {
        if (await data.FindAccountAsync(change.PersonId, ct) is not { } account)
        {
            log.LogDebug("The person {Person} has no Jularr account; nothing to do for {Kind}.", change.PersonId, change.Kind);
            return;
        }

        switch (change.Kind)
        {
            case PersonChangeKind.Blocked:
                await data.DisableAsync(account, ct);
                await data.RevokeSessionsAsync(account, ct);
                break;
            case PersonChangeKind.Unblocked:
                await data.EnableAsync(account, ct);
                break;
            case PersonChangeKind.RoleChanged:
                if (AccountRoles.FromBase(change.NewRole) is { } role) await data.SetRoleAsync(account, role, ct);
                else log.LogWarning("The role {Role} of person {Person} is unknown to Jularr; the account keeps its role.", change.NewRole, change.PersonId);
                break;
            case PersonChangeKind.PasswordChanged:
            case PersonChangeKind.SignedOutEverywhere:
                await data.EndSessionsAsync(account, ct);
                break;
        }
    }
}
