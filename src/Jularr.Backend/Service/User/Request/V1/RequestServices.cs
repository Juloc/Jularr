using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Account;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Request.V1
{
    [ServiceEndpoint("GET", "/api/v1/requests")]
    [SentByItself]
    public sealed class ReadRequestsV1 : UserService<ReadRequestsParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<RequestDetailsV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadRequestsParametersV1 parameters) => ModuleRequirement.All("Requests");
        protected override ServicePermission GetPermission(ReadRequestsParametersV1 parameters, Type resultType) => new("profile.requests.read");
        protected override PageRequest GetPageRequest(ReadRequestsParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            // Own profile, one bounded read: the page is chosen first on the request, its visibility and sort key alone; titles, steps, downloads and posters are read for its rows only.
            var sql = new SqlStatement { DisableJit = true };
            sql.Statement =
                """
                SELECT
                    request."Id",
                    request."WorkId",
                    visible."Title" AS "CanonicalTitle",
                    -- The language asked for by name where Jularr has one, else its code.
                    CASE
                        WHEN request."ContentLanguage" IS NULL OR request."ContentLanguage" = lower(split_part(locale."Locale", '-', 1)) THEN locale."Name"
                        ELSE coalesce((SELECT named."Name" FROM "UiLocales" AS named WHERE lower(split_part(named."Locale", '-', 1)) = request."ContentLanguage" ORDER BY named."Id" LIMIT 1),
                            upper(request."ContentLanguage"))
                    END AS "RequestedLanguage",
                    request."AcquisitionRequestStatusTypeId",
                    request."CreatedAt",
                    waiting."OperationId",
                    waiting."ManualUrl",
                    step."ActivityEventTypeId" AS "LatestStepTypeId",
                    step."OccurredAt" AS "LatestStepAt",
                    (
                        work."MediaTypeId" = 3
                        AND work."OriginalLanguage" IS NOT NULL
                        AND work."OriginalLanguage" <> coalesce(request."ContentLanguage", lower(split_part(locale."Locale", '-', 1)))
                        AND NOT EXISTS (
                            SELECT
                                1
                            FROM
                                "WorkEditions" AS edition
                            WHERE
                                edition."WorkId" = work."Id"
                                AND edition."LanguageCode" = coalesce(request."ContentLanguage", lower(split_part(locale."Locale", '-', 1)))
                                AND edition."EditionFormatId" IS DISTINCT FROM 3 AND edition."EditionFormatId" IS DISTINCT FROM 5
                        )
                    ) AS "ReadsTranslated",
                    work."MediaTypeId",
                    visible."MediaSubtypeId",
                    (
                        SELECT
                            fact."Value"
                        FROM
                            "WorkMetadataFacts" AS fact
                        WHERE
                            fact."WorkId" = work."Id"
                            AND fact."FactKey" = 'Poster'
                        ORDER BY
                            fact."IsManual" DESC
                        LIMIT 1
                    ) AS "PosterUrl",
                    quality."Name" AS "QualityName",
                    request."AcquisitionRequestStatusTypeId" IN (1, 2, 3, 4, 5) AS "IsWithdrawable",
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
                FROM (
                    -- The page alone; the title is computed here only when it is the sort key.
                    SELECT
                        request."Id"
                    FROM
                        "AcquisitionRequests" AS request
                    INNER JOIN
                        "Works" AS work ON work."Id" = request."WorkId"
                    INNER JOIN LATERAL (
                        -- The view is read for the request's own Work only; joined as a whole it walks the catalog.
                        SELECT
                            scoped."Title",
                            scoped."MediaSubtypeId"
                        FROM
                            "ProfileWorks" AS scoped
                        WHERE
                            scoped."WorkId" = request."WorkId"
                            AND scoped."ProfileId" = request."RequestedByProfileId"
                        OFFSET 0
                    ) AS visible ON TRUE
                    WHERE
                        request."RequestedByProfileId" = @ProfileId
                        AND (cardinality(@MediaTypeIds::smallint[]) + cardinality(@MediaSubtypeIds::smallint[]) = 0
                            OR visible."MediaSubtypeId" IS NULL AND work."MediaTypeId" = ANY(@MediaTypeIds::smallint[])
                            OR visible."MediaSubtypeId" = ANY(@MediaSubtypeIds::smallint[]))
                        AND CASE @RequestListFilterTypeId::smallint
                            WHEN 1 THEN request."AcquisitionRequestStatusTypeId" = 1
                            WHEN 2 THEN request."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 5
                            WHEN 3 THEN request."AcquisitionRequestStatusTypeId" = 6
                            WHEN 4 THEN request."AcquisitionRequestStatusTypeId" = 8
                            WHEN 5 THEN request."AcquisitionRequestStatusTypeId" IN (6, 7, 9)
                            ELSE TRUE
                        END
                    ORDER BY
                        CASE WHEN @RequestSortTypeId = 3 THEN
                            CASE request."AcquisitionRequestStatusTypeId" WHEN 8 THEN 0 WHEN 1 THEN 1 WHEN 2 THEN 2 WHEN 3 THEN 3 WHEN 4 THEN 4 WHEN 5 THEN 5 WHEN 6 THEN 6 ELSE 7 END
                        END,
                        CASE WHEN @RequestSortTypeId = 4 THEN lower(visible."Title") END,
                        CASE WHEN @RequestSortTypeId = 2 THEN request."CreatedAt" END,
                        CASE WHEN @RequestSortTypeId = 2 THEN request."Id" END,
                        request."CreatedAt" DESC,
                        request."Id" DESC
                    LIMIT @PageSize
                    OFFSET @Offset
                ) AS page
                INNER JOIN
                    "AcquisitionRequests" AS request ON request."Id" = page."Id"
                INNER JOIN
                    "Works" AS work ON work."Id" = request."WorkId"
                INNER JOIN LATERAL (
                    -- The view is read for the request's own Work only; joined as a whole it walks the catalog.
                    SELECT
                        scoped."Title",
                        scoped."MediaSubtypeId"
                    FROM
                        "ProfileWorks" AS scoped
                    WHERE
                        scoped."WorkId" = request."WorkId"
                        AND scoped."ProfileId" = request."RequestedByProfileId"
                    OFFSET 0
                ) AS visible ON TRUE
                INNER JOIN
                    "UiLocales" AS locale ON locale."Id" = request."UiLocaleId"
                LEFT JOIN
                    "AcquisitionProfiles" AS quality ON quality."Id" = request."AcquisitionProfileId"
                LEFT JOIN LATERAL (
                    SELECT
                        operation."Id" AS "OperationId",
                        operation."AttentionUrl" AS "ManualUrl"
                    FROM
                        "RequestTargets" AS target
                    INNER JOIN
                        "AcquisitionReleases" AS release ON release."WantedItemId" = target."WantedItemId"
                    INNER JOIN
                        "Operations" AS operation ON operation."AcquisitionReleaseId" = release."Id" AND operation."OperationTypeId" = 2
                    INNER JOIN
                        "InstanceSettings" AS settings ON settings."UsersConfirmSources"
                    INNER JOIN
                        "Accounts" AS account ON account."Id" = @AccountId AND account."MayConfirmSources"
                    WHERE
                        target."AcquisitionRequestId" = request."Id"
                        AND operation."OperationStatusTypeId" IN (1, 2)
                        AND operation."AttentionUrl" IS NOT NULL
                    ORDER BY
                        operation."Id" DESC
                    LIMIT 1
                ) AS waiting ON TRUE
                LEFT JOIN LATERAL (
                    SELECT
                        event."ActivityEventTypeId",
                        event."OccurredAt"
                    FROM
                        "ActivityEvents" AS event
                    WHERE
                        event."WorkId" = request."WorkId"
                        AND event."ActivityEventTypeId" IN (1, 2, 3, 4)
                        AND event."OccurredAt" >= request."CreatedAt"
                    ORDER BY
                        event."OccurredAt" DESC,
                        event."Id" DESC
                    LIMIT 1
                ) AS step ON TRUE
                ORDER BY
                    CASE WHEN @RequestSortTypeId = 3 THEN
                        CASE request."AcquisitionRequestStatusTypeId" WHEN 8 THEN 0 WHEN 1 THEN 1 WHEN 2 THEN 2 WHEN 3 THEN 3 WHEN 4 THEN 4 WHEN 5 THEN 5 WHEN 6 THEN 6 ELSE 7 END
                    END,
                    CASE WHEN @RequestSortTypeId = 4 THEN lower(visible."Title") END,
                    CASE WHEN @RequestSortTypeId = 2 THEN request."CreatedAt" END,
                    CASE WHEN @RequestSortTypeId = 2 THEN request."Id" END,
                    request."CreatedAt" DESC,
                    request."Id" DESC;
                """;
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            sql.Parameters.Add(new AccountParameters(Auth.AccountId!.Value));
            sql.Parameters.Add(new ProfileRequestFilterData(Parameters.RequestListFilterTypeId, Parameters.RequestSortTypeId, Parameters.MediaTypeIds, Parameters.MediaSubtypeIds));
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<RequestDetailsV1>(sql, CancellationToken);
        }
    }

    // The one stored state of the viewer's request for a Work, for TV and web: one indexed read, nothing is searched or asked of a source or a download client.
    [ServiceEndpoint("GET", "/api/v1/works/{workId:long}/request-state")]
    [SentByItself]
    public sealed class ReadRequestStateV1 : UserService<CreateRequestParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<RequestStateV1>()];
        protected override ModuleRequirement GetInstanceModules(CreateRequestParametersV1 parameters) => ModuleRequirement.All("Requests");
        protected override ServicePermission GetPermission(CreateRequestParametersV1 parameters, Type resultType) => new("profile.requests.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // The profile's own request: a running one first, else the newest one that was not taken back.
            var sql = new SqlStatement { DisableJit = true };
            sql.Statement =
                """
                SELECT
                    request."Id",
                    request."WorkId",
                    request."AcquisitionRequestStatusTypeId",
                    download."Count" > 0 AS "IsDownloading",
                    download."Percent" AS "ProgressPercent",
                    wanted."LastOutcomeKey" AS "OutcomeKey",
                    wanted."SearchedLanguages"::text[] AS "SearchedLanguages",
                    coalesce(wanted."FoundLanguages", '{}')::text[] AS "FoundLanguages",
                    coalesce(own."FirstLanguage", request."ContentLanguage", lower(split_part(locale."Locale", '-', 1)))::text AS "SearchLanguage",
                    request."KeepSearching" AS "IsKeptSearching",
                    coalesce((SELECT job."IsPaused" FROM "WorkerJobs" AS job WHERE job."Key" = 'wantedSearch'), FALSE) AS "IsSearchPaused",
                    download."AttentionKeys"
                FROM
                    "AcquisitionRequests" AS request
                INNER JOIN
                    "UiLocales" AS locale ON locale."Id" = request."UiLocaleId"
                LEFT JOIN
                    "RequestTargets" AS target ON target."AcquisitionRequestId" = request."Id"
                LEFT JOIN
                    "WantedItems" AS wanted ON wanted."Id" = target."WantedItemId"
                LEFT JOIN
                    "WantedItemLanguageChains" AS own ON own."WantedItemId" = wanted."Id"
                LEFT JOIN LATERAL (
                    SELECT
                        count(*) AS "Count",
                        round(avg(coalesce(operation."ProgressPercent", 0)))::integer AS "Percent",
                        coalesce(array_agg(operation."AttentionKey") FILTER (WHERE operation."AttentionKey" IS NOT NULL), '{}')::text[] AS "AttentionKeys"
                    FROM
                        "AcquisitionReleases" AS release
                    INNER JOIN
                        "Operations" AS operation ON operation."AcquisitionReleaseId" = release."Id" AND operation."OperationTypeId" = 2
                    WHERE
                        release."WantedItemId" = wanted."Id"
                        AND operation."OperationStatusTypeId" IN (1, 2)
                ) AS download ON TRUE
                WHERE
                    request."WorkId" = @WorkId
                    AND request."RequestedByProfileId" = @ProfileId
                    AND request."AcquisitionRequestStatusTypeId" <> 9
                    AND EXISTS (
                        SELECT
                            1
                        FROM
                            "ProfileWorks" AS visible
                        WHERE
                            visible."WorkId" = request."WorkId"
                            AND visible."ProfileId" = request."RequestedByProfileId"
                    )
                ORDER BY
                    request."AcquisitionRequestStatusTypeId" IN (1, 2, 3, 4, 5) DESC,
                    request."Id" DESC,
                    -- A request for both shows the e-book's search.
                    wanted."IsAudiobook"
                LIMIT 1;
                """;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            var row = await Context.ReadSql.ReadOptionalAsync<RequestStateData>(sql, CancellationToken) ?? throw new KeyNotFoundException("The request was not found.");
            return RequestStateLogic.Describe(row);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/requests/{acquisitionRequestId:long}/steps")]
    public sealed class ReadRequestStepsV1 : UserService<RequestParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<RequestStepV1>>()];
        protected override ModuleRequirement GetInstanceModules(RequestParametersV1 parameters) => ModuleRequirement.All("Requests");
        protected override ServicePermission GetPermission(RequestParametersV1 parameters, Type resultType) => new("profile.requests.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // The profile's own request, the steps since it was made, the latest 50.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    event."ActivityEventTypeId",
                    event."OccurredAt",
                    event."WorkUnitTypeId",
                    event."ParentUnitNumber",
                    event."UnitNumber",
                    event."QualityKey"
                FROM
                    "AcquisitionRequests" AS request
                    JOIN "ActivityEvents" AS event ON event."WorkId" = request."WorkId" AND event."OccurredAt" >= request."CreatedAt"
                WHERE
                    request."Id" = @AcquisitionRequestId
                    AND request."RequestedByProfileId" = @ProfileId
                    AND event."ActivityEventTypeId" IN (1, 2, 3, 4)
                ORDER BY
                    event."OccurredAt" DESC,
                    event."Id" DESC
                LIMIT 50;
                """;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            return new BaseDataList<RequestStepV1>(await Context.ReadSql.ReadListAsync<RequestStepV1>(sql, CancellationToken));
        }
    }

    [ServiceEndpoint("PUT", "/api/v1/requests/{acquisitionRequestId:long}")]
    public sealed class UpdateOwnRequestV1 : UserService<RequestParametersV1, UpdateOwnRequestDataV1>
    {
        private readonly AcquisitionSearchSignal _searchSignal;
        private bool _searchesNow;

        internal UpdateOwnRequestV1(AcquisitionSearchSignal searchSignal)
        {
            _searchSignal = searchSignal;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(RequestParametersV1 parameters) => ModuleRequirement.All("Requests");
        protected override ServicePermission GetPermission(RequestParametersV1 parameters, Type resultType) => new("profile.requests.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            if (Data.Language is null && Data.KeepSearching is null) throw new DataValidationException(nameof(Data.Language), "required");
            var language = Data.Language is null ? null
                : LanguageCodes.ToTwoLetter(Data.Language) ?? throw new DataValidationException(nameof(Data.Language), "invalid_value");
            _searchesNow = language is not null
                && await Context.ChangeRequestLanguageAsync(new AcquisitionRequestLanguageData(Parameters.AcquisitionRequestId, Auth.ProfileId!.Value, language), CancellationToken);
            if (Data.KeepSearching is { } keep)
            {
                _searchesNow |= await Context.SetRequestKeepSearchingAsync(new AcquisitionRequestKeepData(Parameters.AcquisitionRequestId, Auth.ProfileId!.Value, keep), CancellationToken);
            }
            return new UpdateResult(true);
        }

        protected override void OnCommitted()
        {
            if (_searchesNow) _searchSignal.RequestSearch();
        }
    }

    [ServiceEndpoint("PUT", "/api/v1/requests/{acquisitionRequestId:long}/withdraw")]
    public sealed class WithdrawRequestV1 : UserService<RequestParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(RequestParametersV1 parameters) => ModuleRequirement.All("Requests");
        protected override ServicePermission GetPermission(RequestParametersV1 parameters, Type resultType) => new("profile.requests.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            // Own requests only, until they are imported.
            await Context.WithdrawAcquisitionRequestAsync(new AcquisitionRequestWithdrawData(Parameters.AcquisitionRequestId, Auth.ProfileId!.Value), CancellationToken);
            return new UpdateResult(true);
        }
    }

    [ServiceEndpoint("POST", "/api/v1/requests/{acquisitionRequestId:long}/source-link")]
    public sealed class SaveRequestSourceLinkV1 : UserService<RequestParametersV1, SaveRequestSourceLinkDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(RequestParametersV1 parameters) => ModuleRequirement.All("Requests", "Acquisition");
        protected override ServicePermission GetPermission(RequestParametersV1 parameters, Type resultType) => new("profile.requests.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await ctx.SetSourceLinkAsync(new SourceLinkData(Data.OperationId, Data.SourceLinkUrl, Parameters.AcquisitionRequestId, Auth.ProfileId!.Value, Auth.AccountId!.Value), ct);
                return true;
            }, CancellationToken);
            return new UpdateResult(true);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/works/{workId:long}/request-profiles")]
    public sealed class ReadRequestProfilesV1 : UserService<CreateRequestParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<RequestProfileOptionV1>>()];
        protected override ModuleRequirement GetInstanceModules(CreateRequestParametersV1 parameters) => ModuleRequirement.All("Requests");
        protected override ServicePermission GetPermission(CreateRequestParametersV1 parameters, Type resultType) => new("profile.requests.update");

        protected override async Task<IServiceOutput> OnRead()
        {
            // The qualities the account's rule offers that apply to this Work's media type.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    profile."Id",
                    profile."Name"
                FROM
                    "EffectiveRequestRules" AS rule
                    JOIN "AcquisitionProfiles" AS profile ON profile."Id" = ANY(rule."AcquisitionProfileIds")
                    JOIN "WorkAcquisitionKinds" AS kind ON kind."WorkId" = @WorkId
                    JOIN "AcquisitionProfileMediaKinds" AS applies ON applies."AcquisitionProfileId" = profile."Id" AND applies."AcquisitionMediaKindId" = kind."AcquisitionMediaKindId"
                    JOIN "ProfileWorks" AS visible ON visible."WorkId" = @WorkId AND visible."ProfileId" = @ProfileId
                WHERE
                    rule."AccountId" = @AccountId
                ORDER BY
                    profile."Name";
                """;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new AccountProfileData(Auth.AccountId!.Value, Auth.ProfileId!.Value));
            return new BaseDataList<RequestProfileOptionV1>(await Context.ReadSql.ReadListAsync<RequestProfileOptionV1>(sql, CancellationToken));
        }
    }

    [ServiceEndpoint("POST", "/api/v1/works/{workId:long}/requests")]
    public sealed class CreateRequestV1 : UserService<CreateRequestParametersV1, CreateRequestDataV1>
    {
        private readonly AcquisitionSearchSignal _searchSignal;
        private readonly MetadataCatalog _catalog;
        private bool _newlyApproved;

        internal CreateRequestV1(AcquisitionSearchSignal searchSignal, MetadataCatalog catalog)
        {
            _searchSignal = searchSignal;
            _catalog = catalog;
        }
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<CreateRequestResultV1>()];
        protected override ModuleRequirement GetInstanceModules(CreateRequestParametersV1 parameters) => ModuleRequirement.All("Requests");
        protected override ServicePermission GetPermission(CreateRequestParametersV1 parameters, Type resultType) => new("profile.requests.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            // A catalog title first takes its details, an anime season no series holds yet becomes its series; the request is saved even while the catalog cannot answer.
            await Context.ExecuteBatchAsync(async (ctx, ct) => { await ctx.RequireWorkNotExcludedAsync(Parameters.WorkId, ct); return true; }, CancellationToken);
            var workId = await _catalog.PrepareRequestAsync(Context, Parameters.WorkId, Auth.ProfileId!.Value, CancellationToken);
            var (request, newlyApproved) = await Context.ExecuteBatchAsync((ctx, ct) => ctx.CreateAcquisitionRequestAsync(new AcquisitionRequestCreationData(workId, Auth.ProfileId!.Value,
                Auth.AccountId!.Value, Data.UiLocaleId, Data.GamePlatformId, Data.AcquisitionProfileId, Auth.AccountRoleTypeId == AccountRoleType.Owner,
                Data.BookWantTypeId != BookWantType.Audiobook, Data.BookWantTypeId is BookWantType.Audiobook or BookWantType.Both, workUnitIds: Data.WorkUnitIds), ct), CancellationToken);
            _newlyApproved = newlyApproved;
            return new CreateRequestResultV1(request.Id);
        }

        protected override void OnCommitted()
        {
            if (_newlyApproved) _searchSignal.RequestSearch();
        }
    }
}
