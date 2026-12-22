using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Playback
{
    /// <summary>
    /// The phone remote: a phone steers any Jularr TV signed in to its account, without a code. Every step re-checks both sessions the way
    /// <see cref="TvLaunchLogic"/> does, so a revoked phone or a signed-out TV stops it at once.
    /// </summary>
    internal static class RemoteLogic
    {
        /// <summary>A TV counts as open while it asked within this window; its ask waits up to 25 s.</summary>
        public const int OpenSeconds = 40;
        public const int MaximumWaitingCommands = 50;

        // A controller's own session and a TV of its account, both still valid.
        private const string Pair =
            """
                "AccountSessions" AS controller
                JOIN "Accounts" AS account ON account."Id" = controller."AccountId"
                JOIN "AccountSessions" AS target ON target."AccountId" = controller."AccountId"
                    AND target."Id" <> controller."Id"
                    AND target."DevicePlatform" = 'AndroidTV'
                    AND target."RevokedAt" IS NULL
                    AND target."ExpiresAt" > statement_timestamp()
                    AND target."CredentialRevision" = account."CredentialRevision"
            """;

        private const string ControllerIsValid =
            """
                controller."PublicId" = @ControllerPublicId
                AND controller."RotationRevision" = @ControllerRevision
                AND controller."AccountId" = @AccountId
                AND controller."RevokedAt" IS NULL
                AND controller."ExpiresAt" > statement_timestamp()
                AND account."IsEnabled"
                AND account."CredentialRevision" = controller."CredentialRevision"
            """;

        // The TV's own session, still valid.
        private const string OwnTv =
            """
                "AccountSessions" AS tv
                JOIN "Accounts" AS account ON account."Id" = tv."AccountId"
                    AND account."IsEnabled"
                    AND account."CredentialRevision" = tv."CredentialRevision"
            WHERE
                tv."PublicId" = @TargetPublicId
                AND tv."RotationRevision" = @TargetRevision
                AND tv."DevicePlatform" = 'AndroidTV'
                AND tv."RevokedAt" IS NULL
                AND tv."ExpiresAt" > statement_timestamp()
            """;

        public static async Task<IReadOnlyList<RemoteTvV1>> ReadRemoteTvsAsync(this LogicContext ctx, RemoteControllerData controller, RemoteTvIdData? only, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    target."PublicId" AS "Id",
                    target."DeviceName" AS "Name",
                    COALESCE(remote."PolledAt" > statement_timestamp() - interval '{OpenSeconds} seconds', FALSE) AS "IsOpen",
                    COALESCE(remote."IsAllowed", TRUE) AS "IsAllowed",
                    COALESCE(remote."PolledAt" > statement_timestamp() - interval '{OpenSeconds} seconds' AND remote."Screen" = 'player', FALSE) AS "HasPlayer"
                FROM
                {Pair}
                    LEFT JOIN "PlaybackRemoteTvs" AS remote ON remote."SessionId" = target."Id" AND remote."SessionRevision" = target."RotationRevision"
                WHERE
                {ControllerIsValid}
                    {(only is null ? "" : "AND target.\"PublicId\" = @TvPublicId")}
                ORDER BY
                    target."DeviceName",
                    target."Id"
                LIMIT 25;
                """;
            sql.Parameters.Add(controller);
            if (only is not null) sql.Parameters.Add(only);
            return await ctx.ReadSql.ReadListAsync<RemoteTvV1>(sql, ct);
        }

        public static async Task<RemoteStateRow> ReadRemoteStateAsync(this LogicContext ctx, RemoteControllerData controller, RemoteTvIdData tv, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    COALESCE(remote."StateRevision", 0) AS "Revision",
                    remote."ReportedAt",
                    remote."State"
                FROM
                {Pair}
                    LEFT JOIN "PlaybackRemoteTvs" AS remote ON remote."SessionId" = target."Id" AND remote."SessionRevision" = target."RotationRevision"
                WHERE
                {ControllerIsValid}
                    AND target."PublicId" = @TvPublicId;
                """;
            sql.Parameters.Add(controller);
            sql.Parameters.Add(tv);
            return await ctx.ReadSql.ReadOptionalAsync<RemoteStateRow>(sql, ct) ?? throw new KeyNotFoundException("This TV is unavailable.");
        }

        public static async Task QueueRemoteCommandAsync(this LogicContext ctx, RemoteControllerData controller, RemoteTvIdData tv, RemoteCommandDataV1 command,
            CancellationToken ct)
        {
            var target = (await ctx.ReadRemoteTvsAsync(controller, tv, ct)).SingleOrDefault() ?? throw new KeyNotFoundException("This TV is unavailable.");
            if (!target.IsOpen) throw new ServiceUnavailableException("remote_tv_closed");
            if (!target.IsAllowed) throw new ServiceUnavailableException("remote_tv_not_allowed");

            // The TV's row is the one lock: order and the limit hold for phones that send at once, and a take does not overtake them.
            var locked = new SqlStatement();
            locked.Statement =
                $"""
                SELECT
                    target."Id" AS "TargetSessionId",
                    controller."Id" AS "ControllerSessionId"
                FROM
                {Pair}
                    JOIN "PlaybackRemoteTvs" AS remote ON remote."SessionId" = target."Id" AND remote."SessionRevision" = target."RotationRevision"
                WHERE
                {ControllerIsValid}
                    AND target."PublicId" = @TvPublicId
                    AND remote."IsAllowed"
                FOR UPDATE OF
                    remote;
                """;
            locked.Parameters.Add(controller);
            locked.Parameters.Add(tv);
            var pair = await ctx.ReadOptionalAsync<RemotePairRow>(locked, ct) ?? throw new ServiceUnavailableException("remote_tv_closed");
            await ctx.RemoveExpiredRemoteCommandsAsync(ct);

            var insert = new SqlStatement();
            insert.Statement =
                $"""
                INSERT INTO
                    "PlaybackRemoteCommands" ("TargetSessionId", "Id", "ControllerSessionId", "ControllerSessionRevision", "Type", "Key", "PositionMs", "TrackKey", "Text")
                SELECT
                    @TargetSessionId,
                    @Id,
                    @ControllerSessionId,
                    @ControllerRevision,
                    @Type,
                    CASE WHEN @Type = 'key' THEN @Key END,
                    CASE WHEN @Type = 'seek' THEN @PositionMs END,
                    CASE WHEN @Type IN ('audio', 'subtitle') THEN @TrackKey END,
                    CASE WHEN @Type = 'text' THEN COALESCE(@Text, '') END
                WHERE
                    (
                        SELECT
                            count(*)
                        FROM
                            "PlaybackRemoteCommands" AS waiting
                        WHERE
                            waiting."TargetSessionId" = @TargetSessionId
                            AND waiting."DeliveredAt" IS NULL
                    ) < {MaximumWaitingCommands}
                ON CONFLICT ("TargetSessionId", "Id") DO NOTHING;
                """;
            insert.Parameters.Add(pair);
            insert.Parameters.Add(controller);
            insert.Parameters.Add(command);
            if (await ctx.ExecuteAsyncForAffectedRows(insert, ct) == 1) return;

            // Nothing inserted: the same command again (fine), or the TV has too many waiting.
            var repeated = new SqlStatement();
            repeated.Statement =
                """
                SELECT
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "PlaybackRemoteCommands" AS command
                        WHERE
                            command."TargetSessionId" = @TargetSessionId
                            AND command."Id" = @Id
                    ) AS "IsWaiting";
                """;
            repeated.Parameters.Add(pair);
            repeated.Parameters.Add(command);
            if (!(await ctx.ReadRequiredAsync<RemoteWaitingRow>(repeated, ct)).IsWaiting) throw new ServiceUnavailableException("remote_queue_full");
        }

        /// <summary>The TV asked: it is listed as open. Null when it is not a valid Android TV session.</summary>
        public static async Task<RemoteMarkRow?> MarkRemoteTvAsync(this LogicContext ctx, TvLaunchTargetData tv, RemoteSwitchData allowed, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                INSERT INTO
                    "PlaybackRemoteTvs" AS remote ("SessionId", "SessionRevision", "PolledAt", "IsAllowed")
                SELECT
                    tv."Id",
                    tv."RotationRevision",
                    statement_timestamp(),
                    COALESCE(@IsAllowed, TRUE)
                FROM
                {OwnTv}
                ON CONFLICT ("SessionId") DO UPDATE
                SET
                    "SessionRevision" = EXCLUDED."SessionRevision",
                    "PolledAt" = EXCLUDED."PolledAt",
                    "IsAllowed" = COALESCE(@IsAllowed, remote."IsAllowed"),
                    "Screen" = CASE WHEN remote."SessionRevision" = EXCLUDED."SessionRevision" THEN remote."Screen" END,
                    "State" = CASE WHEN remote."SessionRevision" = EXCLUDED."SessionRevision" THEN remote."State" END,
                    "ReportedAt" = CASE WHEN remote."SessionRevision" = EXCLUDED."SessionRevision" THEN remote."ReportedAt" END
                RETURNING
                    "SessionId" AS "TargetSessionId",
                    "IsAllowed";
                """;
            sql.Parameters.Add(tv);
            sql.Parameters.Add(allowed);
            var mark = await ctx.ReadOptionalAsync<RemoteMarkRow>(sql, ct);
            await ctx.RemoveExpiredRemoteCommandsAsync(ct);
            if (mark is { IsAllowed: false })
            {
                // Switched off: what still waits is dropped, not played later.
                var drop = new SqlStatement();
                drop.Statement =
                    """
                    DELETE FROM
                        "PlaybackRemoteCommands"
                    WHERE
                        "TargetSessionId" = @TargetSessionId;
                    """;
                drop.Parameters.Add(mark);
                await ctx.ExecuteAsyncForAffectedRows(drop, ct);
            }

            return mark;
        }

        /// <summary>Hands the waiting commands out once, in the order they came; a command of a phone that signed out meanwhile stays behind.</summary>
        public static async Task<IReadOnlyList<RemoteCommandV1>> TakeRemoteCommandsAsync(this LogicContext ctx, TvLaunchTargetData tv, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH taken AS (
                    UPDATE
                        "PlaybackRemoteCommands" AS command
                    SET
                        "DeliveredAt" = statement_timestamp()
                    FROM
                        "AccountSessions" AS tv,
                        "AccountSessions" AS controller,
                        "Accounts" AS account
                    WHERE
                        tv."PublicId" = @TargetPublicId
                        AND command."TargetSessionId" = tv."Id"
                        AND command."DeliveredAt" IS NULL
                        AND command."ExpiresAt" > statement_timestamp()
                        AND controller."Id" = command."ControllerSessionId"
                        AND controller."RotationRevision" = command."ControllerSessionRevision"
                        AND controller."AccountId" = tv."AccountId"
                        AND controller."RevokedAt" IS NULL
                        AND controller."ExpiresAt" > statement_timestamp()
                        AND account."Id" = controller."AccountId"
                        AND account."IsEnabled"
                        AND account."CredentialRevision" = controller."CredentialRevision"
                    RETURNING
                        command."Sequence",
                        command."Id",
                        command."Type",
                        command."Key",
                        command."PositionMs",
                        command."TrackKey",
                        command."Text"
                )
                SELECT
                    taken."Id",
                    taken."Type",
                    taken."Key",
                    taken."PositionMs",
                    taken."TrackKey",
                    taken."Text"
                FROM
                    taken
                ORDER BY
                    taken."Sequence";
                """;
            sql.Parameters.Add(tv);
            return await ctx.Sql.ReadListAsync<RemoteCommandV1>(sql, ct);
        }

        /// <summary>The cheap look of a waiting TV: is there a command or a launch to take?</summary>
        public static async Task<bool> HasWaitingForTvAsync(this LogicContext ctx, TvLaunchTargetData tv, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "AccountSessions" AS tv
                            JOIN "PlaybackRemoteCommands" AS command ON command."TargetSessionId" = tv."Id"
                        WHERE
                            tv."PublicId" = @TargetPublicId
                            AND command."DeliveredAt" IS NULL
                            AND command."ExpiresAt" > statement_timestamp()
                    ) OR EXISTS (
                        SELECT
                            1
                        FROM
                            "AccountSessions" AS tv
                            JOIN "PlaybackLaunches" AS launch ON launch."TargetSessionId" = tv."Id"
                        WHERE
                            tv."PublicId" = @TargetPublicId
                            AND launch."DeliveredAt" IS NULL
                            AND launch."ExpiresAt" > statement_timestamp()
                    ) AS "IsWaiting";
                """;
            sql.Parameters.Add(tv);
            return (await ctx.ReadSql.ReadRequiredAsync<RemoteWaitingRow>(sql, ct)).IsWaiting;
        }

        public static async Task<bool> ReportRemoteStateAsync(this LogicContext ctx, TvLaunchTargetData tv, RemoteReportData report, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                INSERT INTO
                    "PlaybackRemoteTvs" AS remote ("SessionId", "SessionRevision", "StateRevision", "Screen", "State", "ReportedAt")
                SELECT
                    tv."Id",
                    tv."RotationRevision",
                    1,
                    @Screen,
                    @State,
                    statement_timestamp()
                FROM
                {OwnTv}
                ON CONFLICT ("SessionId") DO UPDATE
                SET
                    "SessionRevision" = EXCLUDED."SessionRevision",
                    "StateRevision" = remote."StateRevision" + 1,
                    "Screen" = EXCLUDED."Screen",
                    "State" = EXCLUDED."State",
                    "ReportedAt" = EXCLUDED."ReportedAt";
                """;
            sql.Parameters.Add(tv);
            sql.Parameters.Add(report);
            return await ctx.ExecuteAsyncForAffectedRows(sql, ct) == 1;
        }

        private static async Task RemoveExpiredRemoteCommandsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "PlaybackRemoteCommands"
                WHERE
                    "ExpiresAt" <= statement_timestamp();
                """;
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
