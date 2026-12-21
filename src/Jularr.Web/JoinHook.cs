using Base.Accounts;
using Base.Core;
using Base.Data;
using Microsoft.Extensions.Logging;

namespace Jularr.Web;

/// <summary>
/// Stage 1.5: a person who joins through base (an invitation finished, a registration approved or signed in at once) gets a Jularr account with its main profile and the mapping, so the pages work for them at once.
/// A registration that still waits for the owner's approval makes nothing; the approval does. The rows are written INSIDE base's transaction (<see cref="JoinData"/>), so the person and the account commit
/// or roll back together. Refused (nothing of the person is kept) while Jularr has no first owner: only the setup's start makes the first owner (<c>SetupStartPage</c>), never an invitation.
/// </summary>
public sealed class JoinHook(ILogger<JoinHook> log) : IRegistrationHook
{
    public const string NotReady = "jularr_not_ready";

    public async ValueTask<Error?> JoinedAsync(SqlTx tx, PersonJoined joined, CancellationToken ct)
    {
        if (joined.Pending) return null;
        if (AccountRoles.FromBase(joined.Role) is not { } role)
        {
            log.LogWarning("The person {Person} joined with the role {Role}, which Jularr does not know; no account.", joined.UserId, joined.Role);
            return Error.Conflict(NotReady, "Jularr cannot make an account for this role.");
        }

        if (await JoinData.JoinAsync(tx, joined.UserId, joined.Name, role, ct) is null)
        {
            log.LogWarning("The person {Person} joined before Jularr's first owner exists; refused.", joined.UserId);
            return Error.Conflict(NotReady, "Jularr cannot make the account right now.");
        }

        return null;
    }
}

/// <summary>
/// The rows of a joining person, written in base's transaction (<see cref="SqlTx"/>, whose connection lives in base's schema, so every table is named with <c>public.</c>): the account, its one profile as the
/// main profile and the mapping, as the backend's own account creation makes them (<c>AccountLogic.CreateAccountAsync</c>, <c>ProfileLogic.CreateProfileAsync</c>; base hands a hook only its transaction,
/// so the backend's logic on its own connection cannot join it). The user name is the person's name made free (a number added), never an old account of the same name; the language is the instance's.
/// </summary>
public static class JoinData
{
    /// <summary>The account of the person: the one they have already, or a new one. Null while Jularr has no first owner (nothing is written).</summary>
    public static async ValueTask<long?> JoinAsync(SqlTx tx, Guid person, string name, string roleKey, CancellationToken ct)
    {
        // Jularr's triggers name their tables without a schema: for these statements the transaction's path is Jularr's own, then base's path again for the rest of base's work
        var path = (await tx.QueryAsync("SELECT current_setting('search_path')", r => r.GetString(0), ct))[0];
        await tx.QueryAsync("SELECT set_config('search_path', 'public', true)", r => r.GetString(0), ct);
        // a failing statement ends base's transaction anyway (nothing is kept), so the path is put back only after success
        var account = await WriteAsync(tx, person, name, roleKey, ct);
        await tx.QueryAsync("SELECT set_config('search_path', $1, true)", r => r.GetString(0), ct, path);
        return account;
    }

    private static async ValueTask<long?> WriteAsync(SqlTx tx, Guid person, string name, string roleKey, CancellationToken ct)
    {
        // the first owner was made by the setup's start (or the old setup); the row stays shared-locked against that start to the end of base's transaction
        var ready = await tx.QueryAsync("""SELECT "OwnerCreatedAt" IS NOT NULL FROM public."InstanceSetupState" WHERE "Id" = 1 FOR SHARE""", r => r.GetBoolean(0), ct);
        if (ready is not [true]) return null;
        var known = await tx.QueryAsync("""SELECT "AccountId" FROM public."AccountBaseUsers" WHERE "BaseUserId" = $1""", r => r.GetInt64(0), ct, person);
        if (known is [var account]) return account;

        var username = await FreeNameAsync(tx, name, ct);
        var made = await tx.QueryAsync("""
            INSERT INTO public."Accounts" ("Username", "DisplayName", "AccountRoleTypeId", "IsEnabled", "TranscodingPriority")
            SELECT $1, $1, t."Id", TRUE, t."Key" = 'owner' FROM public."AccountRoleTypes" t WHERE t."Key" = $2
            RETURNING "Id"
            """, r => r.GetInt64(0), ct, username, roleKey);
        if (made is not [var id]) return null;
        var profile = await tx.QueryAsync("""
            INSERT INTO public."Profiles" ("OwnerAccountId", "DisplayName", "UiLocaleId")
            SELECT $1, $2, s."UiLocaleId" FROM public."InstanceSettings" s WHERE s."Id" = 1
            RETURNING "Id"
            """, r => r.GetInt64(0), ct, id, username);
        if (profile is not [var main]) throw new InvalidOperationException("Jularr's instance settings are missing.");
        await tx.ExecAsync("""
            INSERT INTO public."AccountProfiles" ("AccountId", "ProfileId") VALUES ($1, $2);
            """, ct, id, main);
        await tx.ExecAsync("""UPDATE public."Accounts" SET "PwaMainProfileId" = $2 WHERE "Id" = $1""", ct, id, main);
        await tx.ExecAsync("""INSERT INTO public."AccountBaseUsers" ("AccountId", "BaseUserId") VALUES ($1, $2)""", ct, id, person);
        return id;
    }

    // base's names are 1 to 32 of a-z, 0-9, dot, dash and underscore; Jularr's need 3 to 32, and a taken one gets a number
    private static async ValueTask<string> FreeNameAsync(SqlTx tx, string name, CancellationToken ct)
    {
        var seed = name.Length < 3 ? name + "user" : name;
        seed = seed[..Math.Min(seed.Length, 28)];
        for (var number = 1; ; number++)
        {
            var candidate = number == 1 ? seed : seed + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var taken = await tx.QueryAsync("""SELECT 1 FROM public."Accounts" WHERE lower("Username"::text) = lower($1)""", r => r.GetInt32(0), ct, candidate);
            if (taken.Count == 0) return candidate;
        }
    }
}
