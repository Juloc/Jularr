using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Request.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.Admin.Request.V1
{
    [ServiceEndpoint("GET", "/api/v1/admin/requests")]
    public sealed class ReadRequestsV1 : AdminService<ReadRequestsParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<RequestDetailsV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadRequestsParametersV1 parameters) => ModuleRequirement.All("Requests");
        protected override ServicePermission GetPermission(ReadRequestsParametersV1 parameters, Type resultType) => new("requests.read");
        protected override PageRequest GetPageRequest(ReadRequestsParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            // No navigation counts or facets.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    request."Id",
                    request."WorkId",
                    work."CanonicalTitle",
                    work."MediaTypeId",
                    class."MediaSubtypeId",
                    COALESCE(profile."DisplayName", account."DisplayName") AS "RequesterName",
                    locale."Name" AS "RequestedLanguage",
                    request."AcquisitionRequestStatusTypeId",
                    request."Version",
                    request."CreatedAt",
                    failure."LastOutcomeKey" AS "OutcomeKey",
                    ARRAY(
                        SELECT
                            CASE WHEN season."Id" IS NULL THEN trim_scale(unit."Number")::text ELSE trim_scale(season."Number")::text || 'x' || trim_scale(unit."Number")::text END
                        FROM
                            "AcquisitionRequestUnits" AS part
                            JOIN "WorkUnits" AS unit ON unit."Id" = part."WorkUnitId"
                            LEFT JOIN "WorkUnits" AS season ON season."Id" = unit."ParentWorkUnitId"
                        WHERE
                            part."AcquisitionRequestId" = request."Id"
                            AND NOT EXISTS (
                                SELECT 1 FROM "AcquisitionRequestUnits" AS whole WHERE whole."AcquisitionRequestId" = request."Id" AND whole."WorkUnitId" = season."Id"
                            )
                        ORDER BY
                            coalesce(season."Number", unit."Number"),
                            season."Number" IS NOT NULL,
                            unit."Number"
                        LIMIT 40
                    ) AS "UnitKeys"
                FROM
                    "AcquisitionRequests" AS request
                INNER JOIN
                    "Works" AS work ON work."Id" = request."WorkId"
                LEFT JOIN
                    "WorkClasses" AS class ON class."WorkId" = work."Id"
                INNER JOIN
                    "Accounts" AS account ON account."Id" = request."RequestedByAccountId"
                LEFT JOIN
                    "Profiles" AS profile ON profile."Id" = request."RequestedByProfileId"
                INNER JOIN
                    "UiLocales" AS locale ON locale."Id" = request."UiLocaleId"
                LEFT JOIN LATERAL (
                    -- Why a request on its way (approved to importing) or a failed one is not there yet; the outcomes of a search or download that went well are no cause.
                    SELECT
                        wanted."LastOutcomeKey"
                    FROM
                        "RequestTargets" AS target
                    INNER JOIN
                        "WantedItems" AS wanted ON wanted."Id" = target."WantedItemId"
                    WHERE
                        request."AcquisitionRequestStatusTypeId" IN (2, 3, 4, 5, 8)
                        AND target."AcquisitionRequestId" = request."Id"
                        AND wanted."LastOutcomeKey" NOT IN ('grabbed', 'imported', 'release_found', 'feed_release')
                    ORDER BY
                        wanted."LastSearchedAt" DESC NULLS LAST,
                        wanted."Id" DESC
                    LIMIT 1
                ) AS failure ON TRUE
                CROSS JOIN LATERAL (
                    SELECT
                        CASE
                            WHEN request."AcquisitionRequestStatusTypeId" = 1 THEN 1
                            WHEN request."AcquisitionRequestStatusTypeId" = 2 THEN 2
                            WHEN request."AcquisitionRequestStatusTypeId" = 6 THEN 4
                            WHEN request."AcquisitionRequestStatusTypeId" IN (7, 9) THEN 5
                            ELSE 3
                        END AS "Id"
                ) AS tab
                WHERE
                    (@RequestTabTypeId = 0 OR tab."Id" = @RequestTabTypeId)
                    AND (cardinality(@RequestTabTypeIds::smallint[]) = 0 OR tab."Id" = ANY(@RequestTabTypeIds::smallint[]))
                    AND (@Search::text IS NULL OR strpos(lower(work."CanonicalTitle"), lower(@Search)) > 0)
                    AND (cardinality(@MediaTypeIds::smallint[]) + cardinality(@MediaSubtypeIds::smallint[]) = 0
                        OR class."MediaSubtypeId" IS NULL AND class."MediaTypeId" = ANY(@MediaTypeIds::smallint[])
                        OR class."MediaSubtypeId" = ANY(@MediaSubtypeIds::smallint[]))
                ORDER BY
                    request."CreatedAt" DESC,
                    request."Id" DESC
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Parameters.Add(new AcquisitionRequestFilterData(Parameters.RequestTabTypeId, Parameters.MediaTypeIds, Parameters.MediaSubtypeIds, Parameters.RequestTabTypeIds, Parameters.Search));
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<RequestDetailsV1>(sql, CancellationToken);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/admin/requests/summary")]
    public sealed class ReadRequestsSummaryV1 : AdminService<ReadRequestsSummaryParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<RequestsSummaryV1>()];
        protected override ModuleRequirement GetInstanceModules(ReadRequestsSummaryParametersV1 parameters) => ModuleRequirement.All("Requests");
        protected override ServicePermission GetPermission(ReadRequestsSummaryParametersV1 parameters, Type resultType) => new("requests.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // The tabs of the list: open, approved, done and rejected are one status each, what is on its way is every other.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    count(*)::integer AS "TotalCount",
                    count(*) FILTER (WHERE request."AcquisitionRequestStatusTypeId" = 1)::integer AS "OpenCount",
                    count(*) FILTER (WHERE request."AcquisitionRequestStatusTypeId" = 2)::integer AS "ApprovedCount",
                    count(*) FILTER (WHERE request."AcquisitionRequestStatusTypeId" NOT IN (1, 2, 6, 7, 9))::integer AS "InProgressCount",
                    count(*) FILTER (WHERE request."AcquisitionRequestStatusTypeId" = 6)::integer AS "DoneCount",
                    count(*) FILTER (WHERE request."AcquisitionRequestStatusTypeId" IN (7, 9))::integer AS "RejectedCount"
                FROM
                    "AcquisitionRequests" AS request
                LEFT JOIN
                    "WorkClasses" AS class ON class."WorkId" = request."WorkId"
                WHERE
                    (cardinality(@MediaTypeIds::smallint[]) + cardinality(@MediaSubtypeIds::smallint[]) = 0
                        OR class."MediaSubtypeId" IS NULL AND class."MediaTypeId" = ANY(@MediaTypeIds::smallint[])
                        OR class."MediaSubtypeId" = ANY(@MediaSubtypeIds::smallint[]))
                    AND (@Search::text IS NULL OR EXISTS (
                        SELECT 1 FROM "Works" AS work WHERE work."Id" = request."WorkId" AND strpos(lower(work."CanonicalTitle"), lower(@Search)) > 0));
                """;
            sql.Parameters.Add(new AcquisitionRequestTypeFilterData(Parameters.MediaTypeIds, Parameters.MediaSubtypeIds, Parameters.Search));
            return await Context.ReadSql.ReadRequiredAsync<RequestsSummaryV1>(sql, CancellationToken);
        }
    }

    [ServiceEndpoint("PUT", "/api/v1/admin/requests/{acquisitionRequestId:long}")]
    public sealed class UpdateRequestV1 : AdminService<UpdateRequestParametersV1, UpdateRequestDataV1>
    {
        private readonly AcquisitionSearchSignal _searchSignal;

        internal UpdateRequestV1(AcquisitionSearchSignal searchSignal)
        {
            _searchSignal = searchSignal;
        }
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(UpdateRequestParametersV1 parameters) => ModuleRequirement.All("Requests");
        protected override ServicePermission GetPermission(UpdateRequestParametersV1 parameters, Type resultType) => new("requests.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            await Context.UpdateAcquisitionRequestAsync(new AcquisitionRequestUpdateData(Parameters.AcquisitionRequestId, Data.AcquisitionRequestStatusTypeId, Data.Version, Auth.AccountId!.Value), CancellationToken);
            return new UpdateResult(true);
        }

        protected override void OnCommitted()
        {
            if (Data.AcquisitionRequestStatusTypeId == AcquisitionRequestStatusType.Approved) _searchSignal.RequestSearch();
        }
    }
}
