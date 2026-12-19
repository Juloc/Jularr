using Base.Accounts;
using Microsoft.Extensions.Logging;

namespace Jularr.Web;

/// <summary>
/// The people import (stage 1.2): every account of the old host without a base person becomes one through base's <see cref="PeopleImport"/>, and the mapping is stored.
/// A refused account, or one without a password, is skipped and logged once with its Jularr id and the reason (never the name, never a hash). A second run finds nothing new
/// except what was skipped before, which is skipped and logged again, and changes nothing. No hashing here: the hash goes to base as it is.
/// </summary>
public sealed class AccountImport(AccountImportData data, PeopleImport people, ILogger<AccountImport> log)
{
    public const string SwitchName = "JULARR_IMPORT_PEOPLE";

    public static bool IsOn(string? setting) => string.Equals(setting?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    public async Task<ImportSummary> RunAsync(CancellationToken ct = default)
    {
        int imported = 0, skipped = 0;
        foreach (var account in await data.PendingAsync(ct))
        {
            if (account.PasswordHash is null) { Skip(account.Id, "no.password"); skipped++; continue; }
            var role = PeopleImportRoles.Map(account.RoleKey);
            var result = await people.ImportAsync(account.Username, account.PasswordHash, role, blocked: !account.IsEnabled, ct);
            if (!result.Ok) { Skip(account.Id, result.Error!.Code); skipped++; continue; }
            await data.MapAsync(account.Id, result.Value, ct);
            imported++;
        }
        log.LogInformation("People import: {Imported} imported, {Skipped} skipped", imported, skipped);
        return new(imported, skipped);
    }

    private void Skip(long id, string reason) => log.LogWarning("People import: account {AccountId} skipped ({Reason})", id, reason);
}

public sealed record ImportSummary(int Imported, int Skipped);
