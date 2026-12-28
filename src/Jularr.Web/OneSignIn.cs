using System.Text.Json;
using Base.Accounts;
using Base.Web.Settings;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Service.Core;
using Microsoft.Extensions.Logging;

namespace Jularr.Web;

/// <summary>
/// Base as the one sign-in of a program that serves the old pages too: what ends a session or changes an account on the old pages reaches base in the same
/// step, through base's own stores. The person-changed hooks are not told (they would write the account the caller is writing).
/// </summary>
public sealed class OneSignIn(UserStore users, SessionStore sessions, RememberedDeviceStore devices, AuditStore audit, PeopleImport people, SettingsStore settings, ILogger<OneSignIn> log) : HostSignIn
{
    /// <summary>The person's setting that says which change of the old host's password base has seen, and when.</summary>
    private const string OldPasswordKey = "jularr.old_password";

    public override bool IsBase => true;

    protected override Task EndBaseSessionAsync(Guid basePersonId, Guid baseSessionId, CancellationToken ct) => sessions.DeleteByIdAsync(basePersonId, baseSessionId, ct);

    public override async Task AccountChangedAsync(AccountChange change, CancellationToken ct)
    {
        if (await users.FindByIdAsync(change.BasePersonId, ct) is not { } person) return;
        if (!change.IsEnabled && !await BlockAsync(person, ct)) throw LastAdministrator();

        var role = AccountRoles.ToBase(change.Role);
        if (change.Role != change.OldRole && Rank(role) < Rank(person.Role) && !await ChangeRoleAsync(person, role, ct)) throw LastAdministrator();
    }

    public override async Task AccountCommittedAsync(AccountChange change, CancellationToken ct)
    {
        if (await users.FindByIdAsync(change.BasePersonId, ct) is not { } person) return;
        if (change.IsEnabled && !change.WasEnabled && person.State == PersonState.Blocked)
        {
            await users.SetStateAsync(person.Id, PersonState.Active, ct);
            await audit.AddAsync(person.Name, "person.unblock", null, "from the account", ct);
        }

        var role = AccountRoles.ToBase(change.Role);
        if (change.Role != change.OldRole && Rank(role) > Rank(person.Role)) await ChangeRoleAsync(person, role, ct);
    }

    /// <summary>
    /// At the start: what changed here while the new pages were off reaches base, and what changed on base while the old pages could not hear it reaches the
    /// accounts. Only an enabled Owner is raised; everything else takes something away. It ends with an enabled Owner who is an active administrator on base,
    /// and with nobody who keeps more on base than the account allows; otherwise it throws and the program does not start.
    /// </summary>
    public async Task CatchUpAsync(PersonChangeAccounts accounts, CancellationToken ct)
    {
        foreach (var ended in await accounts.ReadRevokedLiveBaseSessionsAsync(ct)) await EndBaseSessionAsync(ended.BaseUserId, ended.BaseSessionId, ct);
        await TakeOverPasswordsAsync(accounts, ct);

        var mapped = await accounts.ReadMappedPeopleAsync(ct);

        // The Owner comes first: only with another administrator can a former one be lowered or blocked. Raised only while no enabled Owner administers base.
        var administered = await HasOwnerAsync(accounts, ct);
        foreach (var owner in mapped.Where(m => m.IsEnabled && m.AccountRoleTypeId == AccountRoleType.Owner))
        {
            if (await users.FindByIdAsync(owner.BaseUserId, ct) is not { } person || person.Role == Roles.Admin) continue;
            if (administered) log.LogWarning("The person {Person} has an Owner account and is no administrator on base; another Owner is one, so the role stays.", person.Id);
            else await ChangeRoleAsync(person, Roles.Admin, ct);
        }

        var left = new List<Guid>();
        foreach (var account in mapped)
        {
            if (await users.FindByIdAsync(account.BaseUserId, ct) is not { } person) continue;
            var isKept = false;
            if (!account.IsEnabled)
            {
                isKept = person.State == PersonState.Active && !await BlockAsync(person, ct);
            }
            else if (person.State == PersonState.Blocked && await accounts.FindAccountAsync(person.Id, ct) is { } blocked && !await accounts.IsLastOwnerAsync(blocked, ct))
            {
                await accounts.BlockAsync(blocked, ct);
                log.LogWarning("The account {Account} is disabled: its person {Person} is blocked on base.", blocked, person.Id);
            }

            var role = AccountRoles.ToBase(account.AccountRoleTypeId);
            if (Rank(person.Role) > Rank(role)) isKept |= !await ChangeRoleAsync(person, role, ct);
            if (isKept) left.Add(person.Id);
        }

        if (left.Count > 0)
            throw new InvalidOperationException($"Base keeps more than the account allows for the person(s) {string.Join(", ", left)}: no other administrator can sign in.");
        if (await accounts.HasAccountsAsync(ct) && !await HasOwnerAsync(accounts, ct))
            throw new InvalidOperationException("No enabled Owner account belongs to an active administrator of base: nobody could administer the server.");
    }

    private async Task<bool> HasOwnerAsync(PersonChangeAccounts accounts, CancellationToken ct)
    {
        foreach (var owner in (await accounts.ReadMappedPeopleAsync(ct)).Where(m => m.IsEnabled && m.AccountRoleTypeId == AccountRoleType.Owner))
        {
            if (await users.FindByIdAsync(owner.BaseUserId, ct) is { State: PersonState.Active, Role: Roles.Admin }) return true;
        }

        return false;
    }

    // A password changed here since base last saw it replaces the person's password on base, as the import brought it over. Not an older one (a restored
    // database), and never over a password the person set on base meanwhile: then only the sessions end.
    private async Task TakeOverPasswordsAsync(PersonChangeAccounts accounts, CancellationToken ct)
    {
        foreach (var old in await accounts.ReadMappedPasswordsAsync(ct))
        {
            if (await users.FindByIdAsync(old.BaseUserId, ct) is not { Outside: false } person) continue;
            var seen = (await settings.GetAllAsync(person.Id, ct)).TryGetValue(OldPasswordKey, out var stored) ? JsonSerializer.Deserialize<SeenPassword>(stored) : null;
            if (seen is not null && old.ChangedAt <= seen.Changed) continue;
            var at = DateTime.UtcNow;
            if (person.PasswordHash != LegacyHashes.Store(old.PasswordHash))
            {
                var since = seen?.At ?? old.ChangedAt;
                if (await accounts.HasPasswordSetOnBaseSinceAsync(person.Id, since, ct))
                {
                    await EndAllAsync(person.Id, ct);
                    log.LogWarning("The person {Person} has a password set on base since: it stays, their sessions ended.", person.Id);
                    at = since;        // base's password has to stay after a later change here as well
                }
                else if (!await people.ReplacePasswordAsync(person.Id, old.PasswordHash, ct))
                {
                    await EndAllAsync(person.Id, ct);
                    log.LogWarning("The person {Person} keeps the password they have on base, which an import may not replace; their sessions ended.", person.Id);
                }
            }

            await settings.SetAsync(person.Id, OldPasswordKey, JsonSerializer.Serialize(new SeenPassword(old.ChangedAt, at)), ct);
        }
    }

    private sealed record SeenPassword(DateTime Changed, DateTime At);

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
