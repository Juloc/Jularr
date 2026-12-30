using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Acquisition;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Acquisition
{
    // The cleanup ledger is independent of finished Operations: pruning history cannot silently lose a remote deletion.
    internal sealed class DownloadCleanupTaskData : BaseData
    {
        public DownloadCleanupTaskData(long id, long acquisitionConnectionId, string externalId, string reason, int attemptCount, string? sourceFingerprint, long? operationId = null)
        {
            OperationId = operationId;
            Id = id;
            AcquisitionConnectionId = acquisitionConnectionId;
            ExternalId = externalId;
            Reason = reason;
            AttemptCount = attemptCount;
            SourceFingerprint = sourceFingerprint;
        }

        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.Id))]
        public long Id { get; }

        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.Id))]
        public long AcquisitionConnectionId { get; }

        [DataField(typeof(DownloadClientConsoleFields), nameof(DownloadClientConsoleFields.JobId))]
        public string ExternalId { get; }

        [DataField(typeof(DownloadClientConsoleFields), nameof(DownloadClientConsoleFields.Action))]
        public string Reason { get; }

        [DataField(typeof(DownloadClientConsoleFields), nameof(DownloadClientConsoleFields.Page))]
        public int AttemptCount { get; }

        [DataField(typeof(DownloadClientConsoleFields), nameof(DownloadClientConsoleFields.Fingerprint), false)]
        public string? SourceFingerprint { get; }

        // The download it was made for: Jularr's own downloaders name their job's folders by it.
        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.Id), false)]
        public long? OperationId { get; }
    }

    internal sealed class DownloadCleanupOperationData : BaseData
    {
        public DownloadCleanupOperationData(long operationId) => OperationId = operationId;
        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.Id))]
        public long OperationId { get; }
    }

    internal sealed class DownloadCleanupKeyData : BaseData
    {
        public DownloadCleanupKeyData(long acquisitionConnectionId, string externalId, long? operationId = null, string? reason = null, string? sourceFingerprint = null)
        {
            AcquisitionConnectionId = acquisitionConnectionId;
            ExternalId = externalId;
            OperationId = operationId;
            Reason = reason;
            SourceFingerprint = sourceFingerprint;
        }

        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.Id))]
        public long AcquisitionConnectionId { get; }

        [DataField(typeof(DownloadClientConsoleFields), nameof(DownloadClientConsoleFields.JobId))]
        public string ExternalId { get; }

        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.Id), false)]
        public long? OperationId { get; }

        [DataField(typeof(DownloadClientConsoleFields), nameof(DownloadClientConsoleFields.Action), false)]
        public string? Reason { get; }

        [DataField(typeof(DownloadClientConsoleFields), nameof(DownloadClientConsoleFields.Fingerprint), false)]
        public string? SourceFingerprint { get; }
    }

    internal sealed class DownloadCleanupAttemptData : BaseData
    {
        public DownloadCleanupAttemptData(long id, string? errorKey = null)
        {
            Id = id;
            ErrorKey = errorKey;
        }

        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.Id))]
        public long Id { get; }

        [DataField(typeof(DownloadClientConsoleFields), nameof(DownloadClientConsoleFields.Action), false)]
        public string? ErrorKey { get; }
    }

    internal sealed class DownloadCleanupClientData : BaseData
    {
        public DownloadCleanupClientData(long acquisitionConnectionId) => AcquisitionConnectionId = acquisitionConnectionId;
        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.Id))]
        public long AcquisitionConnectionId { get; }
    }

    internal sealed class DownloadCleanupStatusData : BaseData
    {
        public DownloadCleanupStatusData(string externalId, string reason, int attemptCount, DateTime retryAt, DateTime? completedAt, string? lastError)
        {
            ExternalId = externalId;
            Reason = reason;
            AttemptCount = attemptCount;
            RetryAt = retryAt;
            CompletedAt = completedAt;
            LastError = lastError;
        }

        [DataField(typeof(DownloadClientConsoleFields), nameof(DownloadClientConsoleFields.JobId))]
        public string ExternalId { get; }
        [DataField(typeof(DownloadClientConsoleFields), nameof(DownloadClientConsoleFields.Action))]
        public string Reason { get; }
        [DataField(typeof(DownloadClientConsoleFields), nameof(DownloadClientConsoleFields.Page))]
        public int AttemptCount { get; }
        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.RetryAt))]
        public DateTime RetryAt { get; }
        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.RetryAt), false)]
        public DateTime? CompletedAt { get; }
        [DataField(typeof(DownloadClientConsoleFields), nameof(DownloadClientConsoleFields.Status), false)]
        public string? LastError { get; }
    }

    internal static class DownloadCleanupLogic
    {
        public static Task<IReadOnlyList<DownloadCleanupStatusData>> ReadDownloadCleanupStatusesAsync(
            this LogicContext ctx, DownloadCleanupClientData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT "ExternalId", "Reason", "AttemptCount", "RetryAt", "CompletedAt", "LastError"
                FROM "DownloadClientCleanups"
                WHERE "AcquisitionConnectionId" = @AcquisitionConnectionId
                ORDER BY "Id" DESC
                LIMIT 100;
                """;
            sql.Parameters.Add(data);
            return ctx.ReadSql.ReadListAsync<DownloadCleanupStatusData>(sql, ct);
        }

        // Crash recovery: completion is committed before the caller can enqueue its remote cleanup.
        // The failures that are the release's own fault, as DownloadLogic.ReleaseFaultSql names them for the release.
        private const string ReleaseFaultKeysSql = "(operation.\"ErrorKey\" IN ('download_failed', 'download_not_a_file') OR operation.\"ErrorKey\" LIKE 'import\\_%' OR operation.\"ErrorKey\" LIKE 'usenet\\_%')";

        // SABnzbd and qBittorrent name each job; Jularr's own downloaders name every job alike, so their ledger rows are keyed by the download.
        private const string CleanupKeySql = "CASE WHEN connection.\"AcquisitionConnectionTypeId\" IN (6, 12) THEN 'operation-' || operation.\"Id\" ELSE operation.\"ExternalId\" END";

        // A retried download keeps its key: when it fails again, its finished row is due again.
        private const string RearmCleanupSql = "DO UPDATE SET \"CompletedAt\" = NULL, \"LeaseUntil\" = NULL, \"LastError\" = NULL, \"AttemptCount\" = 0, \"RetryAt\" = now() WHERE cleanup.\"CompletedAt\" IS NOT NULL AND cleanup.\"ExternalId\" LIKE 'operation-%'";

        // Rebuild missing ledger rows from finished Operations, but never touch attention/waiting imports.
        public static Task QueueMissedDownloadCleanupsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                INSERT INTO "DownloadClientCleanups" AS cleanup ("AcquisitionConnectionId", "ExternalId", "Reason", "OperationId")
                SELECT operation."AcquisitionConnectionId", {CleanupKeySql}, 'failed', operation."Id"
                FROM "Operations" AS operation
                JOIN "AcquisitionConnections" AS connection ON connection."Id" = operation."AcquisitionConnectionId"
                WHERE operation."OperationTypeId" = 2
                  AND operation."OperationStatusTypeId" = 4
                  AND operation."FinishedAt" >= (
                      SELECT version."AppliedAt" FROM "DatabaseSchemaVersions" AS version WHERE version."Version" = 5
                  )
                  AND (connection."AcquisitionConnectionTypeId" IN (2, 9) AND operation."ExternalId" IS NOT NULL OR connection."AcquisitionConnectionTypeId" IN (6, 12))
                  AND {ReleaseFaultKeysSql}
                  AND connection."RemovesFailed"
                  AND NOT EXISTS (
                    SELECT 1 FROM "DownloadClientCleanups" AS done
                    WHERE done."AcquisitionConnectionId" = operation."AcquisitionConnectionId"
                      AND done."ExternalId" = {CleanupKeySql}
                      -- A row finished before this failure belongs to an earlier try of the same download.
                      AND (connection."AcquisitionConnectionTypeId" NOT IN (6, 12) OR done."CompletedAt" IS NULL OR done."CompletedAt" >= operation."FinishedAt")
                  )
                ORDER BY operation."Id" DESC
                LIMIT 100
                ON CONFLICT ("AcquisitionConnectionId", "ExternalId") {RearmCleanupSql};
                """;
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // SABnzbd's job goes where its policy says; qBittorrent's torrent always, since an import moves its files and it could only report them missing.
        // A repeated callback is idempotent.
        public static Task QueueImportedCleanupAsync(this LogicContext ctx, DownloadCleanupKeyData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO "DownloadClientCleanups" ("AcquisitionConnectionId", "ExternalId", "Reason", "OperationId", "SourceFingerprint")
                SELECT connection."Id", @ExternalId, 'imported', @OperationId, @SourceFingerprint
                FROM "AcquisitionConnections" AS connection
                WHERE connection."Id" = @AcquisitionConnectionId
                  AND (connection."AcquisitionConnectionTypeId" = 2 AND connection."RemovesCompleted" OR connection."AcquisitionConnectionTypeId" = 9)
                  AND @SourceFingerprint IS NOT NULL
                ON CONFLICT ("AcquisitionConnectionId", "ExternalId") DO NOTHING;
                """;
            sql.Parameters.Add(data);
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Failure is already committed or recorded in the same batch. Never schedule deletion for a waiting import.
        public static Task QueueFailedCleanupAsync(this LogicContext ctx, DownloadCleanupOperationData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                INSERT INTO "DownloadClientCleanups" AS cleanup ("AcquisitionConnectionId", "ExternalId", "Reason", "OperationId")
                SELECT connection."Id", {CleanupKeySql}, 'failed', operation."Id"
                FROM "Operations" AS operation
                JOIN "AcquisitionConnections" AS connection ON connection."Id" = operation."AcquisitionConnectionId"
                WHERE operation."Id" = @OperationId
                  AND operation."OperationTypeId" = 2
                  AND operation."OperationStatusTypeId" = 4
                  -- A fault of the release goes like Sonarr's, with the job and its files: the client failed it, Jularr's Usenet could not repair or unpack it,
                  -- or the import found nothing of use in it (no video, only extras, another title). SABnzbd and qBittorrent by their job, Jularr's own downloaders by the operation.
                  AND {ReleaseFaultKeysSql}
                  AND (connection."AcquisitionConnectionTypeId" IN (2, 9) AND operation."ExternalId" IS NOT NULL OR connection."AcquisitionConnectionTypeId" IN (6, 12))
                  AND connection."RemovesFailed"
                ON CONFLICT ("AcquisitionConnectionId", "ExternalId") {RearmCleanupSql};
                """;
            sql.Parameters.Add(data);
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static Task<IReadOnlyList<DownloadCleanupTaskData>> ReadDueDownloadCleanupsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT "Id", "AcquisitionConnectionId", "ExternalId", "Reason", "AttemptCount", "SourceFingerprint", "OperationId"
                FROM "DownloadClientCleanups"
                WHERE "CompletedAt" IS NULL
                  AND "RetryAt" <= now()
                  AND ("LeaseUntil" IS NULL OR "LeaseUntil" < now())
                ORDER BY "RetryAt", "Id"
                LIMIT 12;
                """;
            return ctx.ReadSql.ReadListAsync<DownloadCleanupTaskData>(sql, ct);
        }

        public static Task<bool> ClaimDownloadCleanupAsync(this LogicContext ctx, DownloadCleanupAttemptData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE "DownloadClientCleanups"
                SET "LeaseUntil" = now() + interval '2 minutes', "AttemptCount" = "AttemptCount" + 1
                WHERE "Id" = @Id AND "CompletedAt" IS NULL
                  AND "RetryAt" <= now() AND ("LeaseUntil" IS NULL OR "LeaseUntil" < now())
                  -- Jularr's own downloaders clear by the download: not while it runs again.
                  AND NOT EXISTS (
                    SELECT 1 FROM "Operations" AS operation
                    JOIN "AcquisitionConnections" AS connection ON connection."Id" = operation."AcquisitionConnectionId"
                    WHERE operation."Id" = "DownloadClientCleanups"."OperationId"
                      AND operation."OperationStatusTypeId" IN (1, 2)
                      AND connection."AcquisitionConnectionTypeId" IN (6, 12)
                  );
                """;
            sql.Parameters.Add(data);
            return ClaimedAsync(ctx, sql, ct);
        }

        private static async Task<bool> ClaimedAsync(LogicContext ctx, SqlStatement sql, CancellationToken ct) =>
            await ctx.ExecuteAsyncForAffectedRows(sql, ct) == 1;

        public static Task MarkDownloadCleanupDoneAsync(this LogicContext ctx, DownloadCleanupAttemptData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE "DownloadClientCleanups"
                SET "CompletedAt" = now(), "LeaseUntil" = NULL, "LastError" = NULL
                WHERE "Id" = @Id AND "CompletedAt" IS NULL;
                """;
            sql.Parameters.Add(data);
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static Task RetryDownloadCleanupAsync(this LogicContext ctx, DownloadCleanupAttemptData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE "DownloadClientCleanups"
                SET "LastError" = @ErrorKey,
                    "LeaseUntil" = NULL,
                    "RetryAt" = now() + least(interval '1 minute' * power(2, least("AttemptCount", 8)), interval '4 hours')
                WHERE "Id" = @Id AND "CompletedAt" IS NULL;
                """;
            sql.Parameters.Add(data);
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
