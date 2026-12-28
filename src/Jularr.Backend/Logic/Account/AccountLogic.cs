using System.Security;
using System.Security.Cryptography;
using System.Text;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.Logic.Account;
using Jularr.Backend.Data.Logic.Authentication;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.Logic.Session;
using Jularr.Backend.Data.Logic.Setup;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Instance;
using Jularr.Backend.Logic.Localization;
using Jularr.Backend.Logic.Profile;
using Jularr.Backend.Logic.Session;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Jularr.Backend.Logic.Account
{
    internal static class AccountLogic
    {
        private static readonly PasswordHasher<AccountAuthenticationData> PasswordHasher = new(Options.Create(new PasswordHasherOptions { IterationCount = 600_000 }));
        private static readonly AccountAuthenticationData MissingAccount = new(1, 1, null, false, false);
        private static readonly string MissingPasswordHash = PasswordHasher.HashPassword(MissingAccount, Guid.NewGuid().ToString());

        // Only the switches; the role and state stay, so no session ends and no other admin's change is undone.
        public static async Task UpdateAccountFlagsAsync(this LogicContext ctx, AccountFlagsData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Accounts" AS account
                SET
                    "MayConfirmSources" = @MayConfirmSources,
                    "TranscodingPriority" = @TranscodingPriority,
                    "MayDownload" = coalesce(@MayDownload, account."MayDownload"),
                    "UpdatedAt" = clock_timestamp()
                WHERE
                    account."Id" = @Id;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new KeyNotFoundException("The account was not found.");
            }
        }

        public static async Task UpdateAccountAsync(this LogicContext ctx, AccountUpdateData data, CancellationToken ct)
        {
            // Retain an enabled Owner.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Accounts" AS account
                SET
                    "DisplayName" = @DisplayName,
                    "AccountRoleTypeId" = @AccountRoleTypeId,
                    "IsEnabled" = @IsEnabled,
                    "MayConfirmSources" = coalesce(@MayConfirmSources, account."MayConfirmSources"),
                    "TranscodingPriority" = coalesce(@TranscodingPriority, account."TranscodingPriority"),
                    "MayDownload" = coalesce(@MayDownload, account."MayDownload"),
                    "CredentialRevision" = account."CredentialRevision" + CASE
                        WHEN account."AccountRoleTypeId" <> @AccountRoleTypeId OR account."IsEnabled" <> @IsEnabled THEN 1
                        ELSE 0
                    END,
                    "UpdatedAt" = clock_timestamp()
                WHERE
                    account."Id" = @Id
                    AND (
                        account."AccountRoleTypeId" <> 1
                        OR (@AccountRoleTypeId = 1 AND @IsEnabled)
                        OR EXISTS (
                            SELECT
                                1
                            FROM
                                "Accounts" AS owner
                            WHERE
                                owner."Id" <> @Id
                                AND owner."AccountRoleTypeId" = 1
                                AND owner."IsEnabled"
                        )
                    );
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new DataValidationException(nameof(data.AccountRoleTypeId), "invalid_transition");
            }

            // Same transaction, canonical Session writer.
            await ctx.RevokeOutdatedAccountSessionsAsync(new AccountParameters(data.Id), ct);
        }

        // The acts base's person changes cause on the account (Jularr.Web's person-changed hook). Each can run again with the same result.

        public static async Task<long?> FindAccountOfPersonAsync(this LogicContext ctx, PersonParameters parameters, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = """SELECT "AccountId" FROM "AccountBaseUsers" WHERE "BaseUserId" = @BaseUserId;""";
            sql.Parameters.Add(parameters);
            return (await ctx.ReadOptionalAsync<AccountParameters>(sql, ct))?.AccountId;
        }

        // A person who joined through base (invitation, registration, the first owner) gets the account just made for it; one person, one account.
        public static async Task MapPersonAsync(this LogicContext ctx, PersonAccountParameters parameters, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = """INSERT INTO "AccountBaseUsers" ("AccountId", "BaseUserId") VALUES (@AccountId, @BaseUserId);""";
            sql.Parameters.Add(parameters);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task<AccountStateData?> ReadAccountStateAsync(this LogicContext ctx, long accountId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = """SELECT "AccountRoleTypeId", "IsEnabled" FROM "Accounts" WHERE "Id" = @AccountId;""";
            sql.Parameters.Add(new AccountParameters(accountId));
            return await ctx.ReadOptionalAsync<AccountStateData>(sql, ct);
        }

        public static async Task<Guid?> FindPersonOfAccountAsync(this LogicContext ctx, long accountId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = """SELECT "BaseUserId" FROM "AccountBaseUsers" WHERE "AccountId" = @AccountId;""";
            sql.Parameters.Add(new AccountParameters(accountId));
            return await ctx.ReadSql.ExecuteScalarAsync(sql, ct) is Guid person ? person : null;
        }

        public static async Task<IReadOnlyList<MappedPersonData>> ReadMappedPeopleAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    person."BaseUserId",
                    account."AccountRoleTypeId",
                    account."IsEnabled"
                FROM
                    "AccountBaseUsers" AS person
                INNER JOIN
                    "Accounts" AS account ON account."Id" = person."AccountId"
                ORDER BY
                    account."Id";
                """;
            return await ctx.ReadSql.ReadListAsync<MappedPersonData>(sql, ct);
        }

        public static async Task<bool> HasAccountsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    EXISTS (SELECT 1 FROM "Accounts");
                """;
            return await ctx.ReadSql.ExecuteScalarAsync(sql, ct) is true;
        }

        public static async Task<IReadOnlyList<MappedPasswordData>> ReadMappedPasswordsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    person."BaseUserId",
                    password."PasswordHash",
                    password."ChangedAt"
                FROM
                    "AccountBaseUsers" AS person
                INNER JOIN
                    "AccountPasswords" AS password ON password."AccountId" = person."AccountId"
                ORDER BY
                    person."AccountId";
                """;
            return await ctx.ReadSql.ReadListAsync<MappedPasswordData>(sql, ct);
        }

        // Whether the person set or changed a password on base after that moment (base's history).
        public static async Task<bool> HasPasswordSetOnBaseSinceAsync(this LogicContext ctx, PersonSinceParameters parameters, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    EXISTS (
                        SELECT
                            1
                        FROM
                            base.account_audit AS done
                        WHERE
                            done.user_id = @BaseUserId
                            AND done.event IN ('password.changed', 'password.added', 'invite.used')
                            AND done.at > @ChangedAt);
                """;
            sql.Parameters.Add(parameters);
            return await ctx.ReadSql.ExecuteScalarAsync(sql, ct) is true;
        }

        // The accounts whose person has replaced the password on base since it was last set here. Base's tables exist only where it ever ran.
        public static async Task<IReadOnlyList<long>> ReadAccountsWithPasswordReplacedOnBaseAsync(this LogicContext ctx, CancellationToken ct)
        {
            var has = new SqlStatement();
            has.Statement =
                """
                SELECT
                    to_regclass('base.account_audit') IS NOT NULL;
                """;
            if (await ctx.ReadSql.ExecuteScalarAsync(has, ct) is not true)
            {
                return [];
            }

            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    person."AccountId"
                FROM
                    "AccountBaseUsers" AS person
                INNER JOIN
                    "AccountPasswords" AS password ON password."AccountId" = person."AccountId"
                WHERE
                    EXISTS (
                        SELECT
                            1
                        FROM
                            base.account_audit AS done
                        WHERE
                            done.user_id = person."BaseUserId"
                            AND done.event IN ('password.changed', 'password.added', 'invite.used')
                            AND done.at > password."ChangedAt")
                ORDER BY
                    person."AccountId";
                """;
            return [.. (await ctx.ReadSql.ReadListAsync<AccountParameters>(sql, ct)).Select(row => row.AccountId)];
        }

        // Whether the account is the only enabled Owner.
        public static async Task<bool> IsLastOwnerAsync(this LogicContext ctx, long accountId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    EXISTS (SELECT 1 FROM "Accounts" WHERE "Id" = @AccountId AND "AccountRoleTypeId" = 1 AND "IsEnabled")
                    AND NOT EXISTS (SELECT 1 FROM "Accounts" WHERE "Id" <> @AccountId AND "AccountRoleTypeId" = 1 AND "IsEnabled");
                """;
            sql.Parameters.Add(new AccountParameters(accountId));
            return await ctx.ReadSql.ExecuteScalarAsync(sql, ct) is true;
        }

        // Disables once: a second run finds it disabled and bumps nothing. The bump ends the paired devices (their rows carry the old revision).
        // The last enabled Owner stays enabled, whatever base says about its person.
        public static async Task DisableAccountAsync(this LogicContext ctx, AccountParameters parameters, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE "Accounts"
                SET "IsEnabled" = FALSE, "CredentialRevision" = "CredentialRevision" + 1, "UpdatedAt" = clock_timestamp()
                WHERE "Id" = @AccountId AND "IsEnabled"
                    AND ("AccountRoleTypeId" <> 1 OR EXISTS (SELECT 1 FROM "Accounts" AS owner WHERE owner."Id" <> @AccountId AND owner."AccountRoleTypeId" = 1 AND owner."IsEnabled"));
                """;
            sql.Parameters.Add(parameters);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task EnableAccountAsync(this LogicContext ctx, AccountParameters parameters, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = """UPDATE "Accounts" SET "IsEnabled" = TRUE, "UpdatedAt" = clock_timestamp() WHERE "Id" = @AccountId AND NOT "IsEnabled";""";
            sql.Parameters.Add(parameters);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The last enabled Owner keeps its role.
        public static async Task SetAccountRoleAsync(this LogicContext ctx, AccountRoleParameters parameters, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE "Accounts"
                SET "AccountRoleTypeId" = @AccountRoleTypeId, "UpdatedAt" = clock_timestamp()
                WHERE "Id" = @AccountId AND "AccountRoleTypeId" <> @AccountRoleTypeId
                    AND ("AccountRoleTypeId" <> 1 OR NOT "IsEnabled" OR EXISTS (SELECT 1 FROM "Accounts" AS owner WHERE owner."Id" <> @AccountId AND owner."AccountRoleTypeId" = 1 AND owner."IsEnabled"));
                """;
            sql.Parameters.Add(parameters);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task<AccountAuthenticationData> AuthenticatePasswordAsync(this LogicContext ctx, AccountLoginParameters parameters, string password, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    account."Id",
                    account."CredentialRevision",
                    password."PasswordHash",
                    account."IsEnabled",
                    EXISTS (
                        SELECT 1
                        FROM "AccountTotpFactors" AS factor
                        WHERE factor."AccountId" = account."Id"
                            AND factor."ConfirmedAt" IS NOT NULL
                            AND factor."RevokedAt" IS NULL
                    ) AS "RequiresSecondFactor"
                FROM
                    "Accounts" AS account
                INNER JOIN
                    "AccountPasswords" AS password ON password."AccountId" = account."Id"
                WHERE
                    account."Username" = @Login
                    OR account."Email" = @Login
                FOR UPDATE OF
                    account, password;
                """;
            sql.Parameters.Add(parameters);

            var account = await ctx.ReadOptionalAsync<AccountAuthenticationData>(sql, ct);

            // Equal work for unknown accounts.
            var verification = PasswordHasher.VerifyHashedPassword(
                account ?? MissingAccount, account?.PasswordHash ?? MissingPasswordHash, password);
            if (account is null || verification == PasswordVerificationResult.Failed
                || !account.IsEnabled || account.RequiresSecondFactor)
            {
                throw new InvalidCredentialsException("Password");
            }

            if (verification == PasswordVerificationResult.SuccessRehashNeeded)
            {
                await ctx.WritePasswordAsync(
                    new AccountPasswordData(account.Id, PasswordHasher.HashPassword(account, password)), ct);
            }

            return account;
        }

        public static async Task<long?> CreateAccountAsync(this LogicContext ctx, AccountCreationData data, long uiLocaleId, CancellationToken ct, string? profileName = null)
        {
            // Registration follows Owner setup.
            if (data.AccountRoleTypeId != AccountRoleType.Owner)
            {
                var ownerSql = new SqlStatement();
                ownerSql.Statement =
                    """
                    SELECT
                        account."Id"
                    FROM
                        "Accounts" AS account
                    WHERE
                        account."AccountRoleTypeId" = 1
                        AND account."IsEnabled"
                    ORDER BY
                        account."Id"
                    LIMIT 1
                    FOR SHARE OF
                        account;
                    """;
                if (await ctx.ReadOptionalAsync<AccountIdData>(ownerSql, ct) is null)
                {
                    throw new SecurityException("Owner setup is required before registration.");
                }
            }

            // Create the account once.
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "Accounts" ("Username", "Email", "DisplayName", "AccountRoleTypeId", "IsEnabled", "EmailVerifiedAt", "TranscodingPriority")
                VALUES
                    (@Username, @Email, @DisplayName, @AccountRoleTypeId, @IsEnabled, @EmailVerifiedAt, @AccountRoleTypeId::smallint = 1)
                ON CONFLICT DO NOTHING
                RETURNING
                    "Id";
                """;
            sql.Parameters.Add(data);
            var account = await ctx.ReadOptionalAsync<AccountIdData>(sql, ct);
            if (account is null)
            {
                return null;
            }

            // Create ownership atomically.
            await ctx.CreateProfileAsync(new ProfileCreationData(account.Id, profileName ?? data.DisplayName, uiLocaleId), ct);
            return account.Id;
        }

        public static async Task<AccountAuthenticationData> CreateFirstOwnerAsync(this LogicContext ctx, string username, string profileName, string password, long uiLocaleId, CancellationToken ct)
        {
            AccountPasswordPolicy.Require(password, "Password");
            if (!await ctx.OpenFirstOwnerAsync(ct))
            {
                throw new SecurityException("Initial Owner creation is closed.");
            }

            // Reuse canonical account/profile writes.
            await ctx.EnableInitialUiLocaleAsync(uiLocaleId, ct);
            await ctx.SetInitialInstanceLocaleAsync(uiLocaleId, ct);
            var data = new AccountCreationData(username, null, username, true, null, AccountRoleType.Owner);
            var id = await ctx.CreateAccountAsync(data, uiLocaleId, ct, profileName)
                ?? throw new SecurityException("Initial Owner creation is unavailable.");
            var account = new AccountAuthenticationData(id, 1, null, true, false);
            await ctx.WritePasswordAsync(new AccountPasswordData(id, PasswordHasher.HashPassword(account, password)), ct);

            await ctx.CloseFirstOwnerAsync(ct);
            return account;
        }

        // The first owner of a fresh installation made in Jularr.Web: the base person who did base's first setup gets the owner's account and the mapping, once, while no account exists.
        // Null when the first owner exists already (the old setup, an import, or somebody faster).
        public static async Task<long?> CreateFirstOwnerOfPersonAsync(this LogicContext ctx, Guid baseUserId, string name, CancellationToken ct)
        {
            if (!await ctx.OpenFirstOwnerAsync(ct))
            {
                return null;
            }

            // the instance's language (base's first setup chose the person's own language there; Jularr's account starts with the instance's)
            var locale = (await ctx.ReadInitialInstanceSettingsAsync(ct)).UiLocaleId;
            await ctx.EnableInitialUiLocaleAsync(locale, ct);
            var username = await ctx.UniqueUsernameAsync(name, ct);
            var id = await ctx.CreateAccountAsync(new AccountCreationData(username, null, username, true, null, AccountRoleType.Owner), locale, ct)
                ?? throw new SecurityException("Initial Owner creation is unavailable.");
            await ctx.MapPersonAsync(new PersonAccountParameters(id, baseUserId), ct);
            await ctx.CloseFirstOwnerAsync(ct);
            return id;
        }

        // A person who joined through base (an invitation finished, a registration signed in or approved) gets an account with its main profile and the mapping; one who has one keeps it.
        // The user name is the person's name made free (never an old account of the same name), the language is the instance's. Null while Jularr has no first owner: only the setup's start
        // makes it (CreateFirstOwnerOfPersonAsync), never a join; the setup row stays share-locked against that start until the transaction ends.
        public static async Task<long?> JoinPersonAsync(this LogicContext ctx, Guid baseUserId, string name, AccountRoleType role, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = """SELECT "OwnerCreatedAt" IS NOT NULL FROM "InstanceSetupState" WHERE "Id" = 1 FOR SHARE;""";
            if (await ctx.Sql.ExecuteScalarAsync(sql, ct) is not true)
            {
                return null;
            }

            if (await ctx.FindAccountOfPersonAsync(new PersonParameters(baseUserId), ct) is { } known)
            {
                return known;
            }

            var locale = (await ctx.ReadInitialInstanceSettingsAsync(ct)).UiLocaleId;
            var username = await ctx.UniqueUsernameAsync(name, ct);
            long? id;
            try
            {
                id = await ctx.CreateAccountAsync(new AccountCreationData(username, null, username, true, null, role), locale, ct);
            }
            catch (SecurityException)
            {
                // no enabled owner account (the first owner was disabled since)
                return null;
            }

            if (id is { } account)
            {
                await ctx.MapPersonAsync(new PersonAccountParameters(account, baseUserId), ct);
            }

            return id;
        }

        // Serializes the first owner's creation: true while no owner was ever made and no account exists (the setup state row stays locked to the end of the transaction).
        private static async Task<bool> OpenFirstOwnerAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    setup."Id",
                    setup."OwnerCreatedAt"
                FROM
                    "InstanceSetupState" AS setup
                WHERE
                    setup."Id" = 1
                FOR UPDATE OF
                    setup;
                """;
            var setup = await ctx.ReadRequiredAsync<InstanceSetupStateData>(sql, ct);

            sql = new SqlStatement();
            sql.Statement =
                """
                SELECT EXISTS (
                    SELECT 1
                    FROM "Accounts"
                );
                """;
            return setup.OwnerCreatedAt is null && !(bool)(await ctx.ReadSql.ExecuteScalarAsync(sql, ct))!;
        }

        // Closes the first owner's creation for good when the transaction commits.
        private static async Task CloseFirstOwnerAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "InstanceSetupState"
                SET
                    "OwnerCreatedAt" = statement_timestamp()
                WHERE
                    "Id" = 1
                    AND "OwnerCreatedAt" IS NULL;
                """;
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new SecurityException("Initial Owner creation is closed.");
            }
        }

        public static async Task CreateRegistrationRequestAsync(this LogicContext ctx, AccountCreationData data, string password, long uiLocaleId, CancellationToken ct)
        {
            AccountPasswordPolicy.Require(password, "Password");

            // Hash before account creation.
            var hash = PasswordHasher.HashPassword(MissingAccount, password);
            var accountId = await ctx.CreateAccountAsync(data, uiLocaleId, ct)
                ?? throw new DataValidationException("Username", "username_taken");

            await ctx.WritePasswordAsync(new AccountPasswordData(accountId, hash), ct);
        }

        // A free username from a name that may hold other characters (a Plex name): usable characters only, 3 to 32 of them, a number added when taken.
        public static async Task<string> UniqueUsernameAsync(this LogicContext ctx, string seed, CancellationToken ct)
        {
            var cleaned = new string([.. seed.Select(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-' ? character : '_')]).Trim('_');
            if (cleaned.Length < 3) cleaned = (cleaned + "user").PadRight(3, '_');
            cleaned = cleaned[..Math.Min(cleaned.Length, 28)];
            for (var number = 1; ; number++)
            {
                var candidate = number == 1 ? cleaned : cleaned + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var sql = new SqlStatement();
                sql.Statement = """SELECT EXISTS (SELECT 1 FROM "Accounts" WHERE lower("Username"::text) = lower(@Username));""";
                sql.Parameters.Add(new AccountUsernameParameters(candidate));
                if (!(bool)(await ctx.ReadSql.ExecuteScalarAsync(sql, ct))!)
                {
                    return candidate;
                }
            }
        }

        // The signed-in account changes its own password: the current one is verified in the same transaction.
        // The credential revision rises, so every other session, paired device and open reset link ends; the caller's own session stays.
        public static async Task ChangePasswordAsync(this LogicContext ctx, long accountId, Guid sessionPublicId, string currentPassword, string newPassword, CancellationToken ct)
        {
            AccountPasswordPolicy.Require(newPassword, "NewPassword");
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    account."Id",
                    account."CredentialRevision",
                    password."PasswordHash",
                    account."IsEnabled",
                    FALSE AS "RequiresSecondFactor"
                FROM
                    "Accounts" AS account
                INNER JOIN
                    "AccountPasswords" AS password ON password."AccountId" = account."Id"
                WHERE
                    account."Id" = @AccountId
                FOR UPDATE OF
                    account, password;
                """;
            sql.Parameters.Add(new AccountParameters(accountId));
            var account = await ctx.ReadOptionalAsync<AccountAuthenticationData>(sql, ct);
            if (account?.PasswordHash is null
                || PasswordHasher.VerifyHashedPassword(account, account.PasswordHash, currentPassword) == PasswordVerificationResult.Failed)
            {
                throw new DataValidationException("CurrentPassword", "password_incorrect");
            }

            await ctx.WritePasswordAsync(new AccountPasswordData(accountId, PasswordHasher.HashPassword(account, newPassword)), ct);

            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Accounts"
                SET
                    "CredentialRevision" = "CredentialRevision" + 1
                WHERE
                    "Id" = @AccountId;
                """;
            sql.Parameters.Add(new AccountParameters(accountId));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AccountSessions" AS session
                SET
                    "CredentialRevision" = account."CredentialRevision"
                FROM
                    "Accounts" AS account
                WHERE
                    account."Id" = @AccountId
                    AND session."AccountId" = account."Id"
                    AND session."PublicId" = @SessionPublicId
                    AND session."RevokedAt" IS NULL;
                """;
            sql.Parameters.Add(new AccountSessionParameters(accountId, sessionPublicId));
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new UnauthorizedAccessException("The account session changed.");
            }

            await ctx.RevokeOutdatedAccountSessionsAsync(new AccountParameters(accountId), ct);
        }

        // An administrator creates a link for an account; only the hash of its token is stored and an older open link ends.
        public static async Task<(string Token, DateTime ExpiresAt)> CreatePasswordResetAsync(this LogicContext ctx, long accountId, CancellationToken ct)
        {
            var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
            var expiresAt = DateTime.UtcNow.AddHours(24);
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AccountAuthChallenges"
                SET
                    "ConsumedAt" = statement_timestamp()
                WHERE
                    "AccountId" = @AccountId
                    AND "AuthChallengePurposeTypeId" = 2
                    AND "ConsumedAt" IS NULL;
                """;
            sql.Parameters.Add(new AccountParameters(accountId));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "AccountAuthChallenges" ("AccountId", "AuthChallengePurposeTypeId", "TokenHash", "CredentialRevision", "ExpiresAt")
                SELECT
                    account."Id", @AuthChallengePurposeTypeId, @TokenHash, account."CredentialRevision", @ExpiresAt
                FROM
                    "Accounts" AS account
                WHERE
                    account."Id" = @AccountId;
                """;
            sql.Parameters.Add(new PasswordResetCreationData(accountId, SHA256.HashData(Encoding.UTF8.GetBytes(token)), expiresAt));
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new KeyNotFoundException("The account was not found.");
            }

            return (token, expiresAt);
        }

        // The link works once, for the revision of the credentials it was made for; a new password ends every open session.
        public static async Task ResetPasswordAsync(this LogicContext ctx, string token, string newPassword, CancellationToken ct)
        {
            AccountPasswordPolicy.Require(newPassword, "NewPassword");
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    challenge."Id",
                    challenge."AccountId"
                FROM
                    "AccountAuthChallenges" AS challenge
                INNER JOIN
                    "Accounts" AS account ON account."Id" = challenge."AccountId"
                WHERE
                    challenge."TokenHash" = @TokenHash
                    AND challenge."AuthChallengePurposeTypeId" = 2
                    AND challenge."ConsumedAt" IS NULL
                    AND challenge."ExpiresAt" > statement_timestamp()
                    AND challenge."CredentialRevision" = account."CredentialRevision"
                    AND account."IsEnabled"
                FOR UPDATE OF
                    challenge, account;
                """;
            sql.Parameters.Add(new PasswordResetTokenData(SHA256.HashData(Encoding.UTF8.GetBytes(token))));
            var claim = await ctx.ReadOptionalAsync<PasswordResetClaimData>(sql, ct)
                ?? throw new DataValidationException("Token", "reset_invalid");

            var account = new AccountAuthenticationData(claim.AccountId, 1, null, true, false);
            await ctx.WritePasswordAsync(new AccountPasswordData(claim.AccountId, PasswordHasher.HashPassword(account, newPassword)), ct);

            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AccountAuthChallenges"
                SET
                    "ConsumedAt" = statement_timestamp()
                WHERE
                    "Id" = @Id;
                """;
            sql.Parameters.Add(new AuthChallengeIdData(claim.Id));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Accounts"
                SET
                    "CredentialRevision" = "CredentialRevision" + 1
                WHERE
                    "Id" = @AccountId;
                """;
            sql.Parameters.Add(new AccountParameters(claim.AccountId));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            await ctx.RevokeOutdatedAccountSessionsAsync(new AccountParameters(claim.AccountId), ct);
        }

        private static async Task WritePasswordAsync(this LogicContext ctx, AccountPasswordData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "AccountPasswords" ("AccountId", "PasswordHash")
                VALUES
                    (@AccountId, @PasswordHash)
                ON CONFLICT ("AccountId") DO UPDATE
                SET
                    "PasswordHash" = EXCLUDED."PasswordHash",
                    "ChangedAt" = now();
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new InvalidOperationException("The password could not be written.");
            }
        }
    }
}
