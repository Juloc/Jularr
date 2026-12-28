using System.Text.Json;
using Base.Accounts;
using Base.Web.Settings;
using Microsoft.Extensions.Logging;

namespace Jularr.Web;

/// <summary>
/// The people import (stage 1.2): every account of the old host without a base person becomes one through base's <see cref="PeopleImport"/>, and the mapping is stored.
/// A refused account, or one without a password, is skipped and logged once with its Jularr id and the reason (never the name, never a hash). A second run finds nothing new
/// except what was skipped before, which is skipped and logged again, and changes nothing. No hashing here: the hash goes to base as it is.
/// A person and the mapping commit together. A person without a mapping (the database was restored to before the import) is taken again for the account it was
/// made from, recognised by what the import wrote, never by the name.
/// The old UI language (the account's profile, else the instance default) becomes the person's own base setting <c>lang</c>, for every mapped person that has none yet, so a person imported earlier gets it on the next run.
/// </summary>
public sealed class AccountImport(AccountImportData data, PeopleImport people, SettingsStore settings, SettingRules rules, ILogger<AccountImport> log)
{
    public const string SwitchName = "JULARR_IMPORT_PEOPLE";

    public static bool IsOn(string? setting) => string.Equals(setting?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    public async Task<ImportSummary> RunAsync(CancellationToken ct = default)
    {
        int imported = 0, skipped = 0;
        foreach (var account in await data.PendingAsync(ct))
        {
            if (account.PasswordHash is null) { Skip(account.Id, "no.password"); skipped++; continue; }
            var role = AccountRoles.ToBase(account.RoleKey);
            var reference = $"jularr-account:{account.Id}:{account.CreatedAt.ToUniversalTime():O}";
            if (await people.FindAsync(reference, account.PasswordHash, ct) is { } known && await data.MapAsync(account.Id, known, ct)) { imported++; continue; }
            var result = await people.ImportAsync(account.Username, account.PasswordHash, role, blocked: !account.IsEnabled, reference,
                (transaction, person, token) => AccountImportData.MapAsync(transaction, account.Id, person, token), ct);
            if (!result.Ok) { Skip(account.Id, result.Error!.Code); skipped++; continue; }
            imported++;
        }
        await ApplyLanguagesAsync(ct);
        log.LogInformation("People import: {Imported} imported, {Skipped} skipped", imported, skipped);
        return new(imported, skipped);
    }

    private async Task ApplyLanguagesAsync(CancellationToken ct)
    {
        var rule = rules.Find(SettingScope.Person, "lang");
        if (rule is null) return;
        foreach (var person in await data.LocalesAsync(ct))
        {
            var language = person.Locale?.Split('-', '_')[0].Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(language)) continue;
            if ((await settings.GetAllAsync(person.BaseUserId, ct)).ContainsKey("lang")) continue;   // the person's own choice (or an earlier run) stays
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(language));
            if (rule.Normalize(doc.RootElement.Clone()) is not { } stored) { log.LogWarning("People import: account {AccountId} language not offered by base, left unset", person.AccountId); continue; }
            await settings.SetAsync(person.BaseUserId, "lang", stored, ct);
        }
    }

    private void Skip(long id, string reason) => log.LogWarning("People import: account {AccountId} skipped ({Reason})", id, reason);
}

public sealed record ImportSummary(int Imported, int Skipped);
