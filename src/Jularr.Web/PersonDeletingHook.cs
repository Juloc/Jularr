using Base.Accounts;
using Base.Service;
using Jularr.Backend.Service.Core;

namespace Jularr.Web;

/// <summary>
/// A person deleted on base's page takes their Jularr account out of use: it is disabled and every session and paired device of it ends (the account and
/// what belongs to it stay). The person of Jularr's only owner is not deleted.
/// </summary>
public sealed class PersonDeletingHook(PersonChangeAccounts accounts) : IPersonDeleting
{
    public const string LastOwner = "people.delete.last_owner";

    public IReadOnlyList<PersonDeleteChoice> Choices(Guid personId) => [];

    public async ValueTask<string?> VetoAsync(Guid personId, Caller admin, CancellationToken ct) =>
        await accounts.FindAccountAsync(personId, ct) is { } account && await accounts.IsLastOwnerAsync(account, ct) ? LastOwner : null;

    public async Task OnDeletedAsync(Guid personId, string chosenKey, CancellationToken ct)
    {
        if (await accounts.FindAccountAsync(personId, ct) is { } account) await accounts.BlockAsync(account, ct);
    }
}
