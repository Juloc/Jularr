using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Library.V1;
using Jularr.Backend.Service.User.Playback.V1;
using AdminMedia = Jularr.Backend.Service.Admin.Media.V1;

namespace Jularr.Backend.Service.User.Media.V1
{
    [ServiceEndpoint("GET", "/api/v1/works/{workId:long}/platforms")]
    public sealed class ReadWorkPlatformsV1 : UserService<WorkParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<GamePlatformV1>>()];
        protected override ModuleRequirement GetInstanceModules(WorkParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(WorkParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // The platforms a game can be requested for, each with whether it is here and whether the person waits for it.
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                SELECT
                    platform."Id",
                    platform."Name",
                    platform."Abbreviation",
                    {{GamePlatformLogic.PlatformIsAvailable}} AS "IsAvailable",
                    {{GamePlatformLogic.PlatformIsRequested}} AS "IsRequested"
                FROM
                    "ProfileWorks" AS visible
                    JOIN "WorkPlatforms" AS listed ON listed."WorkId" = visible."WorkId"
                    JOIN "GamePlatforms" AS platform ON platform."Id" = listed."GamePlatformId"
                WHERE
                    visible."ProfileId" = @ProfileId
                    AND visible."WorkId" = @WorkId
                ORDER BY
                    platform."Name";
                """;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            return new BaseDataList<GamePlatformV1>([.. await Context.ReadSql.ReadListAsync<GamePlatformV1>(sql, CancellationToken)]);
        }
    }

    // The Work page opens a title: the visit counts once a day, and a title without details takes them from its catalog now, so the page reads them locally.
    // Details older than a day are shown as they are; the metadata job reads them again.
    [ServiceEndpoint("POST", "/api/v1/works/{workId:long}/open")]
    public sealed class OpenWorkV1 : UserService<WorkParametersV1, NoData>
    {
        private readonly MetadataCatalog _catalog;

        internal OpenWorkV1(MetadataCatalog catalog)
        {
            _catalog = catalog;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<OpenedWorkV1>()];
        protected override ModuleRequirement GetInstanceModules(WorkParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(WorkParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var opened = await Context.ExecuteBatchAsync((ctx, ct) => ctx.MarkWorkViewedAsync(Parameters.WorkId, Auth.ProfileId!.Value, ct), CancellationToken)
                ?? throw new KeyNotFoundException("The work was not found.");
            return new OpenedWorkV1(!opened.IsDetailed && !await _catalog.DetailAsync(Context, Parameters.WorkId, Auth.ProfileId!.Value, CancellationToken));
        }
    }

    [ServiceEndpoint("GET", "/api/v1/works/{workId:long}")]
    public sealed class ReadWorkV1 : UserService<WorkParametersV1>
    {
        private readonly SubtitlePreparations _preparations;

        internal ReadWorkV1(SubtitlePreparations preparations)
        {
            _preparations = preparations;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<WorkDetailsV1>()];
        protected override ModuleRequirement GetInstanceModules(WorkParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(WorkParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // Persisted metadata of a Work the profile may open; a catalog title without details shows what its catalog entry says.
            var sql = new SqlStatement { DisableJit = true };
            sql.Statement =
                $$"""
                SELECT
                    work."Id",
                    work."MediaTypeId",
                    visible."MediaSubtypeId",
                    visible."Title" AS "CanonicalTitle",
                    (entry."WorkId" IS NOT NULL) AS "IsWatchlisted",
                    work."ReleaseYear"::integer AS "ReleaseYear",
                    coalesce(visible."Overview", work."Overview") AS "Overview",
                    coalesce(facts."PosterUrl", work."ImageUrl") AS "PosterUrl",
                    coalesce(facts."BackdropUrl", work."BackdropUrl") AS "BackdropUrl",
                    (
                        SELECT
                            'https://app.plex.tv/desktop/#!/server/' || provider."ExternalId" || '/details?key=%2Flibrary%2Fmetadata%2F' || plex."Value"
                        FROM
                            "WorkExternalIdentities" AS plex
                            JOIN "Providers" AS provider ON provider."Key" = 'plex' AND provider."IsEnabled" AND provider."ExternalId" IS NOT NULL
                        WHERE
                            plex."WorkId" = work."Id"
                            AND plex."Namespace" = 'plex'
                    ) AS "PlexUrl",
                    ARRAY(
                        SELECT DISTINCT
                            platform."Name"
                        FROM
                            "MediaAssets" AS asset
                            JOIN "GameReleases" AS release ON release."WorkVersionId" = asset."WorkVersionId"
                            JOIN "GamePlatforms" AS platform ON platform."Id" = release."GamePlatformId"
                        WHERE
                            asset."WorkId" = work."Id"
                            AND EXISTS (SELECT 1 FROM "StoredFiles" AS file WHERE file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL)
                        ORDER BY
                            platform."Name"
                    ) AS "Platforms",
                    franchise."Id" AS "FranchiseId",
                    franchise."Name" AS "FranchiseName",
                    -- A game with listed platforms: one of them is neither here nor already requested. Everything else: nothing here and no running request.
                    CASE WHEN work."MediaTypeId" = 7 AND EXISTS (SELECT 1 FROM "WorkPlatforms" AS listed WHERE listed."WorkId" = work."Id") THEN EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkPlatforms" AS listed
                        WHERE
                            listed."WorkId" = work."Id"
                            AND NOT {{GamePlatformLogic.PlatformIsAvailable}}
                            AND NOT {{GamePlatformLogic.PlatformIsRequested}}
                    ) ELSE NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "AcquisitionRequests" AS open
                        WHERE
                            open."WorkId" = work."Id"
                            AND open."RequestedByProfileId" = @ProfileId
                            AND open."AcquisitionRequestStatusTypeId" BETWEEN 1 AND 5
                    ) AND (work."MediaTypeId" = 2 OR work."MediaSubtypeId" IS NOT DISTINCT FROM 2 OR NOT (EXISTS (
                        SELECT
                            1
                        FROM
                            "MediaAssets" AS asset
                            JOIN "StoredFiles" AS available ON available."MediaAssetId" = asset."Id" AND available."MissingSince" IS NULL
                        WHERE
                            asset."WorkId" = work."Id"
                            AND (work."MediaTypeId" <> 3 OR asset."MediaAssetTypeId" <> 2)
                        -- Ask for this Work alone: without it every file record of the library is read once.
                        OFFSET 0
                    ) OR EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkExternalIdentities" AS plex
                        WHERE
                            plex."WorkId" = work."Id"
                            AND plex."Namespace" = 'plex'
                    ))) END AS "IsRequestable",
                    latest."Id" AS "RequestId",
                    latest."AcquisitionRequestStatusTypeId" AS "RequestStatusTypeId",
                    work."RuntimeMinutes"::integer AS "RuntimeMinutes",
                    facts."Genres",
                    facts."TrailerKey",
                    facts."Studio",
                    acquisition."AvailabilityStateId",
                    availability."AvailableUnits",
                    availability."MonitoredUnits",
                    workProgress."ProgressStateId",
                    workProgress."ProgressPercent",
                    work."Rating",
                    -- A series' rating is TMDB's, also while it is TheTVDB's catalog title; an AniList entry keeps AniList's, every other title its catalog's.
                    CASE
                        WHEN work."Rating" IS NULL THEN NULL
                        WHEN work."CatalogNamespace" = 'anilist' THEN 'anilist'
                        WHEN work."MediaTypeId" = 2 OR work."CatalogNamespace" = 'tvdb' THEN 'tmdb_tv'
                        ELSE work."CatalogNamespace"
                    END AS "RatingSource",
                    work."OriginalTitle",
                    work."ReleasedOn",
                    work."OriginalLanguage",
                    CASE WHEN franchise."Id" IS NOT NULL THEN work."FranchisePosition" END AS "FranchisePosition",
                    -- A catalog title without details yet that a catalog entry can give them to.
                    work."DetailedAt" IS NULL AND EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkExternalIdentities" AS identity
                        WHERE
                            identity."WorkId" = work."Id"
                            AND {{AdminMedia.WorkMetadataQueries.ProviderIdentityCondition}}
                    ) AS "AwaitsDetails",
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkTitles" AS title
                            JOIN "Profiles" AS profile ON profile."Id" = @ProfileId AND profile."UiLocaleId" = title."UiLocaleId"
                        WHERE
                            title."WorkId" = work."Id"
                    ) AS "IsTitleLocalized",
                    ({{AnimeDubLogic.WorkHasGermanDub}}) AS "HasGermanDub",
                    music."AlbumKindId",
                    music."SecondaryKindIds" AS "AlbumSecondaryKindIds",
                    (
                        SELECT
                            min(anilist."Value"::integer)
                        FROM
                            "WorkExternalIdentities" AS anilist
                        WHERE
                            anilist."WorkId" = work."Id"
                            AND anilist."Namespace" = 'anilist'
                            AND anilist."Value" ~ '^[0-9]{1,9}$'
                    ) AS "AniListId",
                    EXISTS (SELECT 1 FROM "WantedItems" AS wanted WHERE wanted."WorkId" = work."Id") AS "IsWanted",
                    coalesce(latest."IsPartial", FALSE) AS "IsRequestPartial"
                FROM
                    "ProfileWorks" AS visible
                    JOIN "Works" AS work ON work."Id" = visible."WorkId"
                    {{WorkCardProjection.Joins}}
                    LEFT JOIN "MusicAlbums" AS music ON music."WorkId" = work."Id"
                    LEFT JOIN "WatchlistEntries" AS entry ON entry."WorkId" = work."Id" AND entry."ProfileId" = @ProfileId
                    LEFT JOIN LATERAL (
                        SELECT
                            (array_agg(fact."Value" ORDER BY fact."IsManual" DESC) FILTER (WHERE fact."FactKey" = 'Poster'))[1] AS "PosterUrl",
                            (array_agg(fact."Value" ORDER BY fact."IsManual" DESC) FILTER (WHERE fact."FactKey" = 'Backdrop'))[1] AS "BackdropUrl",
                            (array_agg(fact."Value" ORDER BY fact."IsManual" DESC) FILTER (WHERE fact."FactKey" = 'Genres'))[1] AS "Genres",
                            (array_agg(fact."Value" ORDER BY fact."IsManual" DESC) FILTER (WHERE fact."FactKey" = 'Trailer'))[1] AS "TrailerKey",
                            (array_agg(fact."Value" ORDER BY fact."IsManual" DESC) FILTER (WHERE fact."FactKey" = 'Studio'))[1] AS "Studio"
                        FROM
                            "WorkMetadataFacts" AS fact
                        WHERE
                            fact."WorkId" = work."Id"
                    ) AS facts ON TRUE
                    LEFT JOIN LATERAL (
                        SELECT
                            request."Id",
                            request."AcquisitionRequestStatusTypeId",
                            request."IsPartial"
                        FROM
                            "AcquisitionRequests" AS request
                        WHERE
                            request."WorkId" = work."Id"
                            AND request."RequestedByProfileId" = @ProfileId
                        -- One that is on its way before one that is over: a title may have several for different seasons.
                        ORDER BY
                            request."AcquisitionRequestStatusTypeId" BETWEEN 1 AND 5 DESC,
                            request."IsPartial",
                            request."CreatedAt" DESC,
                            request."Id" DESC
                        LIMIT 1
                    ) AS latest ON TRUE
                    LEFT JOIN "InstanceModules" AS module ON module."Key" = 'Franchises' AND module."IsEnabled"
                    LEFT JOIN "Franchises" AS franchise ON franchise."Id" = work."FranchiseId" AND module."Key" IS NOT NULL
                WHERE
                    visible."ProfileId" = @ProfileId
                    AND work."Id" = @WorkId;
                """;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            sql.Parameters.Add(LanguageCodes.Aliases);
            var work = await Context.ReadSql.ReadRequiredAsync<WorkDetailsV1>(sql, CancellationToken);
            // Opening a title is the sign its video may be played next.
            if (work.MediaTypeId is MediaType.Movie or MediaType.Series)
            {
                _preparations.Ask(new(SubtitlePreparationKind.Work, work.Id, Auth.ProfileId!.Value));
            }

            return work;
        }
    }

    [ServiceEndpoint("GET", "/api/v1/works/{workId:long}/availability")]
    public sealed class ReadWorkAvailabilityV1 : UserService<ReadWorkAvailabilityParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<WorkAvailabilityV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadWorkAvailabilityParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(ReadWorkAvailabilityParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(ReadWorkAvailabilityParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            // Stored inventory only; storage is never contacted.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    asset."Id",
                    asset."WorkVersionId",
                    asset."MediaAssetTypeId",
                    unit."WorkUnitTypeId",
                    unit."Number" AS "UnitNumber",
                    parent."Number" AS "ParentUnitNumber",
                    files."FileCount",
                    files."SizeBytes",
                    files."DurationMs",
                    files."IsAvailable",
                    tracks."Height",
                    tracks."AudioLanguages",
                    tracks."SubtitleLanguages",
                    CASE WHEN progress."ProgressPositionTypeId" = 1 AND unit."WorkUnitTypeId" IS DISTINCT FROM 5 THEN progress."PositionMs" END AS "ResumePositionMs",
                    coalesce(progress."IsCompleted", FALSE) AS "IsCompleted",
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "GameReleases" AS release
                            JOIN "GamePlatforms" AS platform ON platform."Id" = release."GamePlatformId"
                        WHERE
                            release."WorkVersionId" = asset."WorkVersionId"
                            AND asset."MediaAssetTypeId" = 5
                            AND platform."IgdbId" = ANY(@EmulatedPlatforms)
                    ) AS "IsEmulated",
                    (
                        SELECT
                            unitGroup."Name"
                        FROM
                            "WorkUnitGroups" AS unitGroup
                            JOIN "InstanceModules" AS module ON module."Key" = 'UnitGroups' AND module."IsEnabled"
                        WHERE
                            unitGroup."WorkId" = asset."WorkId"
                            AND (section."ParentNumber", section."Number") >= (coalesce(unitGroup."FirstParentNumber", 0), unitGroup."FirstNumber")
                            AND (section."ParentNumber", section."Number") <= (coalesce(unitGroup."LastParentNumber", 0), unitGroup."LastNumber")
                        LIMIT 1
                    ) AS "GroupName",
                    unit."Title" AS "UnitTitle",
                    unit."Id" AS "WorkUnitId",
                    coalesce(progress."ProgressPositionTypeId" IN (1, 2), FALSE) AS "HasProgress",
                    version."WorkEditionId",
                    gamePlatform."Name" AS "PlatformName",
                    unit."ImageUrl" AS "UnitImageUrl",
                    unit."DiscNumber"::integer AS "DiscNumber"
                FROM
                    "MediaAssets" AS asset
                    JOIN "WorkVersions" AS version ON version."Id" = asset."WorkVersionId"
                    LEFT JOIN LATERAL (
                        SELECT
                            platform."Name"
                        FROM
                            "GameReleases" AS release
                            JOIN "GamePlatforms" AS platform ON platform."Id" = release."GamePlatformId"
                        WHERE
                            release."WorkVersionId" = asset."WorkVersionId"
                            AND asset."MediaAssetTypeId" = 5
                        LIMIT 1
                    ) AS gamePlatform ON TRUE
                    LEFT JOIN "WorkUnits" AS unit ON unit."Id" = asset."WorkUnitId"
                    LEFT JOIN "WorkUnits" AS parent ON parent."Id" = unit."ParentWorkUnitId"
                    CROSS JOIN LATERAL (
                        SELECT
                            CASE WHEN unit."WorkUnitTypeId" = 4 THEN 0 ELSE coalesce(parent."Number", 0) END AS "ParentNumber",
                            CASE WHEN unit."WorkUnitTypeId" = 4 THEN parent."Number" ELSE unit."Number" END AS "Number"
                    ) AS section
                    LEFT JOIN "MediaProgress" AS progress ON progress."ProfileId" = @ProfileId
                        AND progress."WorkId" = asset."WorkId"
                        AND progress."WorkUnitId" IS NOT DISTINCT FROM asset."WorkUnitId"
                    CROSS JOIN LATERAL (
                        SELECT
                            count(*) AS "FileCount",
                            sum(file."SizeBytes")::bigint AS "SizeBytes",
                            max(file."DurationMs") AS "DurationMs",
                            coalesce(bool_or(file."MissingSince" IS NULL) FILTER (WHERE NOT file."IsSubtitle"), FALSE) AS "IsAvailable"
                        FROM
                            "StoredFiles" AS file
                        WHERE
                            file."MediaAssetId" = asset."Id"
                    ) AS files
                    CROSS JOIN LATERAL (
                        SELECT
                            max(track."Height") FILTER (WHERE track."MediaTrackTypeId" = 1) AS "Height",
                            coalesce(array_agg(DISTINCT track."Language") FILTER (WHERE track."MediaTrackTypeId" = 2 AND track."Language" IS NOT NULL), '{}') AS "AudioLanguages",
                            coalesce(array_agg(DISTINCT track."Language") FILTER (WHERE track."MediaTrackTypeId" = 3 AND track."Language" IS NOT NULL), '{}') AS "SubtitleLanguages"
                        FROM
                            "StoredFiles" AS file
                            JOIN "MediaTracks" AS track ON track."StoredFileId" = file."Id"
                        WHERE
                            file."MediaAssetId" = asset."Id"
                    ) AS tracks
                WHERE
                    asset."WorkId" = @WorkId
                    AND files."FileCount" > 0
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."ProfileId" = @ProfileId AND visible."WorkId" = @WorkId)
                ORDER BY
                    parent."Number" NULLS FIRST,
                    unit."Number" NULLS FIRST,
                    -- A book's e-book before its audiobook, so that reading is what the page opens first.
                    asset."MediaAssetTypeId" = 2,
                    asset."WorkVersionId",
                    asset."Id"
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Parameters.Add(new WorkParametersV1(Parameters.WorkId));
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            sql.Parameters.Add(new EmulatedPlatformsData(GameRomMatching.EmulatedPlatforms));
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<WorkAvailabilityV1>(sql, CancellationToken);
        }
    }

    // The tracks of an album that no file is here for, so the album page can list what is missing as Lidarr does. Stored metadata only; storage is never contacted.
    [ServiceEndpoint("GET", "/api/v1/works/{workId:long}/missing-tracks")]
    public sealed class ReadWorkMissingTracksV1 : UserService<WorkParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<WorkMissingTrackV1>>()];
        protected override ModuleRequirement GetInstanceModules(WorkParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(WorkParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    unit."Id" AS "WorkUnitId",
                    unit."Number",
                    unit."DiscNumber"::integer AS "DiscNumber",
                    unit."Title",
                    unit."DurationMs"
                FROM
                    "WorkUnits" AS unit
                WHERE
                    unit."WorkId" = @WorkId
                    AND unit."WorkUnitTypeId" = 5
                    -- A song kept behind the edition (MusicEditionLogic.LeftOverNumber) is not missing.
                    AND unit."Number" <= 1000
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "MediaAssets" AS asset
                            JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id"
                        WHERE
                            asset."WorkUnitId" = unit."Id"
                    )
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."ProfileId" = @ProfileId AND visible."WorkId" = @WorkId)
                ORDER BY
                    unit."DiscNumber" NULLS FIRST,
                    unit."Number"
                LIMIT 1000;
                """;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            return new BaseDataList<WorkMissingTrackV1>(await Context.ReadSql.ReadListAsync<WorkMissingTrackV1>(sql, CancellationToken));
        }
    }

    [ServiceEndpoint("GET", "/api/v1/works/{workId:long}/editions")]
    public sealed class ReadWorkEditionsV1 : UserService<WorkParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<WorkEditionV1>>()];
        protected override ModuleRequirement GetInstanceModules(WorkParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(WorkParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // The editions of the Work with the files of each that are really there.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    edition."Id",
                    edition."Name",
                    edition."Title",
                    edition."LanguageCode",
                    edition."EditionFormatId",
                    edition."Publisher",
                    edition."ReleaseYear"::integer AS "ReleaseYear",
                    files."FileCount",
                    files."FileCount" > 0 AS "IsAvailable"
                FROM
                    "WorkEditions" AS edition
                    CROSS JOIN LATERAL (
                        SELECT
                            count(file."Id") AS "FileCount"
                        FROM
                            "WorkVersions" AS version
                            JOIN "MediaAssets" AS asset ON asset."WorkVersionId" = version."Id"
                            JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                        WHERE
                            version."WorkEditionId" = edition."Id"
                    ) AS files
                WHERE
                    edition."WorkId" = @WorkId
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."ProfileId" = @ProfileId AND visible."WorkId" = edition."WorkId")
                ORDER BY
                    edition."Id";
                """;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            return new BaseDataList<WorkEditionV1>(await Context.ReadSql.ReadListAsync<WorkEditionV1>(sql, CancellationToken));
        }
    }

    [ServiceEndpoint("GET", "/api/v1/people/{personId:long}")]
    public sealed class ReadPersonV1 : UserService<PersonParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PersonV1>()];
        protected override ModuleRequirement GetInstanceModules(PersonParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(PersonParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    person."Id",
                    person."Name",
                    person."ImageUrl"
                FROM
                    "People" AS person
                WHERE
                    person."Id" = @PersonId;
                """;
            sql.Parameters.Add(Parameters);
            return await Context.ReadSql.ReadOptionalAsync<PersonV1>(sql, CancellationToken) ?? throw new KeyNotFoundException("The person was not found.");
        }
    }

    [ServiceEndpoint("GET", "/api/v1/people/{personId:long}/works")]
    public sealed class ReadPersonWorksV1 : UserService<ReadPersonWorksParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<LibraryItemV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadPersonWorksParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(ReadPersonWorksParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(ReadPersonWorksParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            // Everything the profile may see that credits the person, for the Work or one of its units, oldest first.
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                SELECT
                    {{WorkCardProjection.Columns}},
                    entry."WorkId" IS NOT NULL AS "IsWatchlisted"
                FROM
                    -- Driven by the person's credits: walking every Work and testing the credit last ran into the statement timeout on a large catalog.
                    unnest(ARRAY(SELECT DISTINCT credit."WorkId" FROM "WorkPeople" AS credit WHERE credit."PersonId" = @PersonId)) AS credited ("Id")
                    -- OFFSET 0 keeps the index lookup per credited title.
                    CROSS JOIN LATERAL (SELECT * FROM "Works" AS one WHERE one."Id" = credited."Id" OFFSET 0) AS work
                    JOIN LATERAL (
                        SELECT
                            profileWork."Title",
                            profileWork."MediaSubtypeId",
                            profileWork."IsHidden"
                        FROM
                            "ProfileWorks" AS profileWork
                        WHERE
                            profileWork."ProfileId" = @ProfileId
                            AND profileWork."WorkId" = work."Id"
                        -- Keep the profile view parameterized by the selected Work, not built for every Work.
                        OFFSET 0
                    ) AS visible ON TRUE
                    {{WorkCardProjection.Joins}}
                    LEFT JOIN "WatchlistEntries" AS entry ON entry."WorkId" = work."Id" AND entry."ProfileId" = @ProfileId
                WHERE
                    NOT visible."IsHidden"
                ORDER BY
                    work."ReleaseYear" NULLS LAST,
                    visible."Title",
                    work."Id"
                LIMIT @PageSize
                OFFSET @Offset;
                """;
            sql.Parameters.Add(new PersonParametersV1(Parameters.PersonId));
            sql.Parameters.Add(LanguageCodes.Aliases);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            sql.DisableJit = true;
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<LibraryItemV1>(sql, CancellationToken);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/watchlist")]
    public sealed class ReadWatchlistV1 : UserService<ReadWatchlistParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<LibraryItemV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadWatchlistParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(ReadWatchlistParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(ReadWatchlistParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            // One profile-scoped page: the order is decided over the favorites, the card projection runs for the page alone.
            var orderBy = Parameters.LibrarySortTypeId switch
            {
                LibrarySortType.Year => "work.\"ReleaseYear\" DESC NULLS LAST, visible.\"Title\", work.\"Id\"",
                LibrarySortType.Progress => "workProgress.\"ProgressPercent\" DESC NULLS LAST, visible.\"Title\", work.\"Id\"",
                LibrarySortType.Title => "visible.\"Title\", work.\"Id\"",
                LibrarySortType.Rating => "work.\"Rating\" DESC NULLS LAST, visible.\"Title\", work.\"Id\"",
                _ => "entry.\"CreatedAt\" DESC NULLS LAST, visible.\"Title\", work.\"Id\""
            };
            var sql = new SqlStatement();
            sql.Statement = WorkCardProjection.Page(
                $$"""
                SELECT
                    work."Id"
                {{Candidates(Parameters, Parameters.LibrarySortTypeId == LibrarySortType.Progress || Parameters.ProgressStateId is not null)}}
                ORDER BY
                    {{orderBy}}
                LIMIT @PageSize
                OFFSET @Offset
                """,
                "TRUE", Parameters.IncludeDetails);
            Bind(sql, Parameters, Auth.ProfileId!.Value);
            sql.DisableJit = true;
            // The favorites of one profile are few: a search or a filter reads the same rows by the same way.
            sql.KeepsPlan = true;
            sql.Page = Page;
            return await Context.ReadSql.ReadPageAsync<LibraryItemV1>(sql, CancellationToken);
        }

        // The favorites of the profile that pass the filters: what the page is taken from and what is counted.
        internal static string Candidates(ReadWatchlistParametersV1 parameters, bool needsProgress) =>
            $$"""
                FROM
                    "WatchlistEntries" AS entry
                    JOIN "ProfileWorks" AS visible ON visible."ProfileId" = entry."ProfileId" AND visible."WorkId" = entry."WorkId"
                    JOIN "Works" AS work ON work."Id" = entry."WorkId"
                    {{(needsProgress ? WorkCardProjection.PageProgressJoin : "")}}
                WHERE
                    entry."ProfileId" = @ProfileId
                    AND NOT visible."IsHidden"
                    -- The profile's view is read for the favorites' ids alone, never for the catalog.
                    AND visible."WorkId" = ANY(ARRAY(SELECT favorite."WorkId" FROM "WatchlistEntries" AS favorite WHERE favorite."ProfileId" = @ProfileId))
                    AND (
                        cardinality(@MediaTypeIds::smallint[]) + cardinality(@MediaSubtypeIds::smallint[]) = 0
                        OR visible."MediaSubtypeId" IS NULL AND visible."MediaTypeId" = ANY(@MediaTypeIds::smallint[])
                        OR visible."MediaSubtypeId" = ANY(@MediaSubtypeIds::smallint[])
                    )
                    AND (@ReleaseYearFrom::integer IS NULL OR work."ReleaseYear" >= @ReleaseYearFrom)
                    AND (@ReleaseYearTo::integer IS NULL OR work."ReleaseYear" <= @ReleaseYearTo)
                    {{(parameters.ProgressStateId is null ? "" : "AND workProgress.\"ProgressStateId\" = @ProgressStateId")}}
                    AND (@Query::text IS NULL OR EXISTS (
                        SELECT 1 FROM "WorkTitles" AS title WHERE title."WorkId" = work."Id"
                            AND title."Title" ILIKE '%' || replace(replace(replace(@Query, '\', '\\'), '%', '\%'), '_', '\_') || '%'
                    ))
                    {{WorkCardFilters.Where(parameters.Genres, parameters.ExcludedGenres, parameters.AudioLanguages, parameters.SubtitleLanguages, parameters.MinimumRating)}}
                    {{WorkCardFilters.Availability(parameters.AvailabilityTypeIds)}}
                """;

        internal static void Bind(SqlStatement sql, ReadWatchlistParametersV1 parameters, long profileId)
        {
            sql.Parameters.Add(new WorkListFilterData(parameters.MediaTypeIds, parameters.MediaSubtypeIds, parameters.ReleaseYearFrom, parameters.ReleaseYearTo, parameters.ProgressStateId, parameters.LibrarySortTypeId,
                string.IsNullOrWhiteSpace(parameters.Query) ? null : parameters.Query.Trim()));
            sql.Parameters.Add(new WorkFactFilterData(parameters.Genres, parameters.ExcludedGenres, parameters.AudioLanguages, parameters.SubtitleLanguages, parameters.MinimumRating));
            sql.Parameters.Add(LanguageCodes.Aliases);
            sql.Parameters.Add(new ProfileParameters(profileId));
        }
    }

    [ServiceEndpoint("GET", "/api/v1/watchlist/count")]
    public sealed class ReadWatchlistCountV1 : UserService<ReadWatchlistParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<WatchlistCountV1>()];
        protected override ModuleRequirement GetInstanceModules(ReadWatchlistParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(ReadWatchlistParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // The favorites the profile can open that pass the filters of a list; its page, order and details do not count.
            var needsProgress = Parameters.ProgressStateId is not null;
            var sql = new SqlStatement();
            sql.Statement = (needsProgress ? "WITH \"UnitProgressCounts\" AS MATERIALIZED (" + WorkCardProjection.ProgressCounts + ")\n" : "") +
                "SELECT count(*)::integer AS \"Total\"\n" + ReadWatchlistV1.Candidates(Parameters, needsProgress);
            ReadWatchlistV1.Bind(sql, Parameters, Auth.ProfileId!.Value);
            sql.DisableJit = true;
            return await Context.ReadSql.ReadRequiredAsync<WatchlistCountV1>(sql, CancellationToken);
        }
    }

    [ServiceEndpoint("PUT", "/api/v1/watchlist/{workId:long}")]
    public sealed class UpdateWatchlistV1 : UserService<WorkParametersV1, UpdateWatchlistDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(WorkParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(WorkParametersV1 parameters, Type resultType) => new("profile.watchlist.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            await Context.UpdateWatchlistAsync(new WatchlistData(Auth.ProfileId!.Value, Parameters.WorkId), Data.IsWatchlisted, CancellationToken);
            return new UpdateResult(true);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/works/{workId:long}/credits")]
    public sealed class ReadWorkCreditsV1 : UserService<WorkParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<WorkCreditV1>>()];
        protected override ModuleRequirement GetInstanceModules(WorkParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(WorkParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // The Work's own people by role, each in the provider's order; a unit's or an edition's people stay with it.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    person."Id" AS "PersonId",
                    person."Name",
                    credit."PersonRoleId",
                    credit."Credit",
                    person."ImageUrl"
                FROM
                    "WorkPeople" AS credit
                    JOIN "People" AS person ON person."Id" = credit."PersonId"
                WHERE
                    credit."WorkId" = @WorkId
                    AND credit."WorkUnitId" IS NULL
                    AND credit."WorkEditionId" IS NULL
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."ProfileId" = @ProfileId AND visible."WorkId" = @WorkId)
                ORDER BY
                    credit."PersonRoleId",
                    credit."Position";
                """;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            return new BaseDataList<WorkCreditV1>(await Context.ReadSql.ReadListAsync<WorkCreditV1>(sql, CancellationToken));
        }
    }

    [ServiceEndpoint("GET", "/api/v1/works/{workId:long}/seasons")]
    public sealed class ReadWorkSeasonsV1 : UserService<WorkParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<WorkSeasonV1>>()];
        protected override ModuleRequirement GetInstanceModules(WorkParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(WorkParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // Specials after the numbered seasons; an episode counts as here when a video of it has a present file.
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                SELECT
                    season."Number"::integer AS "SeasonNumber",
                    season."Title",
                    season."ImageUrl",
                    extract(year FROM season."ReleasedOn")::integer AS "ReleaseYear",
                    count(episode."Id")::integer AS "EpisodeCount",
                    (count(episode."Id") FILTER (WHERE EXISTS (
                        SELECT
                            1
                        FROM
                            "MediaAssets" AS asset
                            JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id"
                        WHERE
                            asset."WorkId" = season."WorkId"
                            AND asset."WorkUnitId" = episode."Id"
                            AND asset."MediaAssetTypeId" = 1
                            AND file."MissingSince" IS NULL
                            AND NOT file."IsSubtitle"
                    )))::integer AS "AvailableCount",
                    season."Id",
                    count(watched."Id")::integer AS "WatchedCount",
                    -- Not here, not looked for and not asked for by this profile: what a request for the season would bring.
                    (count(episode."Id") FILTER (WHERE NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "MediaAssets" AS asset
                            JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id"
                        WHERE
                            asset."WorkId" = season."WorkId"
                            AND asset."WorkUnitId" = episode."Id"
                            AND asset."MediaAssetTypeId" = 1
                            AND file."MissingSince" IS NULL
                            AND NOT file."IsSubtitle"
                    ) AND NOT {{RequestUnitLogic.EpisodeIsAsked}}))::integer AS "OpenCount"
                FROM
                    "WorkUnits" AS season
                    LEFT JOIN "WorkUnits" AS episode ON episode."ParentWorkUnitId" = season."Id" AND episode."WorkUnitTypeId" = 2
                    LEFT JOIN "MediaProgress" AS watched ON watched."ProfileId" = @ProfileId
                        AND watched."WorkId" = season."WorkId"
                        AND watched."WorkUnitId" = episode."Id"
                        AND watched."IsCompleted"
                WHERE
                    season."WorkId" = @WorkId
                    AND season."WorkUnitTypeId" = 1
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."ProfileId" = @ProfileId AND visible."WorkId" = @WorkId)
                GROUP BY
                    season."Id"
                ORDER BY
                    season."Number" = 0,
                    season."Number";
                """;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            return new BaseDataList<WorkSeasonV1>(await Context.ReadSql.ReadListAsync<WorkSeasonV1>(sql, CancellationToken));
        }
    }

    [ServiceEndpoint("GET", "/api/v1/works/{workId:long}/seasons/{seasonNumber:int}/episodes")]
    public sealed class ReadWorkEpisodesV1 : UserService<ReadWorkEpisodesParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<WorkEpisodeV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadWorkEpisodesParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(ReadWorkEpisodesParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // Here when a video has a present file; requested while its target searches it; not yet aired episodes are upcoming.
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                SELECT
                    episode."Id",
                    season."Number"::integer AS "SeasonNumber",
                    episode."Number",
                    episode."Title",
                    episode."Overview",
                    episode."ImageUrl",
                    episode."RuntimeMinutes"::integer AS "RuntimeMinutes",
                    episode."ReleasedOn",
                    playable."Id" AS "MediaAssetId",
                    CASE WHEN progress."ProgressPositionTypeId" = 1 THEN progress."PositionMs" END AS "ResumePositionMs",
                    playable."DurationMs",
                    coalesce(progress."IsCompleted", FALSE) AS "IsCompleted",
                    CASE
                        WHEN playable."Id" IS NOT NULL THEN 3
                        WHEN episode."IsMonitored" AND EXISTS (SELECT 1 FROM "WantedItems" AS wanted WHERE wanted."WorkId" = episode."WorkId" AND NOT wanted."IsPaused") THEN 2
                        ELSE 1
                    END::smallint AS "MediaStateTypeId",
                    coalesce(episode."ReleasedOn" > current_date, FALSE) AS "IsUpcoming",
                    (
                        SELECT
                            unitGroup."Name"
                        FROM
                            "WorkUnitGroups" AS unitGroup
                            JOIN "InstanceModules" AS module ON module."Key" = 'UnitGroups' AND module."IsEnabled"
                        WHERE
                            unitGroup."WorkId" = episode."WorkId"
                            AND (season."Number", episode."Number") >= (coalesce(unitGroup."FirstParentNumber", 0), unitGroup."FirstNumber")
                            AND (season."Number", episode."Number") <= (coalesce(unitGroup."LastParentNumber", 0), unitGroup."LastNumber")
                        LIMIT 1
                    ) AS "GroupName",
                    ARRAY(
                        SELECT DISTINCT
                            code
                        FROM
                            "StoredFiles" AS spoken
                            CROSS JOIN LATERAL unnest(spoken."AudioLanguageCodes") AS code
                        WHERE
                            spoken."MediaAssetId" = playable."Id"
                            AND spoken."MissingSince" IS NULL
                        ORDER BY
                            code
                    ) AS "AudioLanguages",
                    ARRAY(
                        SELECT DISTINCT
                            code
                        FROM
                            "StoredFiles" AS written
                            CROSS JOIN LATERAL unnest(written."SubtitleLanguageCodes") AS code
                        WHERE
                            written."MediaAssetId" = playable."Id"
                            AND written."MissingSince" IS NULL
                        ORDER BY
                            code
                    ) AS "SubtitleLanguages",
                    {{RequestUnitLogic.EpisodeIsAsked}} AS "IsAsked"
                FROM
                    "WorkUnits" AS episode
                    JOIN "WorkUnits" AS season ON season."Id" = episode."ParentWorkUnitId"
                    LEFT JOIN LATERAL (
                        SELECT
                            asset."Id",
                            max(file."DurationMs") AS "DurationMs"
                        FROM
                            "MediaAssets" AS asset
                            JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                        WHERE
                            asset."WorkId" = episode."WorkId"
                            AND asset."WorkUnitId" = episode."Id"
                            AND asset."MediaAssetTypeId" = 1
                        GROUP BY
                            asset."Id"
                        ORDER BY
                            {{PreferredAssetOrder.Key("asset")}} DESC,
                            asset."Id"
                        LIMIT 1
                    ) AS playable ON TRUE
                    LEFT JOIN "MediaProgress" AS progress ON progress."ProfileId" = @ProfileId
                        AND progress."WorkId" = episode."WorkId"
                        AND progress."WorkUnitId" = episode."Id"
                WHERE
                    episode."WorkId" = @WorkId
                    AND episode."WorkUnitTypeId" = 2
                    AND season."Number" = @SeasonNumber
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."ProfileId" = @ProfileId AND visible."WorkId" = @WorkId)
                ORDER BY
                    episode."Number";
                """;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            sql.Parameters.Add(LanguageCodes.Aliases);
            return new BaseDataList<WorkEpisodeV1>(await Context.ReadSql.ReadListAsync<WorkEpisodeV1>(sql, CancellationToken));
        }
    }
}
