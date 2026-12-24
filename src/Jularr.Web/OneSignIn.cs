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
    /// At the start: what changed on the accounts while the new pages were off reaches base. Only an enabled Owner is raised; everything else takes
    /// something away. Nobody may keep more on base than the account allows; otherwise it throws and the program does not start.
    /// </summary>
    public async Task CatchUpAsync(PersonChangeAccounts accounts, CancellationToken ct)
    {
        var mapped = await accounts.ReadMappedPeopleAsync(ct);
        // The Owner comes first: only with another administrator can a former one be lowered or blocked.
        foreach (var owner in mapped.Where(m => m.IsEnabled && m.AccountRoleTypeId == AccountRoleType.Owner))
        {
            if (await users.FindByIdAsync(owner.BaseUserId, ct) is { } person && person.Role != Roles.Admin) await ChangeRoleAsync(person, Roles.Admin, ct);
        }

        var left = new List<Guid>();
        foreach (var account in mapped)
        {
            if (await users.FindByIdAsync(account.BaseUserId, ct) is not { } person) continue;
            var isKept = !account.IsEnabled && person.State == PersonState.Active && !await BlockAsync(person, ct);

            var role = AccountRoles.ToBase(account.AccountRoleTypeId);
            if (Rank(person.Role) > Rank(role)) isKept |= !await ChangeRoleAsync(person, role, ct);
            if (isKept) left.Add(person.Id);
        }

        if (left.Count > 0)
            throw new InvalidOperationException($"Base keeps more than the account allows for the person(s) {string.Join(", ", left)}: no other administrator can sign in.");
    }

    private static int Rank(string? role) => role == Roles.Admin ? 2 : role == JularrWebHost.MediaManagerRole ? 1 : 0;

    // false: nobody else could administer, the role stays
    private async Task<bool> ChangeRoleAsync(UserRow person, string role, CancellationToken ct)
    {
        if (!await users.TrySetRoleAsync(person.Id, role, ct)) return false;
        await EndAllAsync(person.Id, ct);        // as on the old side: another role signs the person out everywhere
        await audit.AddAsync(person.Name, "person.role", null, $"from the account, {person.Role} to {role}", ct);
        return true;
    }

    // false: nobody else could administer, the person stays
    private async Task<bool> BlockAsync(UserRow person, CancellationToken ct)
    {
        if (person.State == PersonState.Blocked) { await EndAllAsync(person.Id, ct); return true; }
        if (person.Role == Roles.Admin && person.State == PersonState.Active && await users.CountOtherActiveAdminsAsync(person.Id, ct) == 0) return false;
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
