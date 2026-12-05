using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Playback
{
    /// <summary>
    /// "Play on TV": a phone asks an open Jularr TV app of the same account and profile to play an asset.
    /// The TV takes each request once; when it plays, the phone becomes its remote without a QR code.
    /// Every step re-checks both sessions, so a revoked phone, a switched profile or a re-paired TV stops it.
    /// </summary>
    internal static class TvLaunchLogic
    {
        /// <summary>A TV counts as open while it asked within this window; it asks every few seconds.</summary>
        public const int OnlineSeconds = 15;

        public static async Task<TvPendingLaunchRow?> TakeNextTvLaunchAsync(this LogicContext ctx, TvLaunchTargetData target, CancellationToken ct)
        {
            // Asking is also what lists the TV as open; the launch is handed out once and only to its own TV.
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH tv AS (
                    SELECT
                        session."Id",
                        session."RotationRevision"
                    FROM
                        "AccountSessions" AS session
                        JOIN "Accounts" AS account ON account."Id" = session."AccountId"
                    WHERE
                        session."PublicId" = @TargetPublicId
                        AND session."RotationRevision" = @TargetRevision
                        AND session."ActiveProfileId" = @ProfileId
                        AND session."DevicePlatform" = 'AndroidTV'
                        AND session."RevokedAt" IS NULL
                        AND session."ExpiresAt" > statement_timestamp()
                        AND account."IsEnabled"
                        AND account."CredentialRevision" = session."CredentialRevision"
                ),
                polled AS (
                    INSERT INTO
                        "PlaybackLaunchTargets" ("SessionId", "SessionRevision", "PolledAt")
                    SELECT
                        tv."Id",
                        tv."RotationRevision",
                        statement_timestamp()
                    FROM
                        tv
                    ON CONFLICT ("SessionId") DO UPDATE
                    SET
                        "SessionRevision" = EXCLUDED."SessionRevision",
                        "PolledAt" = EXCLUDED."PolledAt"
                    RETURNING
                        "SessionId"
                )
                UPDATE
                    "PlaybackLaunches" AS launch
                SET
                    "DeliveredAt" = statement_timestamp()
                WHERE
                    launch."Id" = (
                        SELECT
                            pending."Id"
                        FROM
                            "PlaybackLaunches" AS pending
                            JOIN "AccountSessions" AS controller ON controller."Id" = pending."ControllerSessionId"
                            JOIN "Accounts" AS account ON account."Id" = controller."AccountId"
                            JOIN "AccountSessions" AS target ON target."Id" = pending."TargetSessionId"
                        WHERE
                            pending."TargetSessionId" = (SELECT polled."SessionId" FROM polled)
                            AND pending."DeliveredAt" IS NULL
                            AND pending."ExpiresAt" > statement_timestamp()
                            AND pending."ProfileId" = @ProfileId
                            AND controller."RotationRevision" = pending."ControllerSessionRevision"
                            AND controller."ActiveProfileId" = pending."ProfileId"
                            AND controller."AccountId" = target."AccountId"
                            AND controller."RevokedAt" IS NULL
                            AND controller."ExpiresAt" > statement_timestamp()
                            AND account."IsEnabled"
                            AND account."CredentialRevision" = controller."CredentialRevision"
                        ORDER BY
                            pending."CreatedAt",
                            pending."Id"
                        LIMIT 1
                        FOR UPDATE OF pending SKIP LOCKED
                    )
                RETURNING
                    launch."Id",
                    launch."MediaAssetId";
                """;
            sql.Parameters.Add(target);
            return await ctx.ReadOptionalAsync<TvPendingLaunchRow>(sql, ct);
        }

        public static async Task<Guid> QueueTvLaunchAsync(this LogicContext ctx, TvLaunchControllerData controller, TvLaunchRequestData request,
            CancellationToken ct)
        {
            // Only an open TV of the same account, on the same profile, can be asked; never the asking session itself.
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                INSERT INTO
                    "PlaybackLaunches" ("Id", "TargetSessionId", "ControllerSessionId", "ControllerSessionRevision", "ProfileId", "MediaAssetId")
                SELECT
                    @LaunchId,
                    target."Id",
                    controller."Id",
                    controller."RotationRevision",
                    @ProfileId,
                    asset."Id"
                FROM
                    "AccountSessions" AS controller
                    JOIN "Accounts" AS account ON account."Id" = controller."AccountId"
                    JOIN "AccountSessions" AS target ON target."AccountId" = controller."AccountId"
                    JOIN "PlaybackLaunchTargets" AS open ON open."SessionId" = target."Id"
                    JOIN "MediaAssets" AS asset ON asset."Id" = @MediaAssetId
                WHERE
                    controller."PublicId" = @ControllerPublicId
                    AND controller."RotationRevision" = @ControllerRevision
                    AND controller."AccountId" = @AccountId
                    AND controller."ActiveProfileId" = @ProfileId
                    AND controller."RevokedAt" IS NULL
                    AND controller."ExpiresAt" > statement_timestamp()
                    AND account."IsEnabled"
                    AND account."CredentialRevision" = controller."CredentialRevision"
                    AND target."PublicId" = @TvPublicId
                    AND target."Id" <> controller."Id"
                    AND target."DevicePlatform" = 'AndroidTV'
                    AND target."ActiveProfileId" = @ProfileId
                    AND target."RevokedAt" IS NULL
                    AND target."ExpiresAt" > statement_timestamp()
                    AND target."CredentialRevision" = account."CredentialRevision"
                    AND open."SessionRevision" = target."RotationRevision"
                    AND open."PolledAt" > statement_timestamp() - interval '{OnlineSeconds} seconds'
                RETURNING
                    "Id" AS "LaunchId";
                """;
            sql.Parameters.Add(controller);
            sql.Parameters.Add(request);
            return (await ctx.ReadOptionalAsync<TvLaunchIdData>(sql, ct)
                ?? throw new KeyNotFoundException("This TV is not open for this profile.")).LaunchId;
        }

        public static async Task AttachTvLaunchAsync(this LogicContext ctx, TvLaunchTargetData target, TvLaunchAttachData attach, CancellationToken ct)
        {
            // The TV links the playback it started for the launch; the phone that asked becomes its remote.
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH launch AS (
                    SELECT
                        pending."Id",
                        pending."ControllerSessionId",
                        pending."ControllerSessionRevision",
                        playback."Id" AS "PlaybackId"
                    FROM
                        "PlaybackLaunches" AS pending
                        JOIN "AccountSessions" AS tv ON tv."Id" = pending."TargetSessionId"
                        JOIN "Accounts" AS account ON account."Id" = tv."AccountId"
                        JOIN "AccountSessions" AS controller ON controller."Id" = pending."ControllerSessionId"
                        JOIN "PlaybackSessions" AS playback ON playback."PublicId" = @PlaybackSessionId
                    WHERE
                        pending."Id" = @LaunchId
                        AND pending."DeliveredAt" IS NOT NULL
                        AND pending."CompanionGrantId" IS NULL
                        AND tv."PublicId" = @TargetPublicId
                        AND tv."RotationRevision" = @TargetRevision
                        AND tv."ActiveProfileId" = @ProfileId
                        AND tv."DevicePlatform" = 'AndroidTV'
                        AND tv."RevokedAt" IS NULL
                        AND tv."ExpiresAt" > statement_timestamp()
                        AND account."IsEnabled"
                        AND account."CredentialRevision" = tv."CredentialRevision"
                        AND playback."OwnerSessionId" = tv."Id"
                        AND playback."OwnerSessionRevision" = tv."RotationRevision"
                        AND playback."ProfileId" = pending."ProfileId"
                        AND playback."MediaAssetId" = pending."MediaAssetId"
                        AND playback."EndedAt" IS NULL
                        AND controller."RotationRevision" = pending."ControllerSessionRevision"
                        AND controller."ActiveProfileId" = pending."ProfileId"
                        AND controller."RevokedAt" IS NULL
                        AND controller."ExpiresAt" > statement_timestamp()
                        AND controller."CredentialRevision" = account."CredentialRevision"
                    FOR UPDATE OF pending
                ),
                state AS (
                    INSERT INTO
                        "PlaybackCompanionStates" ("PlaybackSessionId")
                    SELECT
                        launch."PlaybackId"
                    FROM
                        launch
                    ON CONFLICT ("PlaybackSessionId") DO NOTHING
                ),
                access AS (
                    INSERT INTO
                        "PlaybackCompanionGrants" AS existing ("Id", "PlaybackSessionId", "ControllerSessionId", "ControllerSessionRevision")
                    SELECT
                        @GrantId,
                        launch."PlaybackId",
                        launch."ControllerSessionId",
                        launch."ControllerSessionRevision"
                    FROM
                        launch
                    ON CONFLICT ("PlaybackSessionId", "ControllerSessionId") DO UPDATE
                    SET
                        "ControllerSessionRevision" = EXCLUDED."ControllerSessionRevision",
                        "RevokedAt" = NULL
                    RETURNING
                        existing."Id"
                )
                UPDATE
                    "PlaybackLaunches" AS linked
                SET
                    "CompanionGrantId" = (SELECT access."Id" FROM access)
                FROM
                    launch
                WHERE
                    linked."Id" = launch."Id"
                RETURNING
                    linked."Id" AS "LaunchId";
                """;
            sql.Parameters.Add(target);
            sql.Parameters.Add(attach);
            _ = await ctx.ReadOptionalAsync<TvLaunchIdData>(sql, ct)
                ?? throw new KeyNotFoundException("This launch is not waiting for this playback.");
        }
    }
}
