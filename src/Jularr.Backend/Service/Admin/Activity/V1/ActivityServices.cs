using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Admin.Network.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Network;
using Jularr.Backend.Data.Logic.Operation;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Network;
using Jularr.Backend.Logic.Operation;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Logic.Qbittorrent;

namespace Jularr.Backend.Service.Admin.Activity.V1
{
    [ServiceEndpoint("GET", "/api/v1/admin/activity")]
    public sealed class ReadActivityV1 : AdminService<ReadActivityParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<ActivityItemV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadActivityParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(ReadActivityParametersV1 parameters, Type resultType) => new("media.read");
        protected override PageRequest GetPageRequest(ReadActivityParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        // One sort key of a downloads list: its SQL for a row of alias {0}, its direction, and where its NULLs stand.
        private readonly record struct SortKey(string Sql, bool Descending, bool NullsFirst = false);

        private static readonly SortKey[] QueueKeys =
        [
            new("(a.\"DownloadStateTypeId\" IN (2, 10) OR a.\"ProgressPercent\" > 0 OR a.\"RemainingBytes\" < a.\"SizeBytes\")", true),
            new("a.\"DownloadPriorityTypeId\"", true),
            new("a.\"QueuePosition\"", false),
            new("a.\"Id\"", false),
        ];

        private static readonly SortKey[] HistoryKeys =
        [
            new("(a.\"OperationStatusTypeId\" IN (1, 2) AND a.\"DownloadStateTypeId\" IN (4, 6, 7, 8, 9) AND a.\"AttentionKey\" IS NULL)", true, true),
            new("CASE WHEN a.\"OperationStatusTypeId\" = 4 THEN a.\"FinishedAt\" ELSE coalesce(a.\"DownloadCompletedAt\", a.\"FinishedAt\") END", true),
            new("a.\"CreatedAt\"", true),
            new("a.\"Id\"", true),
        ];

        // The keyset cursor (LIST-01): the sort keys of the row the person saw last (read by its id) and "the row comes after it" as a chain of comparisons in the list's own order. The keys are those of the ORDER BY below.
        private static (string Join, string Where) Cursor(bool history)
        {
            var keys = history ? HistoryKeys : QueueKeys;
            string Of(SortKey key, string alias) => key.Sql.Replace("a.", alias + ".", StringComparison.Ordinal);
            var cursorKeys = string.Join(", ", keys.Select((key, index) => Of(key, "c") + " AS k" + index));
            var join = $"LEFT JOIN LATERAL (SELECT {cursorKeys} FROM \"Operations\" AS c WHERE c.\"Id\" = @AfterId::bigint) AS keyset ON TRUE";
            var after = "";
            for (var index = keys.Length - 1; index >= 0; index--)
            {
                var (row, mark) = (Of(keys[index], "operation"), "keyset.k" + index);
                var compare = keys[index].Descending ? row + " < " + mark : row + " > " + mark;
                var later = keys[index].NullsFirst ? $"({row} IS NOT NULL AND ({mark} IS NULL OR {compare}))" : $"({mark} IS NOT NULL AND ({row} IS NULL OR {compare}))";
                after = after.Length == 0 ? later : $"({later} OR {row} IS NOT DISTINCT FROM {mark} AND {after})";
            }

            return (join, $"AND (@AfterId::bigint IS NULL OR keyset.k{keys.Length - 1} IS NOT NULL AND {after})");
        }

        protected override async Task<IServiceOutput> OnRead()
        {
            // Everything in the queue, one state of it, or what has finished; what needs a person comes first.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    operation."Id",
                    operation."OperationTypeId",
                    operation."OperationStatusTypeId",
                    coalesce(release."Title", root."Name", CASE WHEN operation."OperationTypeId" = 7 THEN 'Media import' END, operation."WorkerJobKey", '') AS "Title",
                    work."Id" AS "WorkId",
                    work."CanonicalTitle" AS "WorkTitle",
                    coalesce((SELECT fact."Value" FROM "WorkMetadataFacts" AS fact WHERE fact."WorkId" = work."Id" AND fact."FactKey" = 'Poster' ORDER BY fact."IsManual" DESC LIMIT 1), work."ImageUrl") AS "PosterUrl",
                    work."ReleaseYear"::integer AS "ReleaseYear",
                    operation."ProgressPercent"::integer AS "ProgressPercent",
                    coalesce(operation."AttentionKey", operation."ErrorKey", operation."HintKey") AS "ReasonKey",
                    operation."CreatedAt",
                    operation."FinishedAt",
                    operation."DownloadCompletedAt",
                    operation."DownloadWaitUntil",
                    connection."Name" AS "ConnectionName",
                    indexer."Name" AS "IndexerName",
                    operation."SizeBytes",
                    operation."RemainingBytes",
                    operation."EtaSeconds",
                    CASE WHEN operation."DownloadStateTypeId" = 2 AND operation."EtaSeconds" > 0 THEN operation."RemainingBytes" / operation."EtaSeconds" END AS "BytesPerSecond",
                    operation."DownloadStateTypeId",
                    operation."AttentionUrl" AS "ManualUrl",
                    operation."OperationTypeId" = 2 AND operation."OperationStatusTypeId" = 2 AND operation."AttentionKey" IS NULL
                        AND coalesce(connection."AcquisitionConnectionTypeId" IN (2, 3, 4, 5, 6, 9, 11, 12), FALSE) AS "CanPause",
                    coalesce(connection."AcquisitionConnectionTypeId" = 9 AND operation."OperationStatusTypeId" IN (1, 2)
                        OR connection."AcquisitionConnectionTypeId" = 2 AND operation."OperationTypeId" = 2
                            AND operation."ExternalId" IS NOT NULL, FALSE) AS "CanBrowseFiles",
                    CASE WHEN connection."AcquisitionConnectionTypeId" = 2 THEN connection."Id" END AS "SabnzbdConnectionId",
                    operation."OperationTypeId" = 2 AND operation."OperationStatusTypeId" IN (1, 2) AND operation."AttentionKey" IS NOT NULL
                        AND operation."AttentionUrl" IS NULL AS "CanRetryImport",
                    operation."OperationStatusTypeId" IN (1, 2) AND operation."AttentionKey" IS NOT NULL AS "IsWaiting",
                    operation."OperationTypeId" = 2 AND operation."OperationStatusTypeId" IN (1, 2) AND operation."AttentionProposal" -> 'Source' IS NOT NULL
                        AND coalesce(work."MediaTypeId" IN (1, 2, 3), FALSE) AS "CanImportManually",
                    connection."Id" AS "AcquisitionConnectionId",
                    coalesce(connection."UseVpn", FALSE) AS "UseVpn",
                    CASE
                        WHEN connection."AcquisitionConnectionTypeId" = 6 THEN 1
                        WHEN connection."AcquisitionConnectionTypeId" = 2 THEN 2
                        WHEN connection."AcquisitionConnectionTypeId" = 9 THEN 3
                        WHEN connection."AcquisitionConnectionTypeId" = 12 THEN 4
                        WHEN connection."AcquisitionConnectionTypeId" IN (3, 4, 5, 11) THEN 5
                    END::smallint AS "DownloadClientKindId",
                    work."MediaTypeId",
                    operation."OperationStatusTypeId" = 4 AND operation."DismissedAt" IS NULL AS "CanRetry",
                    operation."DownloadPriorityTypeId",
                    CASE WHEN operation."AttentionKey" IN ('import_unmatched_files', 'import_nothing_placeable') THEN ARRAY(
                        SELECT
                            proposed."File" ->> 'Path'
                        FROM
                            jsonb_array_elements(operation."AttentionProposal" -> 'Files') WITH ORDINALITY AS proposed ("File", "Position")
                        ORDER BY
                            proposed."Position"
                    ) END AS "UnmatchedFiles",
                    CASE WHEN operation."AttentionKey" IN ('import_unmatched_files', 'import_nothing_placeable') THEN ARRAY(
                        SELECT
                            coalesce(proposed."File" ->> 'Reason', 'unknown')
                        FROM
                            jsonb_array_elements(operation."AttentionProposal" -> 'Files') WITH ORDINALITY AS proposed ("File", "Position")
                        ORDER BY
                            proposed."Position"
                    ) END AS "UnmatchedFileReasons",
                    release."QualityKey",
                    release."ParentUnitNumber"::integer AS "ParentUnitNumber",
                    release."UnitStart"::integer AS "UnitStart",
                    release."UnitEnd"::integer AS "UnitEnd",
                    CASE WHEN release."UnitStart" = release."UnitEnd" THEN (
                        SELECT
                            unit."Title"
                        FROM
                            "WorkUnits" AS unit
                            LEFT JOIN "WorkUnits" AS season ON season."Id" = unit."ParentWorkUnitId"
                        WHERE
                            unit."WorkId" = work."Id"
                            AND unit."WorkUnitTypeId" IN (2, 3)
                            AND unit."Number" = release."UnitStart"
                            AND (unit."WorkUnitTypeId" = 3 OR season."Number" IS NOT DISTINCT FROM release."ParentUnitNumber")
                        LIMIT 1
                    ) END AS "UnitTitle",
                    CASE WHEN operation."OperationStatusTypeId" IN (1, 2) AND release."ProtectedDownloadUrl" IS NOT NULL THEN operation."DownloadWaitUntil" END AS "WaitUntil"
                FROM
                    "Operations" AS operation
                    LEFT JOIN "LibraryRoots" AS root ON root."Id" = operation."LibraryRootId"
                    LEFT JOIN "AcquisitionReleases" AS release ON release."Id" = operation."AcquisitionReleaseId"
                    LEFT JOIN "AcquisitionConnections" AS connection ON connection."Id" = operation."AcquisitionConnectionId"
                    LEFT JOIN "AcquisitionConnections" AS indexer ON indexer."Id" = release."AcquisitionConnectionId"
                    JOIN "OperationQueueStates" AS state ON state."OperationId" = operation."Id"
                    LEFT JOIN "WantedItems" AS wanted ON wanted."Id" = release."WantedItemId"
                    LEFT JOIN "Works" AS work ON work."Id" = wanted."WorkId"
                    /*CURSOR_JOIN*/
                WHERE
                    (
                        @QueueOnly
                        OR NOT @DownloadsOnly AND (
                            @ActivityFilterTypeId = 1 AND state."ActivityFilterTypeId" <> 3
                            OR state."ActivityFilterTypeId" = @ActivityFilterTypeId
                        )
                        -- A downloader's history starts at post-processing, independently of its library import.
                        OR @DownloadsOnly AND operation."OperationTypeId" = 2 AND (
                            -- every open download whatever it does now (the Downloads page's cards), by phase: 1 loading, 2 processing, 3 waiting or paused, 4 needs a person
                            @OpenPhase::integer IS NOT NULL AND operation."OperationStatusTypeId" IN (1, 2) AND (
                                @OpenPhase = 0
                                OR @OpenPhase = 1 AND operation."AttentionKey" IS NULL AND operation."DownloadStateTypeId" = 2
                                OR @OpenPhase = 2 AND operation."AttentionKey" IS NULL AND operation."DownloadStateTypeId" IN (4, 5, 6, 7, 8, 9)
                                OR @OpenPhase = 3 AND operation."AttentionKey" IS NULL AND coalesce(operation."DownloadStateTypeId", 1) IN (1, 3, 10)
                                OR @OpenPhase = 4 AND operation."AttentionKey" IS NOT NULL
                            )
                            OR @OpenPhase::integer IS NULL AND (
                            @ActivityFilterTypeId = 3 AND (operation."OperationStatusTypeId" IN (3, 4) OR operation."DownloadStateTypeId" IN (4, 5, 6, 7, 8, 9))
                            OR @ActivityFilterTypeId <> 3 AND operation."OperationStatusTypeId" IN (1, 2)
                                AND coalesce(operation."DownloadStateTypeId", 1) NOT IN (4, 5, 6, 7, 8, 9))
                        )
                    )
                    -- The Files view includes all supported external download clients.
                    AND (NOT @TorrentOnly OR connection."AcquisitionConnectionTypeId" IN (2, 9))
                    AND (NOT @FailedOnly OR operation."OperationStatusTypeId" = 4)
                    -- A search over the whole list: the title of the release or of the work, as a plain phrase.
                    AND (@Search::text IS NULL OR coalesce(work."CanonicalTitle", '') ILIKE '%' || @Search || '%' OR coalesce(release."Title", '') ILIKE '%' || @Search || '%')
                    -- The history by state: failed, still being imported, done (the three do not overlap).
                    AND (
                        @HistoryStatus::integer IS NULL
                        OR @HistoryStatus = 1 AND operation."OperationStatusTypeId" = 4
                        OR @HistoryStatus = 2 AND operation."OperationStatusTypeId" IN (1, 2) AND coalesce(operation."DownloadStateTypeId", 0) <> 5
                        OR @HistoryStatus = 3 AND operation."OperationStatusTypeId" <> 4 AND (operation."OperationStatusTypeId" = 3 OR operation."DownloadStateTypeId" = 5)
                    )
                    AND (@AfterId::bigint IS NULL OR @AfterId::bigint > 0)
                    /*CURSOR_WHERE*/
                    AND (NOT @TasksOnly OR operation."OperationTypeId" <> 2)
                    -- The Queue: what is still open, a grab its indexer limited among it (it waits for the indexer's pause).
                    AND (NOT @QueueOnly OR operation."OperationTypeId" = 2 AND operation."OperationStatusTypeId" IN (1, 2))
                    -- Why it stands there: a grab its indexer limited, files of a quality the profile does not allow, files for a person to assign, a check at the source,
                    -- anything else a person decides, or a running download.
                    AND (
                        @QueueReasonTypeId::smallint IS NULL
                        OR @QueueReasonTypeId = 6 AND release."ProtectedDownloadUrl" IS NOT NULL AND operation."DownloadWaitUntil" IS NOT NULL
                        OR @QueueReasonTypeId = 1 AND operation."AttentionKey" IS NULL AND NOT (release."ProtectedDownloadUrl" IS NOT NULL AND operation."DownloadWaitUntil" IS NOT NULL)
                        OR @QueueReasonTypeId = 2 AND operation."AttentionKey" = 'import_quality_not_allowed'
                        OR @QueueReasonTypeId = 3 AND operation."AttentionKey" <> 'import_quality_not_allowed' AND operation."AttentionUrl" IS NULL AND operation."AttentionProposal" IS NOT NULL
                        OR @QueueReasonTypeId = 4 AND operation."AttentionKey" IS NOT NULL AND operation."AttentionUrl" IS NOT NULL
                        OR @QueueReasonTypeId = 5 AND operation."AttentionKey" <> 'import_quality_not_allowed' AND operation."AttentionUrl" IS NULL AND operation."AttentionProposal" IS NULL
                    )
                    AND (@AcquisitionConnectionId::bigint IS NULL OR connection."Id" = @AcquisitionConnectionId)
                    AND (@MediaTypeId::smallint IS NULL OR work."MediaTypeId" = @MediaTypeId)
                    AND (@DownloadPriorityTypeId::smallint IS NULL OR operation."DownloadPriorityTypeId" = @DownloadPriorityTypeId)
                    AND (cardinality(@MediaTypeIds::smallint[]) + cardinality(@MediaSubtypeIds::smallint[]) = 0
                        OR work."MediaSubtypeId" IS NULL AND work."MediaTypeId" = ANY(@MediaTypeIds::smallint[])
                        OR work."MediaSubtypeId" = ANY(@MediaSubtypeIds::smallint[]))
                    AND (
                        @DownloadClientKindId::smallint IS NULL
                        OR @DownloadClientKindId = 1 AND connection."AcquisitionConnectionTypeId" = 6
                        OR @DownloadClientKindId = 2 AND connection."AcquisitionConnectionTypeId" = 2
                        OR @DownloadClientKindId = 3 AND connection."AcquisitionConnectionTypeId" = 9
                        OR @DownloadClientKindId = 4 AND connection."AcquisitionConnectionTypeId" = 12
                        OR @DownloadClientKindId = 5 AND connection."AcquisitionConnectionTypeId" IN (3, 4, 5, 11)
                    )
                ORDER BY
                    -- Started downloads before untouched ones; within each group retain the client's priority and order.
                    -- Elsewhere what needs a person comes first, then what runs, each newest first.
                    CASE WHEN @DownloadsOnly AND @ActivityFilterTypeId <> 3 THEN
                        operation."DownloadStateTypeId" IN (2, 10) OR operation."ProgressPercent" > 0 OR operation."RemainingBytes" < operation."SizeBytes" END DESC NULLS LAST,
                    CASE WHEN @DownloadsOnly AND @ActivityFilterTypeId <> 3 THEN operation."DownloadPriorityTypeId" END DESC,
                    CASE WHEN @DownloadsOnly AND @ActivityFilterTypeId <> 3 THEN operation."QueuePosition" END NULLS LAST,
                    CASE WHEN @DownloadsOnly AND @ActivityFilterTypeId <> 3 THEN operation."Id" END,
                    NOT @DownloadsOnly AND @ActivityFilterTypeId <> 3 AND state."ActivityFilterTypeId" IN (4, 6) DESC,
                    CASE WHEN @DownloadsOnly AND @ActivityFilterTypeId = 3 THEN operation."OperationStatusTypeId" IN (1, 2)
                        AND operation."DownloadStateTypeId" IN (4, 6, 7, 8, 9) AND operation."AttentionKey" IS NULL END DESC,
                    CASE WHEN @DownloadsOnly AND @ActivityFilterTypeId = 3 THEN
                        CASE WHEN operation."OperationStatusTypeId" = 4 THEN operation."FinishedAt" ELSE coalesce(operation."DownloadCompletedAt", operation."FinishedAt") END END DESC NULLS LAST,
                    operation."CreatedAt" DESC,
                    operation."Id" DESC
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Parameters.Add(new ActivityFilterData(Parameters.ActivityFilterTypeId, Parameters.TorrentOnly, Parameters.DownloadsOnly, Parameters.FailedOnly, Parameters.DownloadClientKindId,
                Parameters.AcquisitionConnectionId, Parameters.MediaTypeId, Parameters.DownloadPriorityTypeId, Parameters.MediaTypeIds, Parameters.MediaSubtypeIds, Parameters.TasksOnly, Parameters.QueueOnly,
                Parameters.QueueReasonTypeId, Parameters.Search, Parameters.AfterId, Parameters.HistoryStatus, Parameters.OpenPhase));
            // The cursor only belongs to the downloads lists; elsewhere the markers are empty.
            var cursor = Parameters is { DownloadsOnly: true, AfterId: not null } ? Cursor(Parameters.ActivityFilterTypeId == Jularr.Backend.Data.Enums.Operation.ActivityFilterType.History) : (Join: "", Where: "");
            sql.Statement = sql.Statement.Replace("/*CURSOR_JOIN*/", cursor.Join, StringComparison.Ordinal).Replace("/*CURSOR_WHERE*/", cursor.Where, StringComparison.Ordinal);
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<ActivityItemV1>(sql, CancellationToken);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/admin/activity/blocked")]
    public sealed class ReadBlockedReleasesV1 : AdminService<ReadBlockedReleasesParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<BlockedReleaseV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadBlockedReleasesParametersV1 parameters) => ModuleRequirement.All("Requests");
        protected override ServicePermission GetPermission(ReadBlockedReleasesParametersV1 parameters, Type resultType) => new("wanted.read");
        protected override PageRequest GetPageRequest(ReadBlockedReleasesParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            // Blocked by hand or by a fault that blocks like it (as the target's own release list counts them), the latest first.
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    release."Id",
                    release."WantedItemId",
                    work."Id" AS "WorkId",
                    work."CanonicalTitle" AS "WorkTitle",
                    work."MediaTypeId",
                    release."Title",
                    connection."Name" AS "ConnectionName",
                    release."QualityKey",
                    release."ReasonKey",
                    release."UpdatedAt" AS "BlockedAt"
                FROM
                    "AcquisitionReleases" AS release
                    JOIN "WantedItems" AS wanted ON wanted."Id" = release."WantedItemId"
                    LEFT JOIN "Works" AS work ON work."Id" = wanted."WorkId"
                    LEFT JOIN "AcquisitionConnections" AS connection ON connection."Id" = release."AcquisitionConnectionId"
                WHERE
                    (release."AcquisitionReleaseStatusTypeId" = 4 OR release."AcquisitionReleaseStatusTypeId" = 3 AND {DownloadLogic.ReleaseFaultSql})
                    AND (cardinality(@MediaTypeIds::smallint[]) + cardinality(@MediaSubtypeIds::smallint[]) = 0
                        OR work."MediaSubtypeId" IS NULL AND work."MediaTypeId" = ANY(@MediaTypeIds::smallint[])
                        OR work."MediaSubtypeId" = ANY(@MediaSubtypeIds::smallint[]))
                ORDER BY
                    release."UpdatedAt" DESC,
                    release."Id" DESC
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Parameters.Add(new BlockedReleaseFilterData(Parameters.MediaTypeIds, Parameters.MediaSubtypeIds));
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<BlockedReleaseV1>(sql, CancellationToken);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/admin/activity/summary")]
    public sealed class ReadActivitySummaryV1 : AdminService<ReadActivitySummaryParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<ActivitySummaryV1>()];
        protected override ModuleRequirement GetInstanceModules(ReadActivitySummaryParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(ReadActivitySummaryParametersV1 parameters, Type resultType) => new("media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // The numbers of the queue's tiles, which holds downloads only; the pace is what the downloading jobs still have left over the time they still need.
            // Jularr's own tasks add one number: those that need a person.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    count(*) FILTER (WHERE download AND state."ActivityFilterTypeId" = 2)::integer AS "ActiveCount",
                    coalesce(sum(operation."RemainingBytes" / operation."EtaSeconds") FILTER (WHERE download AND operation."DownloadStateTypeId" = 2 AND operation."EtaSeconds" > 0 AND state."ActivityFilterTypeId" <> 3), 0)::bigint AS "BytesPerSecond",
                    count(*) FILTER (WHERE download AND state."ActivityFilterTypeId" IN (4, 5))::integer AS "ImportCount",
                    count(*) FILTER (WHERE download AND state."ActivityFilterTypeId" = 6)::integer AS "ErrorCount",
                    count(*) FILTER (WHERE download AND state."ActivityFilterTypeId" <> 3)::integer AS "AllCount",
                    count(*) FILTER (WHERE download AND state."ActivityFilterTypeId" = 4)::integer AS "WaitingCount",
                    count(*) FILTER (WHERE download AND state."ActivityFilterTypeId" = 5)::integer AS "UnpackingCount",
                    count(*) FILTER (WHERE download AND state."ActivityFilterTypeId" = 3)::integer AS "HistoryCount",
                    count(*) FILTER (WHERE NOT download AND state."ActivityFilterTypeId" IN (4, 6))::integer AS "TaskHelpCount"
                FROM
                    "OperationQueueStates" AS state
                    JOIN "Operations" AS operation ON operation."Id" = state."OperationId"
                    CROSS JOIN LATERAL (SELECT operation."OperationTypeId" = 2 AS download) AS kind;
                """;
            return await Context.ReadSql.ReadRequiredAsync<ActivitySummaryV1>(sql, CancellationToken);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/admin/activity/clients")]
    public sealed class ReadDownloadClientsV1 : AdminService<ReadDownloadClientsParametersV1>
    {
        private readonly DownloadSpeeds _speeds;
        private readonly VpnTunnels _tunnels;
        private readonly QbittorrentClient _qbittorrent;
        private readonly QbittorrentExitChecks _exits;

        internal ReadDownloadClientsV1(DownloadSpeeds speeds, VpnTunnels tunnels, QbittorrentClient qbittorrent, QbittorrentExitChecks exits)
        {
            _speeds = speeds;
            _tunnels = tunnels;
            _qbittorrent = qbittorrent;
            _exits = exits;
        }

        // The name of a client's speed line (and of its live figures): its kind, and the connection of SABnzbd and qBittorrent.
        public static string Key(DownloadClientKind kind, long? connectionId) => connectionId is { } id ? kind + "-" + id.ToString(global::System.Globalization.CultureInfo.InvariantCulture) : kind.ToString();

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<DownloadClientV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadDownloadClientsParametersV1 parameters) => ModuleRequirement.All("Acquisition");
        protected override ServicePermission GetPermission(ReadDownloadClientsParametersV1 parameters, Type resultType) => new("media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // Every switched-on client in the order of the Downloads page's tabs, with what its open downloads add up to.
            var sql = new SqlStatement();
            sql.Statement = DownloadClientSql.ClientCte +
                """
                SELECT
                    client."DownloadClientKindId",
                    client."ClientConnectionId" AS "AcquisitionConnectionId",
                    min(client."Id") AS "SettingsConnectionId",
                    min(client."Name") AS "Name",
                    count(operation."Id") FILTER (WHERE operation."OperationStatusTypeId" IN (1, 2)
                        AND coalesce(operation."DownloadStateTypeId", 1) NOT IN (4, 5, 6, 7, 8, 9))::integer AS "QueueCount",
                    count(operation."Id") FILTER (WHERE operation."OperationStatusTypeId" IN (1, 2) AND operation."AttentionKey" IS NULL
                        AND operation."DownloadStateTypeId" = 2)::integer AS "ActiveCount",
                    count(operation."Id") FILTER (WHERE operation."OperationStatusTypeId" IN (1, 2) AND operation."AttentionKey" IS NULL
                        AND operation."DownloadStateTypeId" IN (4, 6, 7, 8, 9))::integer AS "PostProcessingCount",
                    count(operation."Id") FILTER (WHERE operation."OperationStatusTypeId" IN (1, 2) AND operation."AttentionKey" IS NULL
                        AND operation."DownloadStateTypeId" = 3)::integer AS "PausedCount",
                    count(operation."Id") FILTER (WHERE operation."OperationStatusTypeId" = 4 OR operation."AttentionKey" IS NOT NULL)::integer AS "WarningCount",
                    coalesce(sum(operation."RemainingBytes" / operation."EtaSeconds") FILTER (WHERE operation."OperationStatusTypeId" IN (1, 2)
                        AND operation."DownloadStateTypeId" = 2 AND operation."EtaSeconds" > 0), 0)::bigint AS "BytesPerSecond",
                    coalesce(sum(operation."RemainingBytes") FILTER (WHERE operation."OperationStatusTypeId" IN (1, 2)
                        AND coalesce(operation."DownloadStateTypeId", 1) NOT IN (4, 5, 6, 7, 8, 9)), 0)::bigint AS "RemainingBytes",
                    '{}'::bigint[] AS "SpeedSamples"
                FROM
                    client
                    LEFT JOIN "Operations" AS operation ON operation."AcquisitionConnectionId" = client."Id"
                        AND operation."OperationTypeId" = 2
                        AND (operation."OperationStatusTypeId" IN (1, 2) OR operation."OperationStatusTypeId" = 4 AND operation."DismissedAt" IS NULL)
                GROUP BY
                    client."DownloadClientKindId",
                    client."ClientConnectionId"
                ORDER BY
                    client."DownloadClientKindId",
                    min(client."Name"),
                    client."ClientConnectionId";
                """;
            var clients = await Context.ReadSql.ReadListAsync<DownloadClientV1>(sql, CancellationToken);

            // The Usenet client and the direct sources follow the choice of their servers and sources: all on the VPN, none, or Mixed.
            var sourceChoices = await Context.ReadSourceVpnAsync(CancellationToken);
            NetworkPathType PathFor(DownloadClientV1 client) => client.DownloadClientKindId switch
            {
                DownloadClientKind.Usenet => DownloadClientNetworkPaths.PathOf(client.DownloadClientKindId, [.. sourceChoices.Where(choice => choice.AcquisitionConnectionTypeId == AcquisitionConnectionType.Usenet).Select(choice => choice.UseVpn)]),
                DownloadClientKind.Direct => DownloadClientNetworkPaths.PathOf(client.DownloadClientKindId, [.. sourceChoices.Where(choice => DownloadClientKinds.Of(choice.AcquisitionConnectionTypeId) == DownloadClientKind.Direct).Select(choice => choice.UseVpn)]),
                var kind => DownloadClientNetworkPaths.PathOf(kind)
            };
            var paths = clients.Select(PathFor).ToArray();

            // The profile ids (never names, addresses or keys) are read only when a client goes through the VPN (wholly or in part) and the VPN module is on.
            (VpnTunnelPhase Phase, string? ExitCountryCode)? tunnel = null;
            if (paths.Any(path => path is NetworkPathType.Vpn or NetworkPathType.Mixed))
            {
                var vpnSql = new SqlStatement();
                vpnSql.Statement =
                    """
                    SELECT
                        profile."Id"
                    FROM
                        "VpnProfiles" AS profile
                    WHERE
                        EXISTS (SELECT 1 FROM "InstanceModules" AS module WHERE module."Key" = 'Vpn' AND module."IsEnabled")
                    ORDER BY
                        profile."Id"
                    LIMIT 100;
                    """;
                var ids = (await Context.ReadSql.ReadListAsync<VpnProfileIdData>(vpnSql, CancellationToken)).Select(profile => profile.Id).ToArray();
                tunnel = DownloadClientNetworkPaths.TunnelOf(ids, _tunnels.Read, _tunnels.Health());
            }

            // Each qBittorrent connection is checked at most once a minute: the ones without a fresh answer are read now, and qBittorrent is asked after the read gives its connection back.
            var exits = new Dictionary<long, ExternalExitCheck>();
            var stale = new List<(long Id, AcquisitionConnectionData Connection)>();
            foreach (var id in clients.Where(client => client.DownloadClientKindId == DownloadClientKind.Qbittorrent && client.AcquisitionConnectionId is not null).Select(client => client.AcquisitionConnectionId!.Value))
            {
                if (_exits.Known(id) is { } known) exits[id] = known;
                else stale.Add((id, await Context.ReadAcquisitionConnectionAsync(id, CancellationToken)));
            }

            if (stale.Count > 0)
            {
                await Context.EndReadAsync(CancellationToken);
                foreach (var (id, connection) in stale) exits[id] = await _exits.CheckAsync(_qbittorrent, id, connection, CancellationToken);
            }

            // Every read adds each client's speed to its short line in the page's header.
            return new BaseDataList<DownloadClientV1>([.. clients.Select((client, index) =>
            {
                var path = paths[index];
                var onVpn = path is NetworkPathType.Vpn or NetworkPathType.Mixed;
                var withPath = client.WithNetworkPath(path, onVpn ? tunnel?.Phase : null, onVpn ? tunnel?.ExitCountryCode : null);
                if (client.AcquisitionConnectionId is { } connectionId && exits.TryGetValue(connectionId, out var exit)) withPath = withPath.WithExternalExit(exit);
                return withPath.WithSamples(_speeds.Record(Key(client.DownloadClientKindId, client.AcquisitionConnectionId), client.BytesPerSecond));
            })]);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/admin/activity/news-servers")]
    public sealed class ReadNewsServersV1 : AdminService<ReadDownloadClientsParametersV1>
    {
        private readonly DownloadSpeeds _speeds;

        internal ReadNewsServersV1(DownloadSpeeds speeds)
        {
            _speeds = speeds;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<NewsServerV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadDownloadClientsParametersV1 parameters) => ModuleRequirement.All("Acquisition");
        protected override ServicePermission GetPermission(ReadDownloadClientsParametersV1 parameters, Type resultType) => new("media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // Every news server with what this process measured on it; one not used since the start shows nothing yet.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    connection."Id" AS "AcquisitionConnectionId",
                    connection."MaxConnections"::integer AS "MaxConnections"
                FROM
                    "AcquisitionConnections" AS connection
                WHERE
                    connection."AcquisitionConnectionTypeId" = 6
                ORDER BY
                    connection."Id"
                LIMIT 100;
                """;
            var servers = await Context.ReadSql.ReadListAsync<NewsServerIdData>(sql, CancellationToken);
            return new BaseDataList<NewsServerV1>([.. servers.Select(server => _speeds.Server(server.AcquisitionConnectionId) is { } pass
                ? new NewsServerV1(server.AcquisitionConnectionId, pass.Connections, pass.BytesPerSecond, pass.Articles, pass.Missing, server.MaxConnections ?? 8)
                : new NewsServerV1(server.AcquisitionConnectionId, 0, 0, 0, 0, server.MaxConnections ?? 8))]);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/admin/activity/events")]
    public sealed class ReadActivityEventsV1 : AdminService<ReadActivityEventsParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<ActivityEventV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadActivityEventsParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(ReadActivityEventsParametersV1 parameters, Type resultType) => new("media.read");
        protected override PageRequest GetPageRequest(ReadActivityEventsParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            // Newest first, for one Work or all.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    event."Id",
                    event."ActivityEventTypeId",
                    event."OccurredAt",
                    event."WorkId",
                    event."WorkTitle",
                    event."WorkUnitTypeId",
                    event."ParentUnitNumber",
                    event."UnitNumber",
                    event."ReleaseTitle",
                    event."QualityKey",
                    event."IndexerName",
                    event."ClientName",
                    event."Path",
                    event."PreviousPath",
                    event."ReasonKey",
                    account."DisplayName" AS "AccountName"
                FROM
                    "ActivityEvents" AS event
                    LEFT JOIN "Accounts" AS account ON account."Id" = event."AccountId"
                    LEFT JOIN "Works" AS work ON work."Id" = event."WorkId"
                WHERE
                    (@WorkId::bigint IS NULL OR event."WorkId" = @WorkId)
                    AND (cardinality(@MediaTypeIds::smallint[]) + cardinality(@MediaSubtypeIds::smallint[]) = 0
                        OR work."MediaSubtypeId" IS NULL AND work."MediaTypeId" = ANY(@MediaTypeIds::smallint[])
                        OR work."MediaSubtypeId" = ANY(@MediaSubtypeIds::smallint[]))
                    AND (
                        @ActivityEventGroupTypeId = 0
                        OR @ActivityEventGroupTypeId = CASE
                            WHEN event."ActivityEventTypeId" = 1 THEN 1
                            WHEN event."ActivityEventTypeId" IN (3, 4, 7, 9) THEN 2
                            WHEN event."ActivityEventTypeId" IN (2, 8) THEN 3
                            ELSE 4
                        END
                    )
                ORDER BY
                    event."OccurredAt" DESC,
                    event."Id" DESC
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Parameters.Add(new ActivityWorkData(Parameters.WorkId, Parameters.ActivityEventGroupTypeId, Parameters.MediaTypeIds, Parameters.MediaSubtypeIds));
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<ActivityEventV1>(sql, CancellationToken);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/admin/activity/events/summary")]
    public sealed class ReadActivityEventsSummaryV1 : AdminService<ReadActivityEventsParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<ActivityEventsSummaryV1>()];
        protected override ModuleRequirement GetInstanceModules(ReadActivityEventsParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(ReadActivityEventsParametersV1 parameters, Type resultType) => new("media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // The chips of the history, for one Work or all (the group and the page of the list do not count).
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    count(*)::integer AS "TotalCount",
                    count(*) FILTER (WHERE event."ActivityEventTypeId" = 1)::integer AS "GrabbedCount",
                    count(*) FILTER (WHERE event."ActivityEventTypeId" IN (3, 4, 7, 9))::integer AS "ArrivedCount",
                    count(*) FILTER (WHERE event."ActivityEventTypeId" IN (2, 8))::integer AS "FailedCount",
                    count(*) FILTER (WHERE event."ActivityEventTypeId" NOT IN (1, 2, 3, 4, 7, 8, 9))::integer AS "FilesCount"
                FROM
                    "ActivityEvents" AS event
                    LEFT JOIN "Works" AS work ON work."Id" = event."WorkId"
                WHERE
                    (@WorkId::bigint IS NULL OR event."WorkId" = @WorkId)
                    AND (cardinality(@MediaTypeIds::smallint[]) + cardinality(@MediaSubtypeIds::smallint[]) = 0
                        OR work."MediaSubtypeId" IS NULL AND work."MediaTypeId" = ANY(@MediaTypeIds::smallint[])
                        OR work."MediaSubtypeId" = ANY(@MediaSubtypeIds::smallint[]));
                """;
            sql.Parameters.Add(new ActivityWorkData(Parameters.WorkId, mediaTypeIds: Parameters.MediaTypeIds, mediaSubtypeIds: Parameters.MediaSubtypeIds));
            return await Context.ReadSql.ReadRequiredAsync<ActivityEventsSummaryV1>(sql, CancellationToken);
        }
    }

    [ServiceEndpoint("POST", "/api/v1/admin/activity/{operationId:long}/retry")]
    public sealed class RetryActivityV1 : AdminService<ActivityOperationParametersV1, NoData>
    {
        private readonly WorkSignals _signals;

        internal RetryActivityV1(WorkSignals signals)
        {
            _signals = signals;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(ActivityOperationParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(ActivityOperationParametersV1 parameters, Type resultType) => new("storage.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await ctx.RetryOperationAsync(new OperationActionData(Parameters.OperationId, Auth.AccountId), ct);
                return true;
            }, CancellationToken);
            return new UpdateResult(true);
        }

        // A retried scan or backup is queued again.
        protected override void OnCommitted()
        {
            _signals.Scans.Notify();
            _signals.Backups.Notify();
            _signals.Benchmarks.Notify();
            _signals.Searches.Notify();
        }
    }

    [ServiceEndpoint("POST", "/api/v1/admin/activity/{operationId:long}/source-link")]
    public sealed class SaveActivitySourceLinkV1 : AdminService<ActivityOperationParametersV1, SaveActivitySourceLinkDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(ActivityOperationParametersV1 parameters) => ModuleRequirement.All("Acquisition");
        protected override ServicePermission GetPermission(ActivityOperationParametersV1 parameters, Type resultType) => new("acquisition.manage");

        protected override async Task<IServiceOutput> OnExecute()
        {
            await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await ctx.SetSourceLinkAsync(new SourceLinkData(Parameters.OperationId, Data.SourceLinkUrl, null, null, null), ct);
                return true;
            }, CancellationToken);
            return new UpdateResult(true);
        }
    }

    [ServiceEndpoint("POST", "/api/v1/admin/activity/{operationId:long}/dismiss")]
    public sealed class DismissActivityV1 : AdminService<ActivityOperationParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(ActivityOperationParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(ActivityOperationParametersV1 parameters, Type resultType) => new("storage.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await ctx.DismissOperationAsync(new OperationActionData(Parameters.OperationId, Auth.AccountId), ct);
                return true;
            }, CancellationToken);
            return new UpdateResult(true);
        }
    }
}
