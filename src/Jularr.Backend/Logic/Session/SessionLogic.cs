using System.Security.Cryptography;
using System.Text;
using System.Security;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.Logic.Account;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.Logic.Session;
using Jularr.Backend.Data.User.Session.V1;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Session
{
    internal static class SessionLogic
    {
        public static async Task RenewSessionAsync(this LogicContext ctx, SessionParameters proof, SessionRenewalData data, CancellationToken ct)
        {
            // Retain the current proof.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AccountSessions" AS session
                SET
                    "ExpiresAt" = GREATEST(session."ExpiresAt", @ExpiresAt),
                    "LastSeenAt" = statement_timestamp()
                WHERE
                    session."PublicId" = @SessionPublicId
                    AND session."RotationRevision" = @SessionRevision
                    AND session."TokenHash" IS NOT DISTINCT FROM @SessionTokenHash;
                """;
            sql.Parameters.Add(proof);
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new UnauthorizedAccessException("The account session changed.");
            }
        }

        // The account's row for a session of the base host when there is nothing to write: the row exists, needs no renewal and the account has no row whose base session is gone.
        // Else null, and EnsureBaseSessionAsync decides. One read, because every page and every picture asks it.
        public static Task<BaseSessionData?> ReadSettledBaseSessionAsync(this LogicContext ctx, BaseSessionParameters parameters, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    session."AccountId",
                    session."PublicId",
                    session."RotationRevision"
                FROM
                    "AccountSessions" AS session
                INNER JOIN
                    "AccountBaseUsers" AS person ON person."AccountId" = session."AccountId"
                INNER JOIN
                    "Accounts" AS account ON account."Id" = session."AccountId"
                WHERE
                    session."BaseSessionId" = @BaseSessionId
                    AND person."BaseUserId" = @BaseUserId
                    AND session."RevokedAt" IS NULL
                    AND account."IsEnabled" = TRUE
                    AND session."CredentialRevision" = account."CredentialRevision"
                    AND session."ExpiresAt" - statement_timestamp() >= (@ExpiresAt - statement_timestamp()) / 2
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "AccountSessions" AS other
                        WHERE
                            other."AccountId" = session."AccountId"
                            AND other."BaseSessionId" IS NOT NULL
                            AND other."RevokedAt" IS NULL
                            AND NOT EXISTS (SELECT 1 FROM base.sessions AS alive WHERE alive.id = other."BaseSessionId"));
                """;
            sql.Parameters.Add(parameters);
            return ctx.ReadSql.ReadOptionalAsync<BaseSessionData>(sql, ct);
        }

        // The account's row for a session the base host verified on this request, made when it is new (the account's main profile, no device, no token: the base session id is its proof)
        // and kept alive with the base session. An unmapped person, a disabled account and a revoked row give null: no ticket, and never another account.
        public static async Task<BaseSessionData?> EnsureBaseSessionAsync(this LogicContext ctx, BaseSessionParameters parameters, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "AccountSessions" ("AccountId", "ActiveProfileId", "BaseSessionId", "CredentialRevision", "ExpiresAt")
                SELECT
                    account."Id",
                    (
                        SELECT
                            accountProfile."ProfileId"
                        FROM
                            "AccountProfiles" AS accountProfile
                        INNER JOIN
                            "Profiles" AS profile ON profile."Id" = accountProfile."ProfileId"
                        WHERE
                            accountProfile."AccountId" = account."Id"
                        ORDER BY
                            (profile."OwnerAccountId" = account."Id") DESC,
                            profile."Id"
                        LIMIT 1
                    ),
                    @BaseSessionId,
                    account."CredentialRevision",
                    @ExpiresAt
                FROM
                    "AccountBaseUsers" AS person
                INNER JOIN
                    "Accounts" AS account ON account."Id" = person."AccountId"
                WHERE
                    person."BaseUserId" = @BaseUserId
                    AND account."IsEnabled" = TRUE
                    AND NOT EXISTS (SELECT 1 FROM "AccountSessions" AS known WHERE known."BaseSessionId" = @BaseSessionId)
                ON CONFLICT ("BaseSessionId") DO NOTHING;
                """;
            sql.Parameters.Add(parameters);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // Past half of its life, or after the account's credentials changed, the row is renewed with the base session.
            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AccountSessions" AS session
                SET
                    "ExpiresAt" = @ExpiresAt,
                    "LastSeenAt" = statement_timestamp(),
                    "CredentialRevision" = account."CredentialRevision"
                FROM
                    "Accounts" AS account
                WHERE
                    account."Id" = session."AccountId"
                    AND session."BaseSessionId" = @BaseSessionId
                    AND session."RevokedAt" IS NULL
                    AND (session."ExpiresAt" - statement_timestamp() < (@ExpiresAt - statement_timestamp()) / 2
                        OR session."CredentialRevision" <> account."CredentialRevision");
                """;
            sql.Parameters.Add(parameters);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    session."AccountId",
                    session."PublicId",
                    session."RotationRevision"
                FROM
                    "AccountSessions" AS session
                INNER JOIN
                    "AccountBaseUsers" AS person ON person."AccountId" = session."AccountId"
                INNER JOIN
                    "Accounts" AS account ON account."Id" = session."AccountId"
                WHERE
                    session."BaseSessionId" = @BaseSessionId
                    AND person."BaseUserId" = @BaseUserId
                    AND session."RevokedAt" IS NULL
                    AND account."IsEnabled" = TRUE;
                """;
            sql.Parameters.Add(parameters);
            return await ctx.ReadOptionalAsync<BaseSessionData>(sql, ct);
        }

        // Browser rows whose base session base no longer accepts (ended, deleted with the person's block) are revoked when the handler meets the account again: one statement, no job.
        // Base's table lives in the schema "base" of the same database.
        public static async Task RevokeStaleBaseSessionsAsync(this LogicContext ctx, AccountParameters parameters, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AccountSessions" AS session
                SET
                    "RevokedAt" = statement_timestamp()
                WHERE
                    session."AccountId" = @AccountId
                    AND session."BaseSessionId" IS NOT NULL
                    AND session."RevokedAt" IS NULL
                    AND NOT EXISTS (SELECT 1 FROM base.sessions AS alive WHERE alive.id = session."BaseSessionId");
                """;
            sql.Parameters.Add(parameters);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The base person mapped to the account of a browser's password session, when that session and account are still good. Read only. A paired device is
        // not a proof: it is a lesser sign-in than the password of the account.
        public static async Task<Guid?> FindPersonOfSessionAsync(this LogicContext ctx, SessionParameters proof, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    person."BaseUserId"
                FROM
                    "AccountSessions" AS session
                INNER JOIN
                    "Accounts" AS account ON account."Id" = session."AccountId"
                INNER JOIN
                    "AccountBaseUsers" AS person ON person."AccountId" = account."Id"
                WHERE
                    session."PublicId" = @SessionPublicId
                    AND session."RotationRevision" = @SessionRevision
                    AND session."TokenHash" = @SessionTokenHash
                    AND session."DevicePlatform" IS NULL
                    AND session."RevokedAt" IS NULL
                    AND session."ExpiresAt" > statement_timestamp()
                    AND session."CredentialRevision" = account."CredentialRevision"
                    AND account."IsEnabled" = TRUE;
                """;
            sql.Parameters.Add(proof);
            return await ctx.ReadSql.ExecuteScalarAsync(sql, ct) is Guid person ? person : null;
        }

        public static async Task<BaseSessionRefData?> ReadBaseSessionOfRowAsync(this LogicContext ctx, SessionRevocationData row, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    person."BaseUserId",
                    session."BaseSessionId"
                FROM
                    "AccountSessions" AS session
                INNER JOIN
                    "AccountBaseUsers" AS person ON person."AccountId" = session."AccountId"
                WHERE
                    session."PublicId" = @SessionPublicId
                    AND session."AccountId" = @AccountId
                    AND session."BaseSessionId" IS NOT NULL;
                """;
            sql.Parameters.Add(row);
            return await ctx.ReadOptionalAsync<BaseSessionRefData>(sql, ct);
        }

        // The base sessions base still holds although their row here is revoked (signed out while base was not the sign-in), and the ones that never
        // had a row whose account had a row revoked after they were last used: which session that was meant for is not known, so they end too.
        public static async Task<IReadOnlyList<BaseSessionRefData>> ReadRevokedLiveBaseSessionsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    person."BaseUserId",
                    session."BaseSessionId"
                FROM
                    "AccountSessions" AS session
                INNER JOIN
                    "AccountBaseUsers" AS person ON person."AccountId" = session."AccountId"
                WHERE
                    session."BaseSessionId" IS NOT NULL
                    AND session."RevokedAt" IS NOT NULL
                    AND EXISTS (SELECT 1 FROM base.sessions AS alive WHERE alive.id = session."BaseSessionId")
                UNION ALL
                SELECT
                    person."BaseUserId",
                    alive.id
                FROM
                    base.sessions AS alive
                INNER JOIN
                    "AccountBaseUsers" AS person ON person."BaseUserId" = alive.user_id
                WHERE
                    NOT EXISTS (SELECT 1 FROM "AccountSessions" AS known WHERE known."BaseSessionId" = alive.id)
                    AND EXISTS (SELECT 1 FROM "AccountSessions" AS ended WHERE ended."AccountId" = person."AccountId" AND ended."RevokedAt" > alive.last_seen);
                """;
            return await ctx.ReadSql.ReadListAsync<BaseSessionRefData>(sql, ct);
        }

        // Every account's rows whose base session base no longer holds (ended on one of base's pages). Base's table lives in the schema "base" of the same database.
        public static async Task RevokeEndedBaseSessionsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AccountSessions" AS session
                SET
                    "RevokedAt" = statement_timestamp()
                WHERE
                    session."BaseSessionId" IS NOT NULL
                    AND session."RevokedAt" IS NULL
                    AND NOT EXISTS (SELECT 1 FROM base.sessions AS alive WHERE alive.id = session."BaseSessionId");
                """;
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Ends the password session the browser proved by its cookie.
        public static async Task RevokeProvenSessionAsync(this LogicContext ctx, SessionParameters proof, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AccountSessions" AS session
                SET
                    "RevokedAt" = statement_timestamp()
                WHERE
                    session."PublicId" = @SessionPublicId
                    AND session."RotationRevision" = @SessionRevision
                    AND session."TokenHash" = @SessionTokenHash
                    AND session."RevokedAt" IS NULL;
                """;
            sql.Parameters.Add(proof);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task RevokeOutdatedAccountSessionsAsync(this LogicContext ctx, AccountParameters parameters, CancellationToken ct)
        {
            // Revoke obsolete credential proofs.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AccountSessions" AS session
                SET
                    "RevokedAt" = statement_timestamp()
                FROM
                    "Accounts" AS account
                WHERE
                    account."Id" = @AccountId
                    AND session."AccountId" = account."Id"
                    AND session."CredentialRevision" <> account."CredentialRevision"
                    AND session."BaseSessionId" IS NULL
                    AND session."RevokedAt" IS NULL;
                """;
            sql.Parameters.Add(parameters);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Ends every session row of the account (browser rows, old cookie rows, device rows). With a bump the revision rises only when something was live, so a repeated run changes nothing;
        // without it (a blocked account was bumped when it was disabled) the rows are just ended. With the bump a row whose base session base still holds stays:
        // base ends the other sessions itself before it says so, and keeps the one the person did it in.
        public static async Task EndAccountSessionsAsync(this LogicContext ctx, AccountParameters parameters, bool bumpRevision, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = bumpRevision
                ? """
                    WITH ended AS (
                        UPDATE "AccountSessions" AS session SET "RevokedAt" = statement_timestamp()
                        WHERE session."AccountId" = @AccountId AND session."RevokedAt" IS NULL
                            AND (session."BaseSessionId" IS NULL OR NOT EXISTS (SELECT 1 FROM base.sessions AS alive WHERE alive.id = session."BaseSessionId"))
                        RETURNING 1)
                    UPDATE "Accounts" SET "CredentialRevision" = "CredentialRevision" + 1, "UpdatedAt" = clock_timestamp()
                    WHERE "Id" = @AccountId AND EXISTS (SELECT 1 FROM ended);
                    """
                : """UPDATE "AccountSessions" SET "RevokedAt" = statement_timestamp() WHERE "AccountId" = @AccountId AND "RevokedAt" IS NULL;""";
            sql.Parameters.Add(parameters);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task<SessionCredentialsData> SelectMainSessionProfileAsync(this LogicContext ctx, SessionParameters proof, AccountProfileData target, CancellationToken ct)
        {
            // Lock the account/profile link; only the main profile can be selected.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    profile."Id" AS "ProfileId",
                    session."ExpiresAt",
                    session."CredentialRevision"
                FROM
                    "AccountProfiles" AS accountProfile
                INNER JOIN
                    "Profiles" AS profile ON profile."Id" = accountProfile."ProfileId"
                INNER JOIN
                    "AccountSessions" AS session ON session."AccountId" = accountProfile."AccountId"
                WHERE
                    session."PublicId" = @SessionPublicId
                    AND accountProfile."AccountId" = @AccountId
                    AND accountProfile."ProfileId" = @ProfileId
                    AND accountProfile."ProfileId" = (
                        SELECT
                            main."ProfileId"
                        FROM
                            "AccountProfiles" AS main
                        INNER JOIN
                            "Profiles" AS candidate ON candidate."Id" = main."ProfileId"
                        WHERE
                            main."AccountId" = accountProfile."AccountId"
                        ORDER BY
                            (candidate."OwnerAccountId" = main."AccountId") DESC,
                            candidate."Id"
                        LIMIT 1
                    )
                FOR UPDATE OF
                    accountProfile, profile;
                """;
            sql.Parameters.Add(proof);
            sql.Parameters.Add(target);
            var profile = await ctx.ReadRequiredAsync<SessionProfileData>(sql, ct);

            // Replace both identifier and secret.
            var token = NewToken();
            var credentials = new SessionCredentialsData(Guid.NewGuid(), target.AccountId, profile.ProfileId, SHA256.HashData(Encoding.UTF8.GetBytes(token)),
                token, profile.CredentialRevision, profile.ExpiresAt, checked(proof.SessionRevision + 1));

            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AccountSessions" AS session
                SET
                    "PublicId" = @PublicId,
                    "ActiveProfileId" = @ProfileId,
                    "TokenHash" = @TokenHash,
                    "RotationRevision" = @RotationRevision,
                    "RotatedAt" = statement_timestamp()
                WHERE
                    session."PublicId" = @SessionPublicId
                    AND session."RotationRevision" = @SessionRevision
                    AND session."BaseSessionId" IS NULL;
                """;
            sql.Parameters.Add(proof);
            sql.Parameters.Add(credentials);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new UnauthorizedAccessException("The account session changed.");
            }

            return credentials;
        }

        public static async Task RevokeSessionAsync(this LogicContext ctx, SessionRevocationData data, CancellationToken ct)
        {
            // Scope the canonical mutation.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AccountSessions" AS session
                SET
                    "RevokedAt" = COALESCE(session."RevokedAt", statement_timestamp())
                WHERE
                    session."PublicId" = @SessionPublicId
                    AND session."AccountId" = @AccountId;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new KeyNotFoundException("The account session was not found.");
            }
        }

        public static async Task<SessionCredentialsData> CreateSessionAsync(this LogicContext ctx, AccountAuthenticationData account, TimeSpan lifetime, Guid? deviceId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    profile."Id",
                    profile."DisplayName",
                    profile."UiLocaleId"
                FROM
                    "AccountProfiles" AS accountProfile
                INNER JOIN
                    "Profiles" AS profile ON profile."Id" = accountProfile."ProfileId"
                WHERE
                    accountProfile."AccountId" = @AccountId
                ORDER BY
                    (profile."OwnerAccountId" = @AccountId) DESC,
                    profile."Id"
                LIMIT 1
                FOR UPDATE OF
                    accountProfile, profile;
                """;
            sql.Parameters.Add(new AccountParameters(account.Id));

            // The session carries the account's main profile; an account without any profile has none.
            var profile = await ctx.ReadOptionalAsync<ProfileUpdateData>(sql, ct);
            var profileId = profile?.Id;

            // Issue a separate secret.
            var token = NewToken();
            var credentials = new SessionCredentialsData(Guid.NewGuid(), account.Id, profileId,
                SHA256.HashData(Encoding.UTF8.GetBytes(token)), token, account.CredentialRevision, DateTime.UtcNow.Add(lifetime));

            await ctx.InsertSessionAsync(credentials, new SessionDeviceData(null, null, deviceId), ct);
            return credentials;
        }

        // Only the hash is stored; a paired device adds its name and platform. A browser's session starts with the playback quality the same
        // account chose in its latest earlier session on that browser, so signing out and in again does not forget the device's choice.
        public static async Task InsertSessionAsync(this LogicContext ctx, SessionCredentialsData credentials, SessionDeviceData device, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "AccountSessions" ("PublicId", "AccountId", "ActiveProfileId", "TokenHash", "CredentialRevision", "ExpiresAt", "DeviceName", "DevicePlatform", "DeviceId", "PlaybackQuality")
                VALUES
                    (@PublicId, @AccountId, @ProfileId, @TokenHash, @CredentialRevision, @ExpiresAt, @DeviceName, @DevicePlatform, @DeviceId,
                        coalesce((
                            SELECT
                                earlier."PlaybackQuality"
                            FROM
                                "AccountSessions" AS earlier
                            WHERE
                                earlier."AccountId" = @AccountId
                                AND earlier."DeviceId" = @DeviceId
                            ORDER BY
                                earlier."CreatedAt" DESC,
                                earlier."Id" DESC
                            LIMIT 1
                        ), 1));
                """;
            sql.Parameters.Add(credentials);
            sql.Parameters.Add(device);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new InvalidOperationException("The session could not be created.");
            }
        }

        public static async Task<SessionAuthenticationData> ReadSessionProofAsync(this LogicContext ctx, SessionParameters parameters, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    account."Id" AS "AccountId",
                    account."AccountRoleTypeId",
                    profile."Id" AS "ProfileId",
                    profile."OwnerAccountId" AS "ProfileOwnerAccountId",
                    profile."UiLocaleId",
                    session."DevicePlatform" IS NOT NULL AS "IsDevice",
                    session."ExpiresAt"
                FROM
                    "AccountSessions" AS session
                INNER JOIN
                    "Accounts" AS account ON account."Id" = session."AccountId"
                LEFT JOIN
                    "AccountProfiles" AS accountProfile ON accountProfile."AccountId" = account."Id"
                        AND accountProfile."ProfileId" = session."ActiveProfileId"
                LEFT JOIN
                    "Profiles" AS profile ON profile."Id" = accountProfile."ProfileId"
                WHERE
                    session."PublicId" = @SessionPublicId
                    AND session."RotationRevision" = @SessionRevision
                    AND session."TokenHash" IS NOT DISTINCT FROM @SessionTokenHash
                    AND session."RevokedAt" IS NULL
                    AND session."ExpiresAt" > statement_timestamp()
                    AND session."CredentialRevision" = account."CredentialRevision"
                    AND account."IsEnabled" = TRUE
                    AND (session."ActiveProfileId" IS NULL OR profile."Id" IS NOT NULL);
                """;
            sql.Parameters.Add(parameters);

            return Effective(await ctx.ReadOptionalAsync<SessionAuthenticationData>(sql, ct)
                ?? throw new UnauthorizedAccessException("The session is unavailable."));
        }

        public static async Task<SessionAuthenticationData> ReadSessionAsync(this LogicContext ctx, SessionParameters parameters, CancellationToken ct)
        {
            // Account, session, then profile; foreign-key readers may proceed.
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH lockedAccount AS MATERIALIZED (
                    SELECT
                        account."Id",
                        account."AccountRoleTypeId",
                        account."CredentialRevision"
                    FROM
                        "Accounts" AS account
                    WHERE
                        account."IsEnabled" = TRUE
                        AND EXISTS (
                            SELECT
                                1
                            FROM
                                "AccountSessions" AS session
                            WHERE
                                session."AccountId" = account."Id"
                                AND session."PublicId" = @SessionPublicId
                                AND session."RotationRevision" = @SessionRevision
                                AND session."TokenHash" IS NOT DISTINCT FROM @SessionTokenHash
                                AND session."RevokedAt" IS NULL
                                AND session."ExpiresAt" > statement_timestamp()
                                AND session."CredentialRevision" = account."CredentialRevision"
                        )
                    FOR NO KEY UPDATE OF
                        account
                ), lockedSession AS MATERIALIZED (
                    SELECT
                        session."AccountId",
                        session."ActiveProfileId",
                        session."DevicePlatform",
                        session."ExpiresAt",
                        account."AccountRoleTypeId"
                    FROM
                        lockedAccount AS account
                    INNER JOIN
                        "AccountSessions" AS session ON session."AccountId" = account."Id"
                    WHERE
                        session."PublicId" = @SessionPublicId
                        AND session."RotationRevision" = @SessionRevision
                        AND session."TokenHash" IS NOT DISTINCT FROM @SessionTokenHash
                        AND session."RevokedAt" IS NULL
                        AND session."ExpiresAt" > statement_timestamp()
                        AND session."CredentialRevision" = account."CredentialRevision"
                    FOR NO KEY UPDATE OF
                        session
                )
                SELECT
                    session."AccountId",
                    session."AccountRoleTypeId",
                    profile."Id" AS "ProfileId",
                    profile."OwnerAccountId" AS "ProfileOwnerAccountId",
                    profile."UiLocaleId",
                    session."DevicePlatform" IS NOT NULL AS "IsDevice",
                    session."ExpiresAt"
                FROM
                    lockedSession AS session
                LEFT JOIN LATERAL (
                    SELECT
                        profile."Id",
                        profile."OwnerAccountId",
                        profile."UiLocaleId"
                    FROM
                        "AccountProfiles" AS accountProfile
                    INNER JOIN
                        "Profiles" AS profile ON profile."Id" = accountProfile."ProfileId"
                    WHERE
                        accountProfile."AccountId" = session."AccountId"
                        AND accountProfile."ProfileId" = session."ActiveProfileId"
                    FOR NO KEY UPDATE OF
                        accountProfile, profile
                ) AS profile ON TRUE
                WHERE
                    session."ActiveProfileId" IS NULL OR profile."Id" IS NOT NULL;
                """;
            sql.Parameters.Add(parameters);

            return Effective(await ctx.ReadOptionalAsync<SessionAuthenticationData>(sql, ct)
                ?? throw new UnauthorizedAccessException("The profile session is unavailable."));
        }

        // A paired device is a normal user of its profile, whatever its account may do elsewhere.
        public static SessionAuthenticationData Effective(SessionAuthenticationData session) => session.IsDevice
            ? new SessionAuthenticationData(session.AccountId, session.ProfileId, session.ProfileOwnerAccountId, session.UiLocaleId, AccountRoleType.User, true, session.ExpiresAt)
            : session;

        // Only a paired device of the account has a name to change.
        public static async Task RenameSessionDeviceAsync(this LogicContext ctx, SessionRevocationData session, SessionDeviceData device, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AccountSessions" AS session
                SET
                    "DeviceName" = @DeviceName
                WHERE
                    session."PublicId" = @SessionPublicId
                    AND session."AccountId" = @AccountId
                    AND session."DevicePlatform" IS NOT NULL
                    AND session."RevokedAt" IS NULL;
                """;
            sql.Parameters.Add(session);
            sql.Parameters.Add(device);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new KeyNotFoundException("The device was not found.");
            }
        }

        public static async Task SetSessionPlaybackQualityAsync(this LogicContext ctx, SessionRevocationData session, SessionPlaybackQualityDataV1 quality, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AccountSessions" AS session
                SET
                    "PlaybackQuality" = @PlaybackQuality
                WHERE
                    session."PublicId" = @SessionPublicId
                    AND session."AccountId" = @AccountId
                    AND session."RevokedAt" IS NULL;
                """;
            sql.Parameters.Add(session);
            sql.Parameters.Add(quality);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new KeyNotFoundException("The session was not found.");
            }
        }

        // A session secret: 32 random bytes, URL-safe.
        public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
