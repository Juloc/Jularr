using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Playback.V1;
using Jularr.Backend.Logic.Media;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Jularr.Backend.Service.User.Library.V1
{
    [ServiceEndpoint("GET", "/api/v1/library")]
    public sealed class ReadLibraryV1 : UserService<ReadLibraryParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<LibraryItemV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadLibraryParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(ReadLibraryParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(ReadLibraryParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override Task<IServiceOutput> OnRead() => ReadAsync(Context.ReadSql, Parameters, Auth.ProfileId!.Value, Page, false, CancellationToken);

        // The page everybody opens: what is there, the newest first, at most narrowed to a medium.
        private static bool IsNewest(ReadLibraryParametersV1 parameters) =>
            parameters is { LibrarySortTypeId: LibrarySortType.RecentlyAdded, AvailabilityTypeIds: [LibraryAvailabilityType.Available], Query: null, ReleaseYearFrom: null, ReleaseYearTo: null,
                ProgressStateId: null, MinimumRating: null, Genres.Length: 0, ExcludedGenres.Length: 0, AudioLanguages.Length: 0, SubtitleLanguages.Length: 0 };

        // The same titles in the same order as the general read, walked from the newest: whether the profile sees a title is asked until the page is full and not for the whole library, and its
        // title, which only orders titles added at the same moment, is read for the page alone.
        private const string Newest =
            """
            SELECT
                newest."Id"
            FROM
                (
                    SELECT
                        present."WorkId" AS "Id",
                        present."AddedAt"
                    FROM
                        (
                            SELECT
                                asset."WorkId",
                                max(file."CreatedAt") AS "AddedAt"
                            FROM
                                "MediaAssets" AS asset
                                JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                            GROUP BY
                                asset."WorkId"
                            ORDER BY
                                "AddedAt" DESC
                        ) AS present
                        JOIN LATERAL (
                            SELECT
                                1
                            FROM
                                "ProfileWorks" AS visible
                            WHERE
                                visible."ProfileId" = @ProfileId
                                AND visible."WorkId" = present."WorkId"
                                AND NOT visible."IsHidden"
                                AND (cardinality(@MediaTypeIds::smallint[]) + cardinality(@MediaSubtypeIds::smallint[]) = 0
                                    OR visible."MediaSubtypeId" IS NULL AND visible."MediaTypeId" = ANY(@MediaTypeIds::smallint[])
                                    OR visible."MediaSubtypeId" = ANY(@MediaSubtypeIds::smallint[]))
                            OFFSET 0
                        ) AS passes ON TRUE
                    ORDER BY
                        present."AddedAt" DESC
                    FETCH FIRST (@Offset + @PageSize) ROWS WITH TIES
                ) AS newest
                JOIN LATERAL (
                    SELECT
                        visible."Title"
                    FROM
                        "ProfileWorks" AS visible
                    WHERE
                        visible."ProfileId" = @ProfileId
                        AND visible."WorkId" = newest."Id"
                    OFFSET 0
                ) AS named ON TRUE
            ORDER BY
                newest."AddedAt" DESC,
                named."Title",
                newest."Id"
            LIMIT @PageSize
            OFFSET @Offset
            """;

        internal static async Task<IServiceOutput> ReadAsync(SqlContext.SqlReadCommands readSql, ReadLibraryParametersV1 parameters, long profileId, PageRequest? page, bool options, CancellationToken cancellationToken)
        {
            // Cards and filter options share the same visibility and availability boundary.
            var scope = """
                -- The present files are read once: their Works pass the filter and carry the day they were added.
                WITH available AS MATERIALIZED (
                    SELECT
                        asset."WorkId",
                        max(file."CreatedAt") AS "AddedAt"
                    FROM
                        "MediaAssets" AS asset
                        JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                    GROUP BY
                        asset."WorkId"
                )
                SELECT
                    work."Id",
                    visible."Title",
                    work."ReleaseYear",
                    work."Rating",
                    available."AddedAt"
                FROM
                    "ProfileWorks" AS visible
                    JOIN "Works" AS work ON work."Id" = visible."WorkId"
                    LEFT JOIN available ON available."WorkId" = work."Id"
                WHERE
                    visible."ProfileId" = @ProfileId
                    AND NOT visible."IsHidden"
                    -- Only Works with a present file or an open request can pass, so the profile's view is read for those ids alone, never for the catalog.
                    AND visible."WorkId" = ANY(ARRAY(
                        SELECT
                            present."WorkId"
                        FROM
                            available AS present
                        WHERE
                            1 = ANY(@AvailabilityTypeIds::smallint[])
                        UNION
                        SELECT
                            request."WorkId"
                        FROM
                            "AcquisitionRequests" AS request
                        WHERE
                            request."AcquisitionRequestStatusTypeId" BETWEEN 1 AND 5
                            AND (2 = ANY(@AvailabilityTypeIds::smallint[]) AND request."RequestedByProfileId" = @ProfileId
                                OR 3 = ANY(@AvailabilityTypeIds::smallint[]) AND request."RequestedByProfileId" IS DISTINCT FROM @ProfileId)
                    ))
                    AND (
                        1 = ANY(@AvailabilityTypeIds::smallint[]) AND available."AddedAt" IS NOT NULL
                        OR EXISTS (
                            SELECT 1 FROM "AcquisitionRequests" AS request
                            WHERE request."WorkId" = work."Id" AND request."AcquisitionRequestStatusTypeId" BETWEEN 1 AND 5
                                AND (2 = ANY(@AvailabilityTypeIds::smallint[]) AND request."RequestedByProfileId" = @ProfileId
                                    OR 3 = ANY(@AvailabilityTypeIds::smallint[]) AND request."RequestedByProfileId" IS DISTINCT FROM @ProfileId)
                        )
                    )
                    AND (cardinality(@MediaTypeIds::smallint[]) + cardinality(@MediaSubtypeIds::smallint[]) = 0
                        OR visible."MediaSubtypeId" IS NULL AND visible."MediaTypeId" = ANY(@MediaTypeIds::smallint[])
                        OR visible."MediaSubtypeId" = ANY(@MediaSubtypeIds::smallint[]))
                    AND (@ReleaseYearFrom::integer IS NULL OR work."ReleaseYear" >= @ReleaseYearFrom)
                    AND (@ReleaseYearTo::integer IS NULL OR work."ReleaseYear" <= @ReleaseYearTo)
                    AND (@Query::text IS NULL OR EXISTS (
                        SELECT 1 FROM "WorkTitles" AS title WHERE title."WorkId" = work."Id"
                            AND title."Title" ILIKE '%' || replace(replace(replace(@Query, '\', '\\'), '%', '\%'), '_', '\_') || '%'
                    ))
                """;

            var sql = new SqlStatement();
            sql.Parameters.Add(new LibraryPageFilterData(parameters.MediaTypeIds, parameters.MediaSubtypeIds, parameters.ReleaseYearFrom, parameters.ReleaseYearTo,
                parameters.Query, parameters.AvailabilityTypeIds, parameters.ProgressStateId));
            sql.Parameters.Add(new WorkFactFilterData(parameters.Genres, parameters.ExcludedGenres, parameters.AudioLanguages, parameters.SubtitleLanguages, parameters.MinimumRating));
            sql.Parameters.Add(new ProfileParameters(profileId));
            sql.Parameters.Add(LanguageCodes.Aliases);
            sql.DisableJit = true;
            if (options)
            {
                sql.Statement = $$"""
                WITH scoped AS MATERIALIZED ({{scope}}), tracks AS MATERIALIZED (
                    SELECT
                        track."Language",
                        track."MediaTrackTypeId"
                    FROM
                        ({{WorkCardFilters.Tracks}}) AS track
                        JOIN scoped AS work ON work."Id" = track."WorkId"
                )
                SELECT
                    ARRAY(SELECT DISTINCT genre."Genre" FROM scoped AS work CROSS JOIN LATERAL ({{WorkCardFilters.Genres}}) AS genre ORDER BY genre."Genre" LIMIT 100) AS "Genres",
                    ARRAY(SELECT DISTINCT "Language" FROM tracks WHERE "MediaTrackTypeId" = 2 ORDER BY "Language") AS "AudioLanguages",
                    ARRAY(SELECT DISTINCT "Language" FROM tracks WHERE "MediaTrackTypeId" = 3 ORDER BY "Language") AS "SubtitleLanguages"
                """;
                return await readSql.ReadRequiredAsync<LibraryFilterOptionsV1>(sql, cancellationToken);
            }
            var orderBy = parameters.LibrarySortTypeId switch
            {
                LibrarySortType.Year => "work.\"ReleaseYear\" DESC NULLS LAST, work.\"Title\", work.\"Id\"",
                LibrarySortType.Progress => "workProgress.\"ProgressPercent\" DESC NULLS LAST, work.\"Title\", work.\"Id\"",
                LibrarySortType.Title => "work.\"Title\", work.\"Id\"",
                LibrarySortType.Rating => "work.\"Rating\" DESC NULLS LAST, work.\"Title\", work.\"Id\"",
                _ => "work.\"AddedAt\" DESC NULLS LAST, work.\"Title\", work.\"Id\""
            };
            var useProgress = parameters.LibrarySortTypeId == LibrarySortType.Progress || parameters.ProgressStateId is not null;

            sql.KeepsPlan = IsNewest(parameters);
            sql.Statement = WorkCardProjection.Page(sql.KeepsPlan ? Newest :
                $$"""
                SELECT
                    work."Id"
                FROM
                    ({{scope}}) AS work
                    {{(useProgress ? WorkCardProjection.PageProgressJoin : "")}}
                WHERE TRUE
                    {{(parameters.ProgressStateId is null ? "" : "AND workProgress.\"ProgressStateId\" = @ProgressStateId")}}
                    {{WorkCardFilters.Where(parameters.Genres, parameters.ExcludedGenres, parameters.AudioLanguages, parameters.SubtitleLanguages, parameters.MinimumRating)}}
                ORDER BY
                    {{orderBy}}
                LIMIT @PageSize
                OFFSET @Offset
                """,
                """
                EXISTS (SELECT 1 FROM "WatchlistEntries" AS entry WHERE entry."WorkId" = work."Id" AND entry."ProfileId" = @ProfileId)
                """, parameters.IncludeDetails);
            sql.Page = page;

            return await readSql.ReadPageAsync<LibraryItemV1>(sql, cancellationToken);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/library/filter-options")]
    public sealed class ReadLibraryFilterOptionsV1 : UserService<ReadLibraryParametersV1>
    {
        // The choices read every title of the library and stand on every visit of a page, so they are kept in memory per profile and medium: an older answer is given at once and read anew
        // behind it. A genre or language that came with a new title is offered from the next visit on.
        private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan Kept = TimeSpan.FromHours(24);
        private readonly IMemoryCache _cache;
        private readonly TimeProvider _time;
        private readonly ILogger<ReadLibraryFilterOptionsV1> _logger;

        internal ReadLibraryFilterOptionsV1(IMemoryCache cache, TimeProvider time, ILogger<ReadLibraryFilterOptionsV1> logger)
        {
            _cache = cache;
            _time = time;
            _logger = logger;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<LibraryFilterOptionsV1>()];
        protected override ModuleRequirement GetInstanceModules(ReadLibraryParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(ReadLibraryParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var (parameters, profileId) = (Parameters, Auth.ProfileId!.Value);
            // Only the choices of a medium are kept; narrowed ones (search, years) are read as asked.
            if (parameters.Query is not null || parameters.ReleaseYearFrom is not null || parameters.ReleaseYearTo is not null)
            {
                return await ReadLibraryV1.ReadAsync(Context.ReadSql, parameters, profileId, null, true, CancellationToken);
            }

            var key = $"library.options.{profileId}.{string.Join(',', parameters.MediaTypeIds)}.{string.Join(',', parameters.MediaSubtypeIds)}.{string.Join(',', parameters.AvailabilityTypeIds)}";
            if (_cache.TryGetValue<KeptOptions>(key, out var kept) && kept is not null)
            {
                if (_time.GetUtcNow() - kept.ReadAt >= Fresh && Interlocked.Exchange(ref kept.IsRenewed, 1) == 0)
                {
                    var runtime = Runtime;
                    _ = Task.Run(() => RenewAsync(runtime, key, kept, parameters, profileId), CancellationToken.None);
                }

                return kept.Options;
            }

            var options = (LibraryFilterOptionsV1)await ReadLibraryV1.ReadAsync(Context.ReadSql, parameters, profileId, null, true, CancellationToken);
            Keep(key, options);
            return options;
        }

        private void Keep(string key, LibraryFilterOptionsV1 options) =>
            _cache.Set(key, new KeptOptions(options, _time.GetUtcNow()), new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = Kept, Size = 1 });

        // Behind the answer, with a connection of its own; the caller was checked for the answer already.
        private async Task RenewAsync(ServiceRuntime runtime, string key, KeptOptions kept, ReadLibraryParametersV1 parameters, long profileId)
        {
            try
            {
                await using var sql = runtime.CreateSqlContext();
                await sql.BeginAsync(SqlAccessMode.ReadOnly);
                var options = (LibraryFilterOptionsV1)await ReadLibraryV1.ReadAsync(sql.ReadSql, parameters, profileId, null, true, CancellationToken.None);
                Keep(key, options);
            }
            catch (Exception exception)
            {
                // Nobody awaits it: the kept choices stay and the next visit tries again.
                Volatile.Write(ref kept.IsRenewed, 0);
                _logger.LogInformation("The library's filter choices could not be read anew: {Reason}", exception.Message);
            }
        }

        private sealed class KeptOptions(LibraryFilterOptionsV1 options, DateTimeOffset readAt)
        {
            public int IsRenewed;
            public LibraryFilterOptionsV1 Options { get; } = options;
            public DateTimeOffset ReadAt { get; } = readAt;
        }
    }

    [ServiceEndpoint("GET", "/api/v1/continue")]
    public sealed class ReadContinueV1 : UserService<ReadContinueParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<ContinueItemV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadContinueParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(ReadContinueParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // Started, unfinished items with a file that can be played now, and the next episode after a finished one, one per title: the unit the profile touched last. Set-based over the profile's started Works alone: its view and the assets are never read for the catalog, and no per-item lookup runs.
            var sql = new SqlStatement { DisableJit = true, KeepsPlan = true };
            sql.Statement =
                $$"""
                WITH started AS MATERIALIZED (
                    SELECT
                        progress."Id",
                        progress."WorkId",
                        progress."WorkUnitId",
                        progress."PositionMs",
                        progress."DurationMs",
                        progress."Progression",
                        progress."UpdatedAt"
                    FROM
                        "MediaProgress" AS progress
                    WHERE
                        progress."ProfileId" = @ProfileId
                        AND NOT progress."IsCompleted"
                        AND (progress."PositionMs" > 0 OR progress."Locator" IS NOT NULL)
                        -- A title the profile took out of the row returns with its next progress.
                        AND (progress."ContinueHiddenAt" IS NULL OR progress."UpdatedAt" > progress."ContinueHiddenAt")
                ), finished AS MATERIALIZED (
                    -- The episode of each series the profile finished last: what follows it is the next one to watch.
                    SELECT DISTINCT ON (progress."WorkId")
                        progress."Id",
                        progress."WorkId",
                        progress."UpdatedAt",
                        season."Number" AS "SeasonNumber",
                        unit."Number" AS "UnitNumber"
                    FROM
                        "MediaProgress" AS progress
                        JOIN "WorkUnits" AS unit ON unit."Id" = progress."WorkUnitId" AND unit."WorkUnitTypeId" = 2
                        JOIN "WorkUnits" AS season ON season."Id" = unit."ParentWorkUnitId"
                    WHERE
                        progress."ProfileId" = @ProfileId
                        AND progress."IsCompleted"
                        AND (progress."ContinueHiddenAt" IS NULL OR progress."UpdatedAt" > progress."ContinueHiddenAt")
                    ORDER BY
                        progress."WorkId",
                        progress."UpdatedAt" DESC,
                        progress."Id" DESC
                ), startedWorks AS MATERIALIZED (
                    SELECT
                        visible."WorkId",
                        visible."MediaSubtypeId",
                        visible."Title"
                    FROM
                        "ProfileWorks" AS visible
                    WHERE
                        visible."ProfileId" = @ProfileId
                        AND NOT visible."IsHidden"
                        AND visible."WorkId" = ANY(ARRAY(SELECT started."WorkId" FROM started UNION SELECT finished."WorkId" FROM finished))
                        -- A song is never gone on with here; its queue keeps the place.
                        AND NOT EXISTS (SELECT 1 FROM "Works" AS music WHERE music."Id" = visible."WorkId" AND music."MediaTypeId" = 6)
                ), playable AS MATERIALIZED (
                    SELECT DISTINCT ON (candidate."WorkId", candidate."WorkUnitId")
                        candidate."Id",
                        candidate."WorkId",
                        startedWorks."MediaSubtypeId",
                        startedWorks."Title",
                        candidate."WorkUnitId",
                        candidate."MediaAssetTypeId"
                    FROM
                        startedWorks
                        JOIN "MediaAssets" AS candidate ON candidate."WorkId" = startedWorks."WorkId"
                        JOIN "StoredFiles" AS available ON available."MediaAssetId" = candidate."Id" AND available."MissingSince" IS NULL
                        JOIN "InstanceModules" AS module ON module."Key" = CASE
                            WHEN candidate."MediaAssetTypeId" IN (3, 4) THEN 'Reading'
                            WHEN candidate."MediaAssetTypeId" IN (1, 2) THEN 'Playback'
                        END AND module."IsEnabled"
                    -- The audio of a book is listened to, not read: it keeps its own place (ListeningProgress).
                    WHERE
                        candidate."MediaAssetTypeId" <> 2
                        OR NOT EXISTS (SELECT 1 FROM "Works" AS book WHERE book."Id" = candidate."WorkId" AND book."MediaTypeId" = 3)
                    ORDER BY
                        candidate."WorkId",
                        candidate."WorkUnitId",
                        {{PreferredAssetOrder.Key("candidate")}} DESC,
                        candidate."Id"
                ), playableStarted AS MATERIALIZED (
                    -- A begun unit, or the first unfinished episode after the one finished last (specials left out); the one the profile touched last wins per title.
                    SELECT DISTINCT ON (candidate."WorkId")
                        candidate.*
                    FROM
                        (
                            SELECT
                                progress."Id",
                                progress."WorkId",
                                progress."PositionMs",
                                progress."DurationMs",
                                progress."Progression",
                                progress."UpdatedAt",
                                progress."WorkUnitId",
                                asset."MediaSubtypeId",
                                asset."Title",
                                asset."Id" AS "AssetId",
                                asset."MediaAssetTypeId"
                            FROM
                                started AS progress
                                JOIN playable AS asset ON asset."WorkId" = progress."WorkId" AND coalesce(asset."WorkUnitId", 0) = coalesce(progress."WorkUnitId", 0)
                            UNION ALL
                            (SELECT DISTINCT ON (done."WorkId")
                                done."Id",
                                done."WorkId",
                                begun."PositionMs",
                                begun."DurationMs",
                                begun."Progression",
                                done."UpdatedAt",
                                asset."WorkUnitId",
                                asset."MediaSubtypeId",
                                asset."Title",
                                asset."Id",
                                asset."MediaAssetTypeId"
                            FROM
                                finished AS done
                                JOIN playable AS asset ON asset."WorkId" = done."WorkId"
                                JOIN "WorkUnits" AS unit ON unit."Id" = asset."WorkUnitId" AND unit."WorkUnitTypeId" = 2
                                JOIN "WorkUnits" AS season ON season."Id" = unit."ParentWorkUnitId" AND season."Number" > 0
                                LEFT JOIN started AS begun ON begun."WorkUnitId" = unit."Id"
                            WHERE
                                (season."Number", unit."Number") > (done."SeasonNumber", done."UnitNumber")
                                AND NOT EXISTS (SELECT 1 FROM "MediaProgress" AS seen WHERE seen."ProfileId" = @ProfileId AND seen."WorkUnitId" = unit."Id" AND seen."IsCompleted")
                            ORDER BY
                                done."WorkId",
                                season."Number",
                                unit."Number")
                        ) AS candidate
                    ORDER BY
                        candidate."WorkId",
                        candidate."UpdatedAt" DESC,
                        candidate."Id" DESC
                )
                SELECT
                    progress."WorkId",
                    progress."AssetId" AS "MediaAssetId",
                    work."MediaTypeId",
                    progress."MediaSubtypeId",
                    progress."Title" AS "Title",
                    work."ReleaseYear"::integer AS "ReleaseYear",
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
                    unit."WorkUnitTypeId",
                    unit."Number" AS "UnitNumber",
                    parent."Number" AS "ParentUnitNumber",
                    coalesce(progress."PositionMs", 0) AS "PositionMs",
                    progress."DurationMs",
                    progress."Progression",
                    progress."MediaAssetTypeId",
                    progress."WorkUnitId",
                    EXISTS (SELECT 1 FROM "WatchlistEntries" AS entry WHERE entry."ProfileId" = @ProfileId AND entry."WorkId" = progress."WorkId") AS "IsWatchlisted"
                FROM
                    playableStarted AS progress
                    JOIN "Works" AS work ON work."Id" = progress."WorkId"
                    LEFT JOIN "WorkUnits" AS unit ON unit."Id" = progress."WorkUnitId"
                    LEFT JOIN "WorkUnits" AS parent ON parent."Id" = unit."ParentWorkUnitId"
                WHERE
                    cardinality(@MediaTypeIds::smallint[]) + cardinality(@MediaSubtypeIds::smallint[]) = 0
                    OR progress."MediaSubtypeId" IS NULL AND work."MediaTypeId" = ANY(@MediaTypeIds::smallint[])
                    OR progress."MediaSubtypeId" = ANY(@MediaSubtypeIds::smallint[])
                ORDER BY
                    progress."UpdatedAt" DESC,
                    progress."Id" DESC
                LIMIT 20;
                """;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            sql.Parameters.Add(LanguageCodes.Aliases);
            return new BaseDataList<ContinueItemV1>(await Context.ReadSql.ReadListAsync<ContinueItemV1>(sql, CancellationToken));
        }
    }
}
