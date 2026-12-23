using Base.Accounts;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Service.Core;
using Microsoft.Extensions.Logging;

namespace Jularr.Web;

/// <summary>
/// Base as the one sign-in of a program that serves the old pages too: what ends a session or changes an account on the old pages reaches base in the same
/// step, through base's own stores. The person-changed hooks are not told (they would write the account the caller is writing).
/// </summary>
public sealed class OneSignIn(UserStore users, SessionStore sessions, RememberedDeviceStore devices, AuditStore audit, ILogger<OneSignIn> log) : HostSignIn
{
    public override bool IsBase => true;

    protected override Task EndBaseSessionAsync(Guid basePersonId, Guid baseSessionId, CancellationToken ct) => sessions.DeleteByIdAsync(basePersonId, baseSessionId, ct);

    public override async Task AccountChangedAsync(AccountChange change, CancellationToken ct)
    {
        if (await users.FindByIdAsync(change.BasePersonId, ct) is not { } person) return;
        var role = AccountRoles.ToBase(change.Role);
        var roleChanged = change.Role != change.OldRole && role != person.Role;
        if (!change.IsEnabled)
        {
            if (!await BlockAsync(person, ct)) throw LastAdministrator();
        }
        else if (!change.WasEnabled && person.State == PersonState.Blocked)
        {
            await users.SetStateAsync(person.Id, PersonState.Active, ct);
            await audit.AddAsync(person.Name, "person.unblock", null, "from the account", ct);
        }

        if (roleChanged)
        {
            if (!await users.TrySetRoleAsync(person.Id, role, ct)) throw LastAdministrator();
            await EndAllAsync(person.Id, ct);        // as on the old side: another role signs the person out everywhere
            await audit.AddAsync(person.Name, "person.role", null, $"from the account, {person.Role} to {role}", ct);
        }
    }

    /// <summary>
    /// At the start: what changed on the accounts while the new pages were off reaches base, only in the direction that takes something away. A disabled
    /// account's person is blocked and a person whose account has a lower role gets that role; nobody is unblocked or raised.
    /// </summary>
    public async Task CatchUpAsync(PersonChangeAccounts accounts, CancellationToken ct)
    {
        foreach (var mapped in await accounts.ReadMappedPeopleAsync(ct))
        {
            if (await users.FindByIdAsync(mapped.BaseUserId, ct) is not { } person) continue;
            if (!mapped.IsEnabled && person.State == PersonState.Active && !await BlockAsync(person, ct))
                log.LogWarning("The person {Person} has a disabled account and is base's last administrator: not blocked.", person.Id);

            var role = AccountRoles.ToBase(mapped.AccountRoleTypeId);
            if (Rank(person.Role) <= Rank(role)) continue;
            if (!await users.TrySetRoleAsync(person.Id, role, ct)) { log.LogWarning("The person {Person} is base's last administrator: the role stays.", person.Id); continue; }
            await EndAllAsync(person.Id, ct);
            await audit.AddAsync(person.Name, "person.role", null, $"from the account, {person.Role} to {role}", ct);
        }
    }

    private static int Rank(string? role) => role == Roles.Admin ? 2 : role == JularrWebHost.MediaManagerRole ? 1 : 0;

    // false: the person is base's last administrator
    private async Task<bool> BlockAsync(UserRow person, CancellationToken ct)
    {
        if (person.State == PersonState.Blocked) { await EndAllAsync(person.Id, ct); return true; }
        if (person.Role == Roles.Admin && person.State == PersonState.Active && await users.CountActiveAdminsAsync(ct) <= 1) return false;
        await users.SetStateAsync(person.Id, PersonState.Blocked, ct);
        await EndAllAsync(person.Id, ct);
        await audit.AddAsync(person.Name, "person.block", null, "from the account", ct);
        return true;
    }

    private async Task EndAllAsync(Guid person, CancellationToken ct)
    {
        await sessions.DeleteAllOfAsync(person, ct);
        await devices.ForgetAllAsync(person, ct);
    }

    private static DataValidationException LastAdministrator() => new(nameof(AccountRoleType), "invalid_transition");
}
