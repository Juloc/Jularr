using Jularr.Backend.Data.Logic.Worker;
using Jularr.Backend.Data.System.Worker.V1;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Worker
{
    // What is kept of the background jobs: the Owner's choices, how the last pass went, and the notice of a job that fails.
    internal static class WorkerJobLogic
    {
        public static async Task<IReadOnlyList<WorkerJobRowData>> ReadWorkerJobsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    job."Key",
                    job."IsPaused",
                    job."PausesWhileUsed" AS "PausesWhileUsedChoice",
                    job."LastStartedAt",
                    job."LastFinishedAt",
                    job."LastResultTypeId",
                    job."LastErrorKey",
                    job."NextRunAt",
                    job."LastErrorDetail",
                    job."RunRequestedAt"
                FROM
                    "WorkerJobs" AS job
                ORDER BY
                    job."Key";
                """;
            return await ctx.ReadSql.ReadListAsync<WorkerJobRowData>(sql, ct);
        }

        // The intervals the Owner chose; every worker reads them through the registry.
        public static Task<WorkerSettingsData> ReadWorkerSettingsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    settings."BackupIntervalHours",
                    settings."BackupKeep",
                    settings."BackupPath",
                    settings."ProviderSyncIntervalMinutes",
                    settings."WantedSearchIntervalMinutes"
                FROM
                    "InstanceSettings" AS settings
                WHERE
                    settings."Id" = 1;
                """;
            return ctx.ReadSql.ReadRequiredAsync<WorkerSettingsData>(sql, ct);
        }

        // A pass of a job: its outcome is kept, a failure leaves one notice until the job runs well again or a person dismisses it.
        public static async Task SaveWorkerJobRunAsync(this LogicContext ctx, WorkerJobRunData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "WorkerJobs" ("Key")
                VALUES
                    (@Key)
                ON CONFLICT ("Key") DO NOTHING;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // Only the first failure in a row makes a notice; one a person dismissed does not come back with every pass.
            sql = new SqlStatement();
            sql.Statement =
                """
                WITH previous AS (
                    SELECT
                        job."LastResultTypeId"
                    FROM
                        "WorkerJobs" AS job
                    WHERE
                        job."Key" = @Key
                ), saved AS (
                    UPDATE
                        "WorkerJobs" AS job
                    SET
                        "LastStartedAt" = coalesce(@StartedAt, job."LastStartedAt"),
                        "LastFinishedAt" = @FinishedAt,
                        "LastResultTypeId" = @ResultTypeId,
                        "LastErrorKey" = @ErrorKey,
                        "LastErrorDetail" = CASE WHEN @ErrorKey IS NOT NULL THEN @ErrorDetail END,
                        "NextRunAt" = @NextRunAt
                    WHERE
                        job."Key" = @Key
                    RETURNING
                        job."Key"
                ), noticed AS (
                    INSERT INTO
                        "Operations" ("OperationTypeId", "OperationStatusTypeId", "WorkerJobKey", "ErrorKey", "ErrorDetail", "StartedAt", "FinishedAt")
                    SELECT
                        4,
                        4,
                        saved."Key",
                        @ErrorKey,
                        @ErrorDetail,
                        @StartedAt,
                        @FinishedAt
                    FROM
                        saved,
                        previous
                    WHERE
                        @ResultTypeId = 2
                        AND (
                            previous."LastResultTypeId" IS DISTINCT FROM 2
                            OR EXISTS (
                                SELECT
                                    1
                                FROM
                                    "Operations" AS existing
                                WHERE
                                    existing."WorkerJobKey" = saved."Key"
                                    AND existing."OperationTypeId" = 4
                                    AND existing."DismissedAt" IS NULL
                            )
                        )
                    ON CONFLICT ("WorkerJobKey") WHERE "OperationTypeId" = 4 AND "DismissedAt" IS NULL DO UPDATE
                    SET
                        "ErrorKey" = EXCLUDED."ErrorKey",
                        "ErrorDetail" = EXCLUDED."ErrorDetail",
                        "FinishedAt" = EXCLUDED."FinishedAt"
                    RETURNING
                        "Id"
                )
                UPDATE
                    "Operations" AS notice
                SET
                    "DismissedAt" = now()
                FROM
                    saved
                WHERE
                    @ResultTypeId = 1
                    AND notice."WorkerJobKey" = saved."Key"
                    AND notice."OperationTypeId" = 4
                    AND notice."DismissedAt" IS NULL;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The Owner asks for a run: it waits in the database for the worker process. False for a paused job.
        public static async Task<bool> RequestWorkerJobRunAsync(this LogicContext ctx, string key, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "WorkerJobs" ("Key", "RunRequestedAt")
                VALUES
                    (@Key, now())
                ON CONFLICT ("Key") DO UPDATE
                SET
                    "RunRequestedAt" = EXCLUDED."RunRequestedAt"
                WHERE
                    NOT "WorkerJobs"."IsPaused";
                """;
            sql.Parameters.Add(new WorkerJobParametersV1(key));
            return await ctx.ExecuteAsyncForAffectedRows(sql, ct) == 1;
        }

        // Every job's choices, and the open run requests, which this clears so that each is handed out once. One older than ten minutes is only cleared.
        public static async Task<IReadOnlyList<WorkerJobTakeOverV1>> TakeOverWorkerJobsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH requested AS (
                    SELECT
                        job."Key",
                        job."RunRequestedAt"
                    FROM
                        "WorkerJobs" AS job
                    WHERE
                        job."RunRequestedAt" IS NOT NULL
                    FOR UPDATE
                ), claimed AS (
                    UPDATE
                        "WorkerJobs" AS job
                    SET
                        "RunRequestedAt" = NULL
                    FROM
                        requested
                    WHERE
                        job."Key" = requested."Key"
                    RETURNING
                        job."Key",
                        requested."RunRequestedAt"
                )
                SELECT
                    job."Key",
                    job."IsPaused",
                    job."PausesWhileUsed" AS "PausesWhileUsedChoice",
                    coalesce(claimed."RunRequestedAt" > now() - interval '10 minutes', FALSE) AS "IsRunRequested"
                FROM
                    "WorkerJobs" AS job
                    LEFT JOIN claimed ON claimed."Key" = job."Key";
                """;
            return await ctx.Sql.ReadListAsync<WorkerJobTakeOverV1>(sql, ct);
        }

        // The Owner pauses a job or sets whether it waits while Jularr is used; what is not given stays.
        public static async Task SaveWorkerJobChoiceAsync(this LogicContext ctx, WorkerJobChoiceData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "WorkerJobs" ("Key", "IsPaused", "PausesWhileUsed")
                VALUES
                    (@Key, coalesce(@IsPaused, FALSE), @PausesWhileUsedChoice)
                ON CONFLICT ("Key") DO UPDATE
                SET
                    "IsPaused" = coalesce(@IsPaused, "WorkerJobs"."IsPaused"),
                    "PausesWhileUsed" = coalesce(@PausesWhileUsedChoice, "WorkerJobs"."PausesWhileUsed");
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
