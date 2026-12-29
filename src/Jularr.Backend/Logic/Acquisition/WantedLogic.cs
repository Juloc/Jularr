using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Acquisition
{
    internal static class WantedLogic
    {
        public static async Task RecordRequestTargetAsync(this LogicContext ctx, AcquisitionRequestData request, CancellationToken ct)
        {
            // One shared target per Work, per platform for games and per kind (e-book, audiobook) for books; a new target takes the requested quality, an existing one keeps its own.
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH target AS (
                    INSERT INTO "WantedItems" (
                        "WorkId",
                        "GamePlatformId",
                        "IsAudiobook",
                        "AcquisitionProfileId"
                    )
                    SELECT
                        @WorkId,
                        @GamePlatformId,
                        kind."IsAudiobook",
                        request."AcquisitionProfileId"
                    FROM
                        "AcquisitionRequests" AS request
                        CROSS JOIN LATERAL (VALUES (FALSE, request."IsEbookWanted"), (TRUE, request."IsAudiobookWanted")) AS kind ("IsAudiobook", "IsAsked")
                    WHERE
                        request."Id" = @Id
                        AND kind."IsAsked"
                    ON CONFLICT ("WorkId", "GamePlatformId", "IsAudiobook") DO UPDATE SET
                        "WorkId" = EXCLUDED."WorkId",
                        -- An approved request is an event: a target that waits for the feed is due again (the search takes only what lacks a file, quality or language).
                        -- One that only rests since its last request was withdrawn goes on; one an administrator paused does not.
                        "NextSearchAt" = CASE WHEN "WantedItems"."NextSearchAt" = 'infinity' OR "WantedItems"."IsPausedByWithdrawal" THEN NULL ELSE "WantedItems"."NextSearchAt" END,
                        "IsPaused" = "WantedItems"."IsPaused" AND NOT "WantedItems"."IsPausedByWithdrawal",
                        "IsPausedByWithdrawal" = FALSE
                    RETURNING
                        "Id"
                )
                INSERT INTO "RequestTargets" (
                    "AcquisitionRequestId",
                    "WantedItemId"
                )
                SELECT
                    @Id,
                    target."Id"
                FROM
                    target;
                """;
            sql.Parameters.Add(request);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) < 1)
            {
                throw new InvalidOperationException("The request target was not recorded.");
            }
        }

        // A target for a title that has none; one that exists stays as it is. Without the data asking for monitoring, a new target starts paused and the Owner unpauses it later.
        public static async Task<bool> EnsureWantedItemAsync(this LogicContext ctx, WantedTakeoverData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO "WantedItems" (
                    "WorkId",
                    "IsAudiobook",
                    "AcquisitionProfileId",
                    "LibraryRootId",
                    "IsPaused"
                )
                SELECT
                    work."Id",
                    @IsAudiobook,
                    profile."AcquisitionProfileId",
                    root."Id",
                    @IsPaused
                FROM
                    "Works" AS work
                    JOIN "WorkAcquisitionKinds" AS kind ON kind."WorkId" = work."Id"
                    LEFT JOIN "AcquisitionProfileMediaKinds" AS profile ON profile."AcquisitionProfileId" = @AcquisitionProfileId
                        AND profile."AcquisitionMediaKindId" = kind."AcquisitionMediaKindId"
                    LEFT JOIN "LibraryRoots" AS root ON root."Id" = @LibraryRootId
                        AND root."MediaTypeId" = work."MediaTypeId"
                WHERE
                    work."Id" = @WorkId
                ON CONFLICT ("WorkId", "GamePlatformId", "IsAudiobook") DO NOTHING;
                """;
            sql.Parameters.Add(data);
            return await ctx.ExecuteAsyncForAffectedRows(sql, ct) == 1;
        }

        // A target that is not searched now waits for the feed, as a Sonarr series added without its search; the sources without a feed first search it after a day.
        public static async Task DeferFirstWantedSearchAsync(this LogicContext ctx, long workId, CancellationToken ct, bool isAudiobook = false)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "WantedItems"
                SET
                    "NextSearchAt" = 'infinity',
                    "PeriodicSearchAt" = now() + interval '1 day'
                WHERE
                    "WorkId" = @Id
                    AND "IsAudiobook" = @IsAudiobook
                    AND "NextSearchAt" IS NULL;
                """;
            sql.Parameters.Add(new WantedKindData(workId, isAudiobook));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task<bool> UpdateWantedItemAsync(this LogicContext ctx, WantedItemUpdateData data, CancellationToken ct)
        {
            if (data.TagIds is not null) await ctx.RequireAcquisitionTagsAsync(new AcquisitionTagSetData(data.TagIds), ct);

            // Do not alter request decisions; a chosen profile and library fit the type and subtype.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "WantedItems" AS wanted
                SET
                    "IsPaused" = @IsPaused,
                    "IsPausedByWithdrawal" = wanted."IsPausedByWithdrawal" AND wanted."IsPaused" AND @IsPaused,
                    "NextSearchAt" = CASE WHEN wanted."IsPaused" AND NOT @IsPaused THEN NULL ELSE wanted."NextSearchAt" END,
                    "AcquisitionProfileId" = @AcquisitionProfileId,
                    "LibraryRootId" = @LibraryRootId,
                    "MonitorsNewUnits" = coalesce(@MonitorsNewUnits, wanted."MonitorsNewUnits"),
                    "UpdatedAt" = now(),
                    "Version" = wanted."Version" + 1
                FROM
                    "Works" AS work
                WHERE
                    wanted."Id" = @Id
                    AND wanted."Version" = @Version
                    AND work."Id" = wanted."WorkId"
                    AND (@AcquisitionProfileId::bigint IS NULL OR EXISTS (
                        SELECT
                            1
                        FROM
                            "AcquisitionProfileMediaKinds" AS profile
                            JOIN "WorkAcquisitionKinds" AS kind ON kind."AcquisitionMediaKindId" = profile."AcquisitionMediaKindId"
                        WHERE
                            profile."AcquisitionProfileId" = @AcquisitionProfileId
                            AND kind."WorkId" = work."Id"
                    ))
                    AND (@LibraryRootId::bigint IS NULL OR EXISTS (
                        SELECT
                            1
                        FROM
                            "LibraryRoots" AS root
                        WHERE
                            root."Id" = @LibraryRootId
                            AND root."MediaTypeId" = work."MediaTypeId"
                            AND (root."MediaSubtypeId" IS NULL OR root."MediaSubtypeId" = work."MediaSubtypeId")
                    ))
                RETURNING
                    OLD."IsPaused";
                """;
            sql.Parameters.Add(data);
            var previous = await ctx.ReadOptionalAsync<WantedItemPauseData>(sql, ct) ?? throw new DataValidationException(nameof(data.Version), "invalid_transition");
            var resumed = previous.IsPaused && !data.IsPaused;
            if (data.TagIds is null) return resumed;
            sql = new SqlStatement();
            sql.Statement =
                """
                WITH target AS MATERIALIZED (
                    SELECT work."Id" FROM "Works" AS work JOIN "WantedItems" AS wanted ON wanted."WorkId" = work."Id"
                    WHERE wanted."Id" = @Id FOR UPDATE OF work
                ), removed AS (
                    DELETE FROM "WorkTags" AS tagged USING target
                    WHERE tagged."WorkId" = target."Id" AND NOT (tagged."TagId" = ANY(@TagIds))
                        AND EXISTS (SELECT 1 FROM "Tags" AS named WHERE named."Id" = tagged."TagId" AND named."AutoKey" IS NULL)
                )
                INSERT INTO "WorkTags" ("WorkId", "TagId")
                SELECT target."Id", tag FROM target CROSS JOIN unnest(@TagIds::bigint[]) AS tag
                WHERE EXISTS (SELECT 1 FROM "Tags" AS named WHERE named."Id" = tag AND named."AutoKey" IS NULL)
                ON CONFLICT ("WorkId", "TagId") DO NOTHING;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            return resumed;
        }

        // Priority is search state, not an editorial change: the targets keep their version and their schedule.
        public static async Task SetWantedPriorityAsync(this LogicContext ctx, WantedPriorityData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "WantedItems" AS wanted
                SET
                    "WantedPriorityTypeId" = @WantedPriorityTypeId
                WHERE
                    wanted."Id" = ANY(@WantedItemIds);
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != data.WantedItemIds.Length)
            {
                throw new KeyNotFoundException("A wanted target does not exist.");
            }
        }

        // The chosen targets that are not paused are due now, the highest priority first when the search runs; no choice leaves the due ones as they are,
        // and no choice of targets but of media types makes every target of those types that is not paused due now.
        public static async Task StartWantedSearchAsync(this LogicContext ctx, WantedSearchStartData data, CancellationToken ct)
        {
            if (data.WantedItemIds.Length == 0)
            {
                if (data.MediaTypeIds.Length + data.MediaSubtypeIds.Length == 0)
                {
                    return;
                }

                var ofTypes = new SqlStatement();
                ofTypes.Statement =
                    """
                    UPDATE
                        "WantedItems" AS wanted
                    SET
                        "NextSearchAt" = NULL
                    FROM
                        "Works" AS work
                    WHERE
                        work."Id" = wanted."WorkId"
                        AND NOT wanted."IsPaused"
                        AND (work."MediaSubtypeId" IS NULL AND work."MediaTypeId" = ANY(@MediaTypeIds::smallint[])
                            OR work."MediaSubtypeId" = ANY(@MediaSubtypeIds::smallint[]));
                    """;
                ofTypes.Parameters.Add(data);
                await ctx.ExecuteAsyncForAffectedRows(ofTypes, ct);
                return;
            }

            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "WantedItems" AS wanted
                SET
                    "NextSearchAt" = CASE WHEN wanted."IsPaused" THEN wanted."NextSearchAt" ELSE NULL END
                WHERE
                    wanted."Id" = ANY(@WantedItemIds);
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != data.WantedItemIds.Length)
            {
                throw new KeyNotFoundException("A wanted target does not exist.");
            }
        }

        // A season sets all its episodes; units of other Works and other unit types are not touched.
        public static async Task SetUnitMonitoringAsync(this LogicContext ctx, WantedUnitMonitoringData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "WorkUnits" AS unit
                SET
                    "IsMonitored" = @IsMonitored
                FROM
                    "WantedItems" AS wanted
                WHERE
                    wanted."Id" = @WantedItemId
                    AND unit."WorkId" = wanted."WorkId"
                    AND (unit."Id" = @WorkUnitId AND unit."WorkUnitTypeId" IN (1, 2, 3) OR unit."ParentWorkUnitId" = @WorkUnitId AND unit."WorkUnitTypeId" = 2);
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) == 0)
            {
                throw new KeyNotFoundException("The unit is not part of this wanted Work.");
            }

            // Newly monitored units are searched in the next cycle, not after the old backoff; unmonitoring may leave nothing missing.
            if (!data.IsMonitored)
            {
                await ctx.CompleteRequestsAsync(new WantedItemParameters(data.WantedItemId), ct);
            }
            else
            {
                sql = new SqlStatement();
                sql.Statement =
                    """
                    UPDATE
                        "WantedItems" AS wanted
                    SET
                        "NextSearchAt" = NULL
                    WHERE
                        wanted."Id" = @WantedItemId;
                    """;
                sql.Parameters.Add(data);
                await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            }
        }
    }
}
