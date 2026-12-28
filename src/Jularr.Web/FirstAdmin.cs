using Base.Accounts;

namespace Jularr.Web;

/// <summary>Only the administrator who did base's first setup becomes Jularr's first owner: the oldest active administrator (one invited or let in by the emergency access later never does).</summary>
public static class FirstAdmin
{
    public static async Task<bool> IsAsync(UserStore users, Guid person, CancellationToken ct) =>
        (await users.ListAsync(ct)).Where(p => p.Role == Roles.Admin && p.State == PersonState.Active).OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).FirstOrDefault()?.Id == person;
}
