using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.AniList;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.AniList.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.AniList
{
    // A profile's own AniList account: its connection, the list as last read and the progress taken over from it or sent to it.
    internal static class AniListLogic
    {
        public static Task<AniListApplicationData?> ReadAniListApplicationAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    provider."IsEnabled",
                    provider."ExternalId" AS "ClientId",
                    provider."ProtectedSecret"
                FROM
                    "Providers" AS provider
                WHERE
                    provider."Key" = 'anilist';
                """;
            return ctx.ReadSql.ReadOptionalAsync<AniListApplicationData>(sql, ct);
        }

        // Sending is on from the moment an AniList user is connected (only progress made from then on goes out); the same user connected again keeps the profile's choice.
        public static async Task SaveAniListConnectionAsync(this LogicContext ctx, AniListConnectionSaveData data, CancellationToken ct)
        {
            // One AniList user belongs to one profile.
            var taken = new SqlStatement();
            taken.Statement =
                """
                SELECT
                    connection."ProfileId"
                FROM
                    "AniListConnections" AS connection
                WHERE
                    connection."ViewerId" = @ViewerId
                    AND connection."ProfileId" <> @ProfileId;
                """;
            taken.Parameters.Add(data);
            if (await ctx.ReadSql.ReadOptionalAsync<AniListProfileData>(taken, ct) is not null)
            {
                throw new DataValidationException(nameof(data.ViewerId), "duplicate_value");
            }

            // Another AniList user brings another list.
            var reset = new SqlStatement();
            reset.Statement =
                """
                DELETE FROM
                    "AniListEntries" AS entry
                USING
                    "AniListConnections" AS connection
                WHERE
                    connection."ProfileId" = entry."ProfileId"
                    AND entry."ProfileId" = @ProfileId
                    AND connection."ViewerId" <> @ViewerId;
                """;
            reset.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(reset, ct);

            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "AniListConnections" ("ProfileId", "ViewerId", "ViewerName", "ProtectedToken", "ExpiresAt", "PushEnabledAt")
                VALUES
                    (@ProfileId, @ViewerId, @ViewerName, @ProtectedToken, @ExpiresAt, now())
                ON CONFLICT ("ProfileId") DO UPDATE
                SET
                    "PushEnabledAt" = CASE WHEN "AniListConnections"."ViewerId" = EXCLUDED."ViewerId" THEN "AniListConnections"."PushEnabledAt" ELSE now() END,
                    "SyncedAt" = CASE WHEN "AniListConnections"."ViewerId" = EXCLUDED."ViewerId" THEN "AniListConnections"."SyncedAt" END,
                    "ViewerId" = EXCLUDED."ViewerId",
                    "ViewerName" = EXCLUDED."ViewerName",
                    "ProtectedToken" = EXCLUDED."ProtectedToken",
                    "ExpiresAt" = EXCLUDED."ExpiresAt",
                    "ConnectedAt" = now(),
                    "FailureCode" = NULL;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The list goes with the connection; progress in Jularr stays.
        public static async Task DeleteAniListConnectionAsync(this LogicContext ctx, AniListProfileData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "AniListConnections" AS connection
                WHERE
                    connection."ProfileId" = @ProfileId;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task SaveAniListPushAsync(this LogicContext ctx, AniListPushSaveData data, CancellationToken ct)
        {
            // Only progress made after sending was switched on is sent.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AniListConnections" AS connection
                SET
                    "PushEnabledAt" = CASE WHEN @IsPushEnabled THEN coalesce(connection."PushEnabledAt", now()) END
                WHERE
                    connection."ProfileId" = @ProfileId;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new KeyNotFoundException("The AniList account is not connected.");
            }
        }

        public static Task<IReadOnlyList<AniListSyncConnectionData>> ReadAniListConnectionsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    connection."ProfileId",
                    connection."ViewerId",
                    connection."ProtectedToken",
                    connection."ExpiresAt",
                    connection."PushEnabledAt"
                FROM
                    "AniListConnections" AS connection
                ORDER BY
                    connection."ProfileId";
                """;
            return ctx.ReadSql.ReadListAsync<AniListSyncConnectionData>(sql, ct);
        }

        // The entries of a list as AniList has them now; an entry that left the list leaves here. What was taken over and sent stays as it was.
        public static async Task SaveAniListEntriesAsync(this LogicContext ctx, AniListEntriesSaveData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH incoming AS (
                    SELECT
                        item."MediaId",
                        item."ListEntryId",
                        item."IsManga",
                        item."Title",
                        item."CoverUrl",
                        item."Status",
                        item."Progress",
                        item."ProgressVolumes",
                        item."Score",
                        item."TotalCount",
                        item."TotalVolumes",
                        item."UpdatedAt",
                        item."Fields"
                    FROM
                        jsonb_to_recordset(@Entries::jsonb) AS item (
                            "MediaId" integer,
                            "ListEntryId" bigint,
                            "IsManga" boolean,
                            "Title" text,
                            "CoverUrl" text,
                            "Status" text,
                            "Progress" integer,
                            "ProgressVolumes" integer,
                            "Score" smallint,
                            "TotalCount" integer,
                            "TotalVolumes" integer,
                            "UpdatedAt" timestamptz,
                            "Fields" jsonb
                        )
                ),
                options AS (
                    UPDATE
                        "AniListConnections" AS connection
                    SET
                        "Options" = @Options::jsonb
                    WHERE
                        connection."ProfileId" = @ProfileId
                        AND @Options::text IS NOT NULL
                        AND connection."Options" IS DISTINCT FROM @Options::jsonb
                ),
                removed AS (
                    DELETE FROM
                        "AniListEntries" AS entry
                    WHERE
                        entry."ProfileId" = @ProfileId
                        AND @IsWhole
                        AND NOT EXISTS (
                            SELECT
                                1
                            FROM
                                incoming
                            WHERE
                                incoming."MediaId" = entry."MediaId"
                        )
                )
                INSERT INTO
                    "AniListEntries" AS kept ("ProfileId", "MediaId", "ListEntryId", "IsManga", "Title", "CoverUrl", "Status", "Progress", "ProgressVolumes", "Score", "TotalCount", "TotalVolumes", "RemoteUpdatedAt",
                        "Fields", "ImportedUpdatedAt")
                SELECT
                    @ProfileId,
                    incoming."MediaId",
                    incoming."ListEntryId",
                    incoming."IsManga",
                    incoming."Title",
                    incoming."CoverUrl",
                    incoming."Status",
                    incoming."Progress",
                    incoming."ProgressVolumes",
                    incoming."Score",
                    incoming."TotalCount",
                    incoming."TotalVolumes",
                    incoming."UpdatedAt",
                    incoming."Fields",
                    CASE WHEN NOT @IsWhole THEN incoming."UpdatedAt" END
                FROM
                    incoming
                ON CONFLICT ("ProfileId", "MediaId") DO UPDATE
                SET
                    "ListEntryId" = EXCLUDED."ListEntryId",
                    "IsManga" = EXCLUDED."IsManga",
                    "Title" = EXCLUDED."Title",
                    "CoverUrl" = EXCLUDED."CoverUrl",
                    "Status" = EXCLUDED."Status",
                    "Progress" = EXCLUDED."Progress",
                    "ProgressVolumes" = EXCLUDED."ProgressVolumes",
                    "Score" = EXCLUDED."Score",
                    "TotalCount" = EXCLUDED."TotalCount",
                    "TotalVolumes" = EXCLUDED."TotalVolumes",
                    "RemoteUpdatedAt" = EXCLUDED."RemoteUpdatedAt",
                    "Fields" = EXCLUDED."Fields",
                    "ImportedUpdatedAt" = coalesce(EXCLUDED."ImportedUpdatedAt", kept."ImportedUpdatedAt");
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The entry left the person's list; progress made here stays.
        public static async Task DeleteAniListEntryAsync(this LogicContext ctx, AniListProfileData profile, AniListMediaData media, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "AniListEntries" AS entry
                WHERE
                    entry."ProfileId" = @ProfileId
                    AND entry."MediaId" = @MediaId;
                """;
            sql.Parameters.Add(profile);
            sql.Parameters.Add(media);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Which entry of AniList a title that is not on the list is: the title's own, else that of its first season.
        public static Task<AniListAddData?> ReadAniListAddAsync(this LogicContext ctx, AniListChoiceData choice, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    known."Value"::integer AS "MediaId",
                    work."MediaTypeId" = 3 AS "IsManga",
                    connection."Options"::text AS "Options"
                FROM
                    "Works" AS work
                    JOIN "AniListConnections" AS connection ON connection."ProfileId" = @ProfileId
                    CROSS JOIN LATERAL (
                        SELECT
                            identity."Value",
                            0 AS "Place"
                        FROM
                            "WorkExternalIdentities" AS identity
                        WHERE
                            identity."WorkId" = work."Id"
                            AND identity."Namespace" = 'anilist'
                        UNION ALL
                        SELECT
                            identity."Value",
                            greatest(unit."Number", 1)::integer
                        FROM
                            "WorkUnits" AS unit
                            JOIN "WorkUnitExternalIdentities" AS identity ON identity."WorkUnitId" = unit."Id" AND identity."Namespace" = 'anilist'
                        WHERE
                            unit."WorkId" = work."Id"
                            AND unit."WorkUnitTypeId" = 1
                            -- The specials only when they are asked for.
                            AND (unit."Number" > 0 OR @MediaId::integer IS NOT NULL)
                    ) AS known
                WHERE
                    work."Id" = @WorkId
                    AND known."Value" ~ '^[1-9][0-9]{0,8}$'
                    AND (@MediaId::integer IS NULL OR known."Value" = @MediaId::text)
                ORDER BY
                    known."Place",
                    known."Value"::integer
                LIMIT 1;
                """;
            sql.Parameters.Add(choice);
            return ctx.ReadSql.ReadOptionalAsync<AniListAddData>(sql, ct);
        }

        // The entries AniList has for the seasons of a title, from the stored mapping: AniList is asked nothing.
        public static Task<IReadOnlyList<WorkAniListPartV1>> ReadAniListPartsAsync(this LogicContext ctx, AniListWorkPartsData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    identity."Value"::integer AS "MediaId",
                    unit."Number"::integer AS "SeasonNumber",
                    identity."EpisodeOffset"::integer AS "EpisodeOffset",
                    entry."Status",
                    coalesce(entry."Progress", 0) AS "Progress",
                    entry."TotalCount" AS "Total"
                FROM
                    "WorkUnits" AS unit
                    JOIN "WorkUnitExternalIdentities" AS identity ON identity."WorkUnitId" = unit."Id" AND identity."Namespace" = 'anilist'
                    LEFT JOIN "AniListEntries" AS entry ON entry."ProfileId" = @ProfileId AND entry."MediaId"::text = identity."Value"
                WHERE
                    unit."WorkId" = @WorkId
                    AND unit."WorkUnitTypeId" = 1
                    AND unit."Number" = floor(unit."Number")
                    AND identity."Value" ~ '^[1-9][0-9]{0,8}$'
                ORDER BY
                    unit."Number" = 0,
                    unit."Number",
                    identity."EpisodeOffset",
                    identity."Value"::integer;
                """;
            sql.Parameters.Add(data);
            return ctx.ReadSql.ReadListAsync<WorkAniListPartV1>(sql, ct);
        }

        // Entries of a title in the library whose AniList state changed since it was taken over; the others wait as pending matches.
        public static Task<IReadOnlyList<AniListEntryData>> ReadAniListImportEntriesAsync(this LogicContext ctx, AniListProfileData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    entry."MediaId",
                    entry."ListEntryId",
                    entry."IsManga",
                    entry."Status",
                    entry."Progress",
                    entry."ProgressVolumes",
                    entry."TotalCount",
                    entry."TotalVolumes",
                    entry."AttemptCount"::integer AS "AttemptCount"
                FROM
                    "AniListEntries" AS entry
                WHERE
                    entry."ProfileId" = @ProfileId
                    AND (entry."ImportedUpdatedAt" IS NULL OR entry."ImportedUpdatedAt" < entry."RemoteUpdatedAt")
                    AND EXISTS (
                        SELECT
                            1
                        FROM
                            "AniListEntryUnits" AS covered
                        WHERE
                            covered."ProfileId" = entry."ProfileId"
                            AND covered."MediaId" = entry."MediaId"
                    )
                ORDER BY
                    entry."MediaId"
                LIMIT 100;
                """;
            sql.Parameters.Add(data);
            return ctx.ReadSql.ReadListAsync<AniListEntryData>(sql, ct);
        }

        // Entries the profile tracks whose progress in Jularr moved after sending was switched on and since they were last looked at.
        public static Task<IReadOnlyList<AniListEntryData>> ReadAniListPushEntriesAsync(this LogicContext ctx, AniListProfileData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    entry."MediaId",
                    entry."ListEntryId",
                    entry."IsManga",
                    entry."Status",
                    entry."Progress",
                    entry."ProgressVolumes",
                    entry."TotalCount",
                    entry."TotalVolumes",
                    entry."AttemptCount"::integer AS "AttemptCount"
                FROM
                    "AniListEntries" AS entry
                    JOIN "AniListConnections" AS connection ON connection."ProfileId" = entry."ProfileId"
                WHERE
                    entry."ProfileId" = @ProfileId
                    AND connection."PushEnabledAt" IS NOT NULL
                    AND entry."Status" IN ('CURRENT', 'REPEATING', 'PLANNING')
                    AND (entry."NextAttemptAt" IS NULL OR entry."NextAttemptAt" <= now())
                    AND EXISTS (
                        SELECT
                            1
                        FROM
                            "AniListEntryUnits" AS covered
                            JOIN "MediaProgress" AS progress ON progress."ProfileId" = covered."ProfileId"
                                AND progress."WorkId" = covered."WorkId"
                                AND progress."WorkUnitId" IS NOT DISTINCT FROM covered."WorkUnitId"
                        WHERE
                            covered."ProfileId" = entry."ProfileId"
                            AND covered."MediaId" = entry."MediaId"
                            AND progress."IsCompleted"
                            AND progress."UpdatedAt" >= greatest(connection."PushEnabledAt", coalesce(entry."PushCheckedAt", connection."PushEnabledAt"))
                    )
                ORDER BY
                    entry."MediaId"
                LIMIT 100;
                """;
            sql.Parameters.Add(data);
            return ctx.ReadSql.ReadListAsync<AniListEntryData>(sql, ct);
        }

        // The films, episodes and volumes entries cover, among the titles the profile may open and that are out, with what the profile finished.
        public static Task<IReadOnlyList<AniListUnitData>> ReadAniListUnitsAsync(this LogicContext ctx, AniListUnitsReadData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    covered."MediaId",
                    covered."WorkId",
                    covered."WorkUnitId",
                    covered."Number",
                    coalesce(progress."IsCompleted", FALSE) AS "IsCompleted",
                    progress."CompletedAt",
                    entry."IsManga" AS "IsVolume"
                FROM
                    jsonb_array_elements_text(@MediaIds::jsonb) AS wanted (id)
                    JOIN "AniListEntryUnits" AS covered ON covered."ProfileId" = @ProfileId AND covered."MediaId" = wanted.id::integer
                    JOIN "AniListEntries" AS entry ON entry."ProfileId" = covered."ProfileId" AND entry."MediaId" = covered."MediaId"
                    LEFT JOIN "WorkUnits" AS unit ON unit."Id" = covered."WorkUnitId"
                    LEFT JOIN "MediaProgress" AS progress ON progress."ProfileId" = covered."ProfileId"
                        AND progress."WorkId" = covered."WorkId"
                        AND progress."WorkUnitId" IS NOT DISTINCT FROM covered."WorkUnitId"
                WHERE
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "ProfileWorks" AS visible
                        WHERE
                            visible."ProfileId" = @ProfileId
                            AND visible."WorkId" = covered."WorkId"
                    )
                    AND (
                        unit."Id" IS NULL
                        OR unit."ReleasedOn" IS NULL
                        OR unit."ReleasedOn" <= current_date
                        OR EXISTS (SELECT 1 FROM "MediaAssets" AS asset WHERE asset."WorkUnitId" = unit."Id")
                    )
                ORDER BY
                    covered."MediaId",
                    covered."Number";
                """;
            sql.Parameters.Add(data);
            return ctx.ReadSql.ReadListAsync<AniListUnitData>(sql, ct);
        }

        // Units AniList counts as done are finished here, never one taken back; every looked-at entry of a library title counts as taken over.
        public static async Task ApplyAniListImportAsync(this LogicContext ctx, AniListImportData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "Locator", "Progression", "IsCompleted", "CompletedAt")
                SELECT
                    @ProfileId,
                    item."WorkId",
                    item."WorkUnitId",
                    CASE WHEN item."IsVolume" THEN 2 ELSE 1 END,
                    CASE WHEN item."IsVolume" THEN NULL ELSE 0 END,
                    CASE WHEN item."IsVolume" THEN 's0/b0' END,
                    CASE WHEN item."IsVolume" THEN 1 END,
                    TRUE,
                    now()
                FROM
                    jsonb_to_recordset(@Completions::jsonb) AS item ("WorkId" bigint, "WorkUnitId" bigint, "IsVolume" boolean)
                WHERE
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "ProfileWorks" AS visible
                        WHERE
                            visible."ProfileId" = @ProfileId
                            AND visible."WorkId" = item."WorkId"
                    )
                ON CONFLICT ("ProfileId", "WorkId", "WorkUnitId") DO UPDATE
                SET
                    "IsCompleted" = TRUE,
                    "CompletedAt" = coalesce("MediaProgress"."CompletedAt", now()),
                    "PositionMs" = CASE WHEN "MediaProgress"."ProgressPositionTypeId" = 1 THEN 0 ELSE "MediaProgress"."PositionMs" END,
                    "Progression" = CASE WHEN "MediaProgress"."ProgressPositionTypeId" = 2 THEN 1 ELSE "MediaProgress"."Progression" END,
                    "UpdatedAt" = now()
                WHERE
                    NOT "MediaProgress"."IsCompleted";

                UPDATE
                    "AniListEntries" AS entry
                SET
                    "ImportedUpdatedAt" = entry."RemoteUpdatedAt"
                WHERE
                    entry."ProfileId" = @ProfileId
                    AND entry."MediaId" IN (SELECT wanted.id::integer FROM jsonb_array_elements_text(@MediaIds::jsonb) AS wanted (id))
                    AND EXISTS (
                        SELECT
                            1
                        FROM
                            "AniListEntryUnits" AS covered
                        WHERE
                            covered."ProfileId" = entry."ProfileId"
                            AND covered."MediaId" = entry."MediaId"
                    );
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The connection of one profile, for a write made for it at once.
        public static Task<AniListSyncConnectionData> ReadAniListConnectionAsync(this LogicContext ctx, AniListProfileData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    connection."ProfileId",
                    connection."ViewerId",
                    connection."ProtectedToken",
                    connection."ExpiresAt",
                    connection."PushEnabledAt"
                FROM
                    "AniListConnections" AS connection
                WHERE
                    connection."ProfileId" = @ProfileId;
                """;
            sql.Parameters.Add(data);
            return ctx.ReadSql.ReadRequiredAsync<AniListSyncConnectionData>(sql, ct);
        }

        // A person's own progress: the units after it are unwatched again, and the entry is what AniList answered. Sending has nothing left to look at for it.
        public static async Task SetAniListProgressAsync(this LogicContext ctx, AniListSetData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "MediaProgress" AS progress
                USING
                    jsonb_to_recordset(@Undone::jsonb) AS item ("WorkId" bigint, "WorkUnitId" bigint)
                WHERE
                    progress."ProfileId" = @ProfileId
                    AND progress."WorkId" = item."WorkId"
                    AND progress."WorkUnitId" IS NOT DISTINCT FROM item."WorkUnitId"
                    AND progress."ProgressPositionTypeId" IN (1, 2);

                UPDATE
                    "AniListEntries" AS entry
                SET
                    "Progress" = @Progress,
                    "ProgressVolumes" = @ProgressVolumes,
                    "Status" = @Status,
                    "RemoteUpdatedAt" = @UpdatedAt,
                    "ImportedUpdatedAt" = @UpdatedAt,
                    "PushCheckedAt" = clock_timestamp(),
                    "AttemptCount" = 0,
                    "NextAttemptAt" = NULL,
                    "LastError" = NULL
                WHERE
                    entry."ProfileId" = @ProfileId
                    AND entry."MediaId" = @MediaId;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // A Work the profile may open.
        public static async Task RequireAniListWorkAsync(this LogicContext ctx, ProfileParameters profile, long workId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    visible."WorkId" AS "Id"
                FROM
                    "ProfileWorks" AS visible
                WHERE
                    visible."ProfileId" = @ProfileId
                    AND visible."WorkId" = @WorkId;
                """;
            sql.Parameters.Add(profile);
            sql.Parameters.Add(new WorkParametersV1(workId));
            _ = await ctx.ReadSql.ReadRequiredAsync<ProgressWorkData>(sql, ct);
        }

        // Entries looked at for sending; only progress made after this moment is looked at again.
        public static async Task MarkAniListCheckedAsync(this LogicContext ctx, AniListCheckedData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AniListEntries" AS entry
                SET
                    "PushCheckedAt" = @CheckedAt
                WHERE
                    entry."ProfileId" = @ProfileId
                    AND entry."MediaId" IN (SELECT wanted.id::integer FROM jsonb_array_elements_text(@MediaIds::jsonb) AS wanted (id));
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // AniList's answer is the entry's state now; the next read sees nothing new in it.
        public static async Task RecordAniListPushedAsync(this LogicContext ctx, AniListPushedData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AniListEntries" AS entry
                SET
                    "Progress" = @Progress,
                    "ProgressVolumes" = @ProgressVolumes,
                    "Status" = CASE WHEN @IsCompleted THEN 'COMPLETED' WHEN entry."Status" = 'PLANNING' THEN 'CURRENT' ELSE entry."Status" END,
                    "RemoteUpdatedAt" = @UpdatedAt,
                    "ImportedUpdatedAt" = @UpdatedAt,
                    "AttemptCount" = 0,
                    "NextAttemptAt" = NULL,
                    "LastError" = NULL
                WHERE
                    entry."ProfileId" = @ProfileId
                    AND entry."MediaId" = @MediaId;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task RecordAniListFailedAsync(this LogicContext ctx, AniListFailedData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AniListEntries" AS entry
                SET
                    "AttemptCount" = least(entry."AttemptCount" + 1, 32000),
                    "NextAttemptAt" = @NextAttemptAt,
                    "LastError" = @ErrorCode
                WHERE
                    entry."ProfileId" = @ProfileId
                    AND entry."MediaId" = @MediaId;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task CompleteAniListPassAsync(this LogicContext ctx, AniListPassData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AniListConnections" AS connection
                SET
                    "SyncedAt" = CASE WHEN @FailureCode::varchar IS NULL THEN now() ELSE connection."SyncedAt" END,
                    "FailureCode" = @FailureCode
                WHERE
                    connection."ProfileId" = @ProfileId;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
