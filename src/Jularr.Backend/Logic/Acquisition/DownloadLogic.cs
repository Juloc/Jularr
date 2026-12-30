using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Notification;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Logic.Notification;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Notification;

namespace Jularr.Backend.Logic.Acquisition
{
    internal static class DownloadLogic
    {
        // Failed releases are skipped automatically; interrupted downloads may be retried.
        public const string FailedReasonKey = "download_failed";
        public const string InterruptedReasonKey = "download_interrupted";
        public const string NotAFileReasonKey = "download_not_a_file";

        // A release that failed to download (a web page in place of the file, "usenet_...": incomplete, repair or unpack failed) or that the import threw out ("import_...": no video, wrong series, only extras) is never taken again; an interrupted download may be.
        public const string ReleaseFaultSql = "(release.\"ReasonKey\" IN ('download_failed', 'download_not_a_file') OR release.\"ReasonKey\" LIKE 'import\\_%' OR release.\"ReasonKey\" LIKE 'usenet\\_%')";

        public static Task<WantedTargetData> ReadWantedTargetAsync(this LogicContext ctx, long wantedItemId, CancellationToken ct)
        {
            // Search facts of one target.
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                SELECT
                    wanted."Id" AS "WantedItemId",
                    wanted."IsAudiobook",
                    work."Id" AS "WorkId",
                    work."MediaTypeId",
                    work."MediaSubtypeId",
                    work."CanonicalTitle",
                    work."ReleaseYear"::integer AS "ReleaseYear",
                    (
                        SELECT
                            count(*)::integer
                        FROM
                            "WorkUnits" AS song
                        WHERE
                            song."WorkId" = work."Id"
                            AND song."WorkUnitTypeId" = 5
                            AND song."Number" <= 1000
                    ) AS "TrackCount",
                    ARRAY(
                        SELECT DISTINCT
                            title."Title"
                        FROM
                            "WorkTitles" AS title
                        WHERE
                            title."WorkId" = work."Id"
                            AND title."Title" <> work."CanonicalTitle"
                        ORDER BY
                            title."Title"
                    ) AS "Titles",
                    profile."Id" AS "AcquisitionProfileId",
                    profile."Name" AS "ProfileName",
                    profile."Definition"::text AS "Definition",
                    ARRAY(
                        SELECT
                            release."ReleaseIdentity"
                        FROM
                            "AcquisitionReleases" AS release
                        WHERE
                            release."WantedItemId" = wanted."Id"
                            AND (release."AcquisitionReleaseStatusTypeId" = 4
                                OR (release."AcquisitionReleaseStatusTypeId" = 3 AND {{ReleaseFaultSql}}))
                    ) AS "ReleaseIdentities",
                    ARRAY(
                        SELECT
                            release."ReleaseIdentity"
                        FROM
                            "AcquisitionReleases" AS release
                        WHERE
                            release."WantedItemId" = wanted."Id"
                            AND release."AcquisitionReleaseStatusTypeId" = 2
                    ) AS "ImportedReleaseIdentities",
                    ARRAY(
                        SELECT
                            release."Title"
                        FROM
                            "AcquisitionReleases" AS release
                        WHERE
                            release."WantedItemId" = wanted."Id"
                            AND release."AcquisitionReleaseStatusTypeId" = 2
                    ) AS "ImportedReleaseTitles",
                    wanted."IsPaused",
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "MediaAssets" AS asset
                            JOIN "StoredFiles" AS available ON available."MediaAssetId" = asset."Id" AND available."MissingSince" IS NULL
                        WHERE
                            asset."WorkId" = work."Id"
                            AND (work."MediaTypeId" <> 3 OR (asset."MediaAssetTypeId" = 2) = wanted."IsAudiobook")
                            AND (
                                wanted."GamePlatformId" IS NULL
                                OR EXISTS (
                                    SELECT
                                        1
                                    FROM
                                        "GameReleases" AS game
                                    WHERE
                                        game."WorkVersionId" = asset."WorkVersionId"
                                        AND game."GamePlatformId" = wanted."GamePlatformId"
                                )
                            )
                    ) AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkUnits" AS unit
                        WHERE
                            unit."WorkId" = work."Id"
                            AND unit."IsMonitored" AND (unit."WorkUnitTypeId" = 2 OR unit."WorkUnitTypeId" = 3 AND work."MediaSubtypeId" = 2)
                            AND (unit."ReleasedOn" <= current_date OR unit."WorkUnitTypeId" = 3 AND unit."ReleasedOn" IS NULL)
                            AND NOT EXISTS (
                                SELECT
                                    1
                                FROM
                                    "MediaAssets" AS asset
                                    JOIN "StoredFiles" AS available ON available."MediaAssetId" = asset."Id" AND available."MissingSince" IS NULL
                                WHERE
                                    asset."WorkUnitId" = unit."Id"
                                    AND (work."MediaTypeId" <> 3 OR (asset."MediaAssetTypeId" = 2) = wanted."IsAudiobook")
                            )
                    ) AS "HasMedia",
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "AcquisitionReleases" AS release
                            JOIN "Operations" AS operation ON operation."AcquisitionReleaseId" = release."Id"
                        WHERE
                            release."WantedItemId" = wanted."Id"
                            AND operation."OperationStatusTypeId" IN (1, 2)
                    ) AS "IsDownloading",
                    wanted."SearchCount",
                    ARRAY(
                        SELECT
                            identity."Namespace" || ':' || identity."Value"
                        FROM
                            "WorkExternalIdentities" AS identity
                        WHERE
                            identity."WorkId" = work."Id"
                    ) AS "ExternalIdentities",
                    work."MediaTypeId" = 3 AND work."MediaSubtypeId" IS NULL AND EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkExternalIdentities" AS episode
                        WHERE
                            episode."WorkId" = work."Id"
                            AND episode."Namespace" = 'musicbrainz'
                    ) AS "IsAudioPlayEpisode",
                    (
                        SELECT
                            CASE WHEN count(*) = count(request."AudioEditionFormatId") AND min(request."AudioEditionFormatId") = max(request."AudioEditionFormatId")
                                THEN min(request."AudioEditionFormatId") END
                        FROM
                            "RequestTargets" AS target
                            JOIN "AcquisitionRequests" AS request ON request."Id" = target."AcquisitionRequestId"
                        WHERE
                            wanted."IsAudiobook"
                            AND target."WantedItemId" = wanted."Id"
                            AND request."IsAudiobookWanted"
                            AND request."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 6
                    ) AS "AudioEditionFormatId",
                    (SELECT franchise."Name" FROM "Franchises" AS franchise WHERE franchise."Id" = work."FranchiseId") AS "SeriesName",
                    work."FranchisePosition" AS "SeriesPosition",
                    ARRAY(
                        SELECT DISTINCT
                            coalesce(request."ContentLanguage", locale."Locale")
                        FROM
                            "RequestTargets" AS target
                            JOIN "AcquisitionRequests" AS request ON request."Id" = target."AcquisitionRequestId"
                            JOIN "UiLocales" AS locale ON locale."Id" = request."UiLocaleId"
                        WHERE
                            target."WantedItemId" = wanted."Id"
                            AND request."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 6
                    ) AS "RequestedLocales",
                    (
                        SELECT
                            creator."Creator"
                        FROM
                            "WorkCreators" AS creator
                        WHERE
                            creator."WorkId" = work."Id"
                    ) AS "Author",
                    platform."Abbreviation" AS "PlatformAbbreviation",
                    platform."Name" AS "PlatformName",
                    platform."IgdbId" AS "PlatformIgdbId",
                    coalesce((
                        SELECT
                            jsonb_agg(jsonb_build_object('Quality', evidence."QualityKey", 'WorkUnitId', coalesce(coverage."WorkUnitId", evidence."WorkUnitId"),
                                'Facts', evidence."LanguageEvidence", 'RuntimeMinutes', installed."DurationMs" / 60000.0))
                        FROM
                            "StoredFileFormatEvidence" AS evidence
                            JOIN "StoredFiles" AS installed ON installed."Id" = evidence."StoredFileId"
                            LEFT JOIN "MediaAssetUnitCoverage" AS coverage ON coverage."MediaAssetId" = installed."MediaAssetId"
                        WHERE
                            evidence."WorkId" = work."Id"
                            -- A film or episode file without a known quality counts too: the languages it has are not fetched again.
                            AND (evidence."QualityKey" IS NOT NULL OR work."MediaTypeId" IN (1, 2))
                            AND (work."MediaTypeId" <> 3 OR EXISTS (SELECT 1 FROM "MediaAssets" AS heard WHERE heard."Id" = installed."MediaAssetId" AND heard."MediaAssetTypeId" = 2) = wanted."IsAudiobook")
                    ), '[]')::text AS "InstalledFiles",
                    ARRAY(
                        SELECT DISTINCT
                            edition."Title"
                        FROM
                            "WorkEditions" AS edition
                        WHERE
                            edition."WorkId" = work."Id"
                            AND edition."LanguageCode" = ANY(requested."Languages")
                            AND edition."Title" IS NOT NULL
                            AND edition."Title" <> work."CanonicalTitle"
                    ) AS "EditionTitles",
                    coalesce(book_languages."Wanted", '{}') AS "WantedLanguages",
                    coalesce(book_languages."Missing", '{}') AS "MissingLanguages",
                    ARRAY(
                        SELECT
                            chain."FirstLanguage" || '|' || coalesce(chain."SecondLanguage", '') || '|' || CASE WHEN chain."UsesOriginal" THEN '1' ELSE '0' END
                        FROM
                            "WantedItemChains" AS chain
                        WHERE
                            chain."WantedItemId" = wanted."Id"
                        ORDER BY
                            chain."Position"
                    ) AS "LanguageChains",
                    ARRAY(
                        SELECT
                            lower(edition."LanguageCode") || '|' || edition."Title"
                        FROM
                            "WorkEditions" AS edition
                        WHERE
                            edition."WorkId" = work."Id"
                            AND edition."LanguageCode" IS NOT NULL
                            AND edition."Title" IS NOT NULL
                        UNION
                        SELECT
                            lower(split_part(locale."Locale", '-', 1)) || '|' || localized."Title"
                        FROM
                            "WorkTitles" AS localized
                            JOIN "UiLocales" AS locale ON locale."Id" = localized."UiLocaleId"
                        WHERE
                            localized."WorkId" = work."Id"
                        UNION
                        SELECT
                            work."OriginalLanguage" || '|' || work."OriginalTitle"
                        WHERE
                            work."OriginalLanguage" IS NOT NULL
                            AND work."OriginalTitle" IS NOT NULL
                    ) AS "LanguageTitles",
                    ARRAY(
                        SELECT DISTINCT
                            identity."Value"
                        FROM
                            "WorkEditions" AS edition
                            JOIN "WorkEditionExternalIdentities" AS identity ON identity."WorkEditionId" = edition."Id" AND identity."Namespace" = 'isbn'
                        WHERE
                            edition."WorkId" = work."Id"
                            AND edition."LanguageCode" = ANY(requested."Languages")
                    ) AS "Isbns",
                    ARRAY(
                        SELECT DISTINCT
                            edition."LanguageCode"
                        FROM
                            "WorkEditions" AS edition
                        WHERE
                            edition."WorkId" = work."Id"
                            AND edition."LanguageCode" IS NOT NULL
                            AND coalesce(edition."EditionFormatId" IN (3, 5), FALSE) = wanted."IsAudiobook"
                            AND edition."IsMonitored"
                    ) AS "MonitoredEditionLanguages",
                    ARRAY(
                        SELECT DISTINCT
                            edition."LanguageCode"
                        FROM
                            "WorkEditions" AS edition
                        WHERE
                            edition."WorkId" = work."Id"
                            AND edition."LanguageCode" IS NOT NULL
                            AND coalesce(edition."EditionFormatId" IN (3, 5), FALSE) = wanted."IsAudiobook"
                            AND NOT edition."IsMonitored"
                    ) AS "UnmonitoredEditionLanguages",
                    work."OriginalLanguage",
                    coalesce((
                        SELECT
                            jsonb_agg(jsonb_build_object('Id', format."Id", 'Name', format."Name", 'IncludeWhenRenaming', format."IncludeWhenRenaming", 'Conditions', format."Conditions")
                                ORDER BY format."Id")
                        FROM
                            "CustomFormats" AS format
                        WHERE
                            EXISTS (
                                SELECT 1
                                FROM jsonb_array_elements(coalesce(profile."Definition"->'FormatScores', '[]'::jsonb)) AS score
                                WHERE (score->>'FormatId')::bigint = format."Id"
                            )
                    ), '[]')::text AS "Formats",
                    coalesce((
                        SELECT
                            jsonb_agg(jsonb_build_object('Quality', size."Quality", 'Minimum', size."MinimumMbPerMinute", 'Preferred', size."PreferredMbPerMinute",
                                'Maximum', size."MaximumMbPerMinute"))
                        FROM
                            "QualityDefinitions" AS size
                        WHERE
                            size."MediaTypeId" = work."MediaTypeId"
                            AND (size."MinimumMbPerMinute" > 0 OR size."PreferredMbPerMinute" IS NOT NULL OR size."MaximumMbPerMinute" IS NOT NULL)
                    ), '[]')::text AS "QualitySizes",
                    coalesce(work."RuntimeMinutes", (SELECT round(avg(unit."RuntimeMinutes")) FROM "WorkUnits" AS unit WHERE unit."WorkId" = work."Id"))::integer AS "RuntimeMinutes",
                    coalesce((
                        SELECT
                            jsonb_agg(jsonb_build_object('Required', release."Required", 'Ignored', release."Ignored", 'IndexerId', release."AcquisitionConnectionId"))
                        FROM
                            "ReleaseProfiles" AS release
                        WHERE
                            release."IsEnabled"
                            AND (release."MediaTypeId" IS NULL OR release."MediaTypeId" = work."MediaTypeId")
                            AND (cardinality(release."TagIds") = 0 OR release."TagIds" && ARRAY(SELECT tag."TagId" FROM "WorkTags" AS tag WHERE tag."WorkId" = work."Id"))
                    ), '[]')::text AS "ReleaseProfiles",
                    coalesce((
                        SELECT
                            jsonb_object_agg(rated."Name", rated."ReleaseGroupRatingId")
                        FROM
                            "ReleaseGroups" AS rated
                        WHERE
                            rated."ReleaseGroupRatingId" IS NOT NULL
                    ), '{}')::text AS "ReleaseGroupRatings",
                    coalesce((
                        SELECT
                            jsonb_agg(jsonb_build_object('Language', rule."Language", 'PreferredGroups', rule."PreferredGroups", 'BlockedGroups', rule."BlockedGroups",
                                'PreferredWords', rule."PreferredWords", 'BlockedWords', rule."BlockedWords"))
                        FROM
                            "LanguageReleaseRules" AS rule
                    ), '[]')::text AS "LanguageRules"
                FROM
                    "WantedItems" AS wanted
                    JOIN "Works" AS work ON work."Id" = wanted."WorkId"
                    LEFT JOIN "GamePlatforms" AS platform ON platform."Id" = wanted."GamePlatformId"
                    LEFT JOIN LATERAL (
                        SELECT
                            array_agg(DISTINCT coalesce(request."ContentLanguage", lower(split_part(locale."Locale", '-', 1)))) AS "Languages"
                        FROM
                            "RequestTargets" AS target
                            JOIN "AcquisitionRequests" AS request ON request."Id" = target."AcquisitionRequestId"
                            JOIN "UiLocales" AS locale ON locale."Id" = request."UiLocaleId"
                        WHERE
                            target."WantedItemId" = wanted."Id"
                            AND request."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 6
                    ) AS requested ON TRUE
                    JOIN "WantedItemProfiles" AS resolved ON resolved."WantedItemId" = wanted."Id"
                    LEFT JOIN "AcquisitionProfiles" AS profile ON profile."Id" = resolved."AcquisitionProfileId"
                    LEFT JOIN LATERAL (
                        -- The view holds books only and works out every book's languages: read once, and not at all for other media.
                        SELECT
                            array_agg(language."Language" ORDER BY language."Position") AS "Wanted",
                            array_agg(language."Language" ORDER BY language."Position") FILTER (WHERE NOT language."IsCovered") AS "Missing"
                        FROM
                            "WantedBookLanguages" AS language
                        WHERE
                            work."MediaTypeId" = 3
                            AND language."WantedItemId" = wanted."Id"
                        OFFSET 0
                    ) AS book_languages ON TRUE
                WHERE
                    wanted."Id" = @WantedItemId;
                """;
            sql.Parameters.Add(new WantedItemParameters(wantedItemId));
            return ctx.ReadSql.ReadRequiredAsync<WantedTargetData>(sql, ct);
        }

        public static Task<IReadOnlyList<WantedDueItemData>> ReadDueWantedItemsAsync(this LogicContext ctx, WantedDueData data, CancellationToken ct)
        {
            // Whole Works without media, or below their cutoff, without a running download, and Works with unclaimed missing episodes or volumes; what an event or a retry made due
            // first, then the rhythm of the sources without a feed, oldest first. Only enabled types with a library of their own are searched.
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH cutoff_state AS MATERIALIZED (
                    -- Below the cutoff, or lacking a first language of the chains in the audio of a film or series (one of several first languages too: a Multi release may replace the file).
                    SELECT
                        below."WantedItemId"
                    FROM
                        "WantedBelowCutoff" AS below
                    UNION
                    SELECT
                        language."WantedItemId"
                    FROM
                        "WantedVideoLanguages" AS language
                ), book_language_state AS MATERIALIZED (
                    -- The books that lack a language, once: the view per target would be evaluated again for every one.
                    SELECT
                        language."WantedItemId"
                    FROM
                        "WantedBookLanguages" AS language
                    WHERE
                        NOT language."IsCovered"
                )
                SELECT
                    wanted."Id" AS "WantedItemId",
                    wanted."NextSearchAt" IS NULL OR wanted."NextSearchAt" <= @Now AS "SearchesAll",
                    wanted."LastSearchedAt"
                FROM
                    "WantedItems" AS wanted
                    JOIN "Works" AS work ON work."Id" = wanted."WorkId"
                    JOIN "WorkClasses" AS class ON class."WorkId" = work."Id"
                WHERE
                    NOT wanted."IsPaused"
                    AND EXISTS (
                        SELECT
                            1
                        FROM
                            "LibraryRoots" AS root
                            JOIN "StorageMounts" AS mount ON mount."Id" = root."StorageMountId" AND NOT mount."IsReadOnly"
                        WHERE
                            root."Id" = wanted."LibraryRootId"
                            OR root."MediaTypeId" = class."MediaTypeId" AND root."MediaSubtypeId" IS NOT DISTINCT FROM class."MediaSubtypeId"
                    )
                    AND (@AnyTime OR wanted."NextSearchAt" IS NULL OR wanted."NextSearchAt" <= @Now OR wanted."PeriodicSearchAt" <= @Now)
                    AND (
                        work."MediaTypeId" IN (1, 3, 6, 7)
                        AND NOT EXISTS (
                            SELECT
                                1
                            FROM
                                "WorkUnits" AS volume
                            WHERE
                                volume."WorkId" = work."Id"
                                AND volume."WorkUnitTypeId" = 3
                                AND work."MediaSubtypeId" = 2
                        )
                        AND NOT EXISTS (
                            SELECT
                                1
                            FROM
                                "MediaAssets" AS asset
                            WHERE
                                asset."WorkId" = work."Id"
                                AND (work."MediaTypeId" <> 3 OR (asset."MediaAssetTypeId" = 2) = wanted."IsAudiobook")
                                AND EXISTS (
                                    SELECT
                                        1
                                    FROM
                                        "StoredFiles" AS available
                                    WHERE
                                        available."MediaAssetId" = asset."Id"
                                        AND available."MissingSince" IS NULL
                                    OFFSET 0
                                )
                                AND (
                                    wanted."GamePlatformId" IS NULL
                                    OR EXISTS (
                                        SELECT
                                            1
                                        FROM
                                            "GameReleases" AS game
                                        WHERE
                                            game."WorkVersionId" = asset."WorkVersionId"
                                            AND game."GamePlatformId" = wanted."GamePlatformId"
                                    )
                                )
                        )
                        AND NOT EXISTS (
                            SELECT
                                1
                            FROM
                                "AcquisitionReleases" AS release
                                JOIN "Operations" AS operation ON operation."AcquisitionReleaseId" = release."Id"
                            WHERE
                                release."WantedItemId" = wanted."Id"
                                AND operation."OperationStatusTypeId" IN (1, 2)
                        )
                        OR wanted."Id" IN (
                            SELECT
                                cutoff_state."WantedItemId"
                            FROM
                                cutoff_state
                        )
                        AND NOT EXISTS (
                            SELECT
                                1
                            FROM
                                "AcquisitionReleases" AS release
                                JOIN "Operations" AS operation ON operation."AcquisitionReleaseId" = release."Id"
                            WHERE
                                release."WantedItemId" = wanted."Id"
                                AND operation."OperationStatusTypeId" IN (1, 2)
                        )
                        -- A book that lacks a language of its target.
                        OR work."MediaTypeId" = 3 AND work."MediaSubtypeId" IS DISTINCT FROM 2
                        AND wanted."Id" IN (
                            SELECT
                                book_language_state."WantedItemId"
                            FROM
                                book_language_state
                        )
                        AND NOT EXISTS (
                            SELECT
                                1
                            FROM
                                "AcquisitionReleases" AS release
                                JOIN "Operations" AS operation ON operation."AcquisitionReleaseId" = release."Id"
                            WHERE
                                release."WantedItemId" = wanted."Id"
                                AND operation."OperationStatusTypeId" IN (1, 2)
                        )
                        OR (work."MediaTypeId" = 2 OR work."MediaSubtypeId" = 2)
                        AND EXISTS (
                            SELECT
                                1
                            FROM
                                "WorkUnits" AS unit
                                LEFT JOIN "WorkUnits" AS parent ON parent."Id" = unit."ParentWorkUnitId"
                            WHERE
                                unit."WorkId" = work."Id"
                                AND unit."IsMonitored" AND (unit."WorkUnitTypeId" = 2 OR unit."WorkUnitTypeId" = 3 AND work."MediaSubtypeId" = 2)
                                AND (unit."ReleasedOn" <= current_date OR unit."WorkUnitTypeId" = 3 AND unit."ReleasedOn" IS NULL)
                                AND NOT EXISTS (
                                    SELECT
                                        1
                                    FROM
                                        "MediaAssets" AS asset
                                    WHERE
                                        asset."WorkId" = unit."WorkId"
                                        AND asset."WorkUnitId" = unit."Id"
                                        AND (work."MediaTypeId" <> 3 OR (asset."MediaAssetTypeId" = 2) = wanted."IsAudiobook")
                                        AND EXISTS (
                                            SELECT
                                                1
                                            FROM
                                                "StoredFiles" AS available
                                            WHERE
                                                available."MediaAssetId" = asset."Id"
                                                AND available."MissingSince" IS NULL
                                            OFFSET 0
                                        )
                                )
                                AND NOT EXISTS (
                                    SELECT
                                        1
                                    FROM
                                        "AcquisitionReleases" AS covering
                                        JOIN "Operations" AS download ON download."AcquisitionReleaseId" = covering."Id"
                                    WHERE
                                        covering."WantedItemId" = wanted."Id"
                                        AND download."OperationStatusTypeId" IN (1, 2)
                                        AND (
                                            covering."ParentUnitNumber" IS NULL AND covering."UnitStart" IS NULL
                                            OR covering."ParentUnitNumber" IS NOT DISTINCT FROM parent."Number"
                                            AND (covering."UnitStart" IS NULL OR unit."Number" BETWEEN covering."UnitStart" AND covering."UnitEnd")
                                        )
                                )
                        )
                    )
                ORDER BY
                    -- High priority first, then what an event made due, then the oldest schedule; priority never delays anything.
                    wanted."WantedPriorityTypeId" DESC,
                    wanted."NextSearchAt" IS NULL OR wanted."NextSearchAt" <= @Now DESC,
                    least(wanted."NextSearchAt", wanted."PeriodicSearchAt") NULLS FIRST,
                    wanted."Id"
                LIMIT @Limit;
                """;
            sql.Parameters.Add(data);
            sql.DisableJit = true;
            return ctx.ReadSql.ReadListAsync<WantedDueItemData>(sql, ct);
        }

        // The languages a book was just searched for: every language still missing, or the one asked for.
        public static async Task RecordBookLanguageSearchAsync(this LogicContext ctx, BookLanguageSearchData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO "WantedBookLanguageSearches" ("WantedItemId", "Language", "LastSearchedAt")
                SELECT
                    language."WantedItemId",
                    language."Language",
                    now()
                FROM
                    "WantedBookLanguages" AS language
                WHERE
                    language."WantedItemId" = @WantedItemId
                    AND NOT language."IsCovered"
                    AND (@Language::text IS NULL OR language."Language" = @Language)
                ON CONFLICT ("WantedItemId", "Language") DO UPDATE
                SET
                    "LastSearchedAt" = EXCLUDED."LastSearchedAt";
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task RecordWantedSearchAsync(this LogicContext ctx, WantedSearchOutcomeData data, CancellationToken ct)
        {
            // Search state is not an editorial change; a search no source answered does not count as one, so the rhythm of the sources without a feed asks again.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "WantedItems" AS wanted
                SET
                    "SearchCount" = wanted."SearchCount" + CASE WHEN @IsAnswered THEN 1 ELSE 0 END,
                    "LastSearchedAt" = CASE WHEN @IsAnswered THEN now() ELSE wanted."LastSearchedAt" END,
                    "NextSearchAt" = CASE
                        WHEN NOT @SearchesAll THEN wanted."NextSearchAt"
                        -- A requester who asked to keep searching gets every source asked again a day later, instead of waiting for an event.
                        ELSE coalesce(@NextSearchAt, CASE WHEN EXISTS (
                            SELECT
                                1
                            FROM
                                "RequestTargets" AS target
                                JOIN "AcquisitionRequests" AS request ON request."Id" = target."AcquisitionRequestId"
                            WHERE
                                target."WantedItemId" = wanted."Id"
                                AND request."KeepSearching"
                                AND request."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 5
                        ) THEN now() + interval '1 day' ELSE 'infinity' END)
                    END,
                    "PeriodicSearchAt" = @PeriodicSearchAt,
                    "LastOutcomeKey" = @OutcomeKey,
                    "SearchedLanguages" = CASE WHEN @IsAnswered THEN coalesce(@SearchedLanguages::varchar(3)[], wanted."SearchedLanguages") ELSE wanted."SearchedLanguages" END,
                    "FoundLanguages" = CASE WHEN @IsAnswered THEN coalesce(@FoundLanguages::varchar(3)[], wanted."FoundLanguages") ELSE wanted."FoundLanguages" END
                WHERE
                    wanted."Id" = @WantedItemId;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            if (!data.IsAnswered)
            {
                return;
            }

            await ctx.RecordBookLanguageSearchAsync(new BookLanguageSearchData(data.WantedItemId, null), ct);
            await ctx.AdvanceRequestsAsync(new RequestProgressData(data.WantedItemId, AcquisitionRequestStatusType.Searching), ct);
        }

        // The next moment of the rhythm of the sources without a feed, when nothing of it was due.
        public static async Task ScheduleWantedRhythmAsync(this LogicContext ctx, WantedPeriodicData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "WantedItems" AS wanted
                SET
                    "PeriodicSearchAt" = @PeriodicSearchAt
                WHERE
                    wanted."Id" = @WantedItemId;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task<long> ReserveDownloadAsync(this LogicContext ctx, AcquisitionGrabData data, CancellationToken ct)
        {
            // A download without a work (no WantedItemId) has no target to serialize or to overlap; each one is a release of its own.
            SqlStatement sql;
            if (data.WantedItemId is not null)
            {
                // The target row serializes concurrent grabs.
                sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        wanted."Id" AS "WantedItemId"
                    FROM
                        "WantedItems" AS wanted
                    WHERE
                        wanted."Id" = @WantedItemId
                        AND (NOT @RequiresActiveMonitoring OR NOT wanted."IsPaused")
                    FOR UPDATE;
                    """;
                sql.Parameters.Add(data);
                if (await ctx.ReadOptionalAsync<WantedItemParameters>(sql, ct) is null)
                {
                    throw new ServiceUnavailableException("acquisition_paused");
                }

                // A whole Work downloads once; episode and volume downloads must not overlap.
                sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        wanted."Id" AS "WantedItemId"
                    FROM
                        "WantedItems" AS wanted
                        JOIN "Works" AS work ON work."Id" = wanted."WorkId"
                        JOIN "AcquisitionReleases" AS release ON release."WantedItemId" = wanted."Id"
                        JOIN "Operations" AS operation ON operation."AcquisitionReleaseId" = release."Id"
                    WHERE
                        wanted."Id" = @WantedItemId
                        AND operation."OperationStatusTypeId" IN (1, 2)
                        AND (
                            work."MediaTypeId" <> 2 AND work."MediaSubtypeId" IS DISTINCT FROM 2
                            OR release."ParentUnitNumber" IS NULL AND release."UnitStart" IS NULL
                            OR @ParentUnitNumber::integer IS NULL AND @UnitStart::integer IS NULL
                            OR release."ParentUnitNumber" IS NOT DISTINCT FROM @ParentUnitNumber::integer
                            AND (release."UnitStart" IS NULL OR @UnitStart::integer IS NULL OR release."UnitStart" <= @UnitEnd AND @UnitStart <= release."UnitEnd")
                        )
                    LIMIT 1;
                    """;
                sql.Parameters.Add(data);
                if (await ctx.ReadOptionalAsync<WantedItemParameters>(sql, ct) is not null)
                {
                    throw new DataValidationException("CandidateId", "in_use");
                }
            }

            // A retried release reuses its history row and finished download operation.
            sql = new SqlStatement();
            sql.Statement =
                """
                WITH release AS (
                    INSERT INTO
                        "AcquisitionReleases" ("WantedItemId", "AcquisitionConnectionId", "ReleaseIdentity", "Title", "SourceUrl", "QualityKey", "ParentUnitNumber", "UnitStart", "UnitEnd",
                            "AcquisitionReleaseStatusTypeId", "IndexerFlags", "TargetLanguage", "IsChosenByHand")
                    VALUES
                        (@WantedItemId, @IndexerConnectionId, @ReleaseIdentity, @Title, @SourceUrl, @QualityKey, @ParentUnitNumber, @UnitStart, @UnitEnd, 1, @IndexerFlags, @TargetLanguage, @IsChosenByHand)
                    ON CONFLICT ("WantedItemId", "ReleaseIdentity") DO UPDATE
                    SET
                        "SourceUrl" = EXCLUDED."SourceUrl",
                        "AcquisitionConnectionId" = EXCLUDED."AcquisitionConnectionId",
                        "Title" = EXCLUDED."Title",
                        "IndexerFlags" = EXCLUDED."IndexerFlags",
                        "TargetLanguage" = EXCLUDED."TargetLanguage",
                        "IsChosenByHand" = EXCLUDED."IsChosenByHand",
                        "QualityKey" = EXCLUDED."QualityKey",
                        "ParentUnitNumber" = EXCLUDED."ParentUnitNumber",
                        "UnitStart" = EXCLUDED."UnitStart",
                        "UnitEnd" = EXCLUDED."UnitEnd",
                        "AcquisitionReleaseStatusTypeId" = 1,
                        "ReasonKey" = NULL,
                        "UpdatedAt" = now()
                    RETURNING
                        "Id"
                )
                INSERT INTO
                    "Operations" ("OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "AcquisitionConnectionId", "RequestedByAccountId", "StartedAt")
                SELECT
                    2,
                    1,
                    release."Id",
                    @DownloadConnectionId,
                    @RequestedByAccountId,
                    now()
                FROM
                    release
                ON CONFLICT ("AcquisitionReleaseId") WHERE "OperationTypeId" = 2 DO UPDATE
                SET
                    "OperationStatusTypeId" = 1,
                    "AcquisitionConnectionId" = EXCLUDED."AcquisitionConnectionId",
                    "RequestedByAccountId" = EXCLUDED."RequestedByAccountId",
                    "ExternalId" = NULL,
                    "ProgressPercent" = NULL,
                    "SizeBytes" = NULL,
                    "RemainingBytes" = NULL,
                    "EtaSeconds" = NULL,
                    "DownloadStateTypeId" = NULL,
                    "DownloadCompletedAt" = NULL,
                    "ProcessedCount" = 0,
                    "ErrorKey" = NULL,
                    "AttentionKey" = NULL,
                    "AttentionUrl" = NULL,
                    "AttentionProposal" = NULL,
                    "SourceLinkUrl" = NULL,
                    "DownloadWaitUntil" = NULL,
                    "DismissedAt" = NULL,
                    "StartedAt" = now(),
                    "FinishedAt" = NULL
                WHERE
                    "Operations"."OperationStatusTypeId" IN (3, 4)
                RETURNING
                    "Id" AS "OperationId";
                """;
            sql.Parameters.Add(data);
            var operation = await ctx.ReadOptionalAsync<DownloadOperationParameters>(sql, ct) ?? throw new DataValidationException("CandidateId", "in_use");
            await ctx.RecordActivityAsync(new ActivityEventData(ActivityEventType.Grabbed, operationId: operation.OperationId), ct);
            return operation.OperationId;
        }

        public static async Task StartDownloadAsync(this LogicContext ctx, DownloadStartData data, CancellationToken ct)
        {
            // The client accepted the reserved download.
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH started AS (
                    UPDATE
                        "Operations" AS operation
                    SET
                        "OperationStatusTypeId" = 2,
                        "ExternalId" = @ExternalId,
                        "DownloadWaitUntil" = NULL
                    WHERE
                        operation."Id" = @OperationId
                        AND operation."OperationTypeId" = 2
                        AND operation."OperationStatusTypeId" = 1
                    RETURNING
                        operation."AcquisitionReleaseId"
                ), fetched AS (
                    UPDATE
                        "AcquisitionReleases" AS release
                    SET
                        "ProtectedDownloadUrl" = NULL
                    FROM
                        started
                    WHERE
                        release."Id" = started."AcquisitionReleaseId"
                        AND release."ProtectedDownloadUrl" IS NOT NULL
                )
                UPDATE
                    "WantedItems" AS wanted
                SET
                    "LastOutcomeKey" = 'grabbed'
                FROM
                    started
                    JOIN "AcquisitionReleases" AS release ON release."Id" = started."AcquisitionReleaseId"
                WHERE
                    wanted."Id" = release."WantedItemId"
                RETURNING
                    wanted."Id" AS "WantedItemId";
                """;
            sql.Parameters.Add(data);
            if (await ctx.ReadOptionalAsync<WantedItemParameters>(sql, ct) is { } wanted)
            {
                await ctx.AdvanceRequestsAsync(new RequestProgressData(wanted.WantedItemId, AcquisitionRequestStatusType.Downloading), ct);
            }
        }

        public static Task<IReadOnlyList<UnitStateData>> ReadUnitStatesAsync(this LogicContext ctx, long wantedItemId, CancellationToken ct)
        {
            // Episodes of regular seasons and Manga volumes; covered means a running download contains the unit, and one that names no season or unit holds the whole Work, as the reservation does.
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH cutoff_units AS MATERIALIZED (
                    SELECT
                        below."WorkUnitId"
                    FROM
                        "WantedUnitsBelowCutoff" AS below
                    WHERE
                        below."WantedItemId" = @WantedItemId
                        AND below."WorkUnitId" IS NOT NULL
                )
                SELECT
                    unit."Id" AS "WorkUnitId",
                    unit."Title",
                    parent."Number"::integer AS "ParentNumber",
                    unit."Number"::integer AS "Number",
                    COALESCE(unit."ReleasedOn" <= current_date, unit."WorkUnitTypeId" = 3) AS "IsAvailable",
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "MediaAssetUnitCoverage" AS coverage
                            JOIN "MediaAssets" AS asset ON asset."Id" = coverage."MediaAssetId"
                        WHERE
                            coverage."WorkId" = unit."WorkId"
                            AND coverage."WorkUnitId" = unit."Id"
                            AND (work."MediaTypeId" <> 3 OR (asset."MediaAssetTypeId" = 2) = wanted."IsAudiobook")
                            AND EXISTS (
                                SELECT
                                    1
                                FROM
                                    "StoredFiles" AS available
                                WHERE
                                    available."MediaAssetId" = asset."Id"
                                    AND available."MissingSince" IS NULL
                                OFFSET 0
                            )
                    ) AS "HasMedia",
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "AcquisitionReleases" AS covering
                            JOIN "Operations" AS download ON download."AcquisitionReleaseId" = covering."Id"
                        WHERE
                            covering."WantedItemId" = wanted."Id"
                            AND download."OperationStatusTypeId" IN (1, 2)
                            AND (
                                covering."ParentUnitNumber" IS NULL AND covering."UnitStart" IS NULL
                                OR covering."ParentUnitNumber" IS NOT DISTINCT FROM parent."Number"
                                AND (covering."UnitStart" IS NULL OR unit."Number" BETWEEN covering."UnitStart" AND covering."UnitEnd")
                            )
                    ) AS "IsCovered",
                    CASE WHEN unit."WorkUnitTypeId" = 2 AND parent."Number" > 0 THEN (
                        SELECT
                            count(*)::integer
                        FROM
                            "WorkUnits" AS earlier
                            JOIN "WorkUnits" AS season ON season."Id" = earlier."ParentWorkUnitId"
                        WHERE
                            earlier."WorkId" = work."Id"
                            AND earlier."WorkUnitTypeId" = 2
                            AND season."Number" > 0
                            AND (season."Number", earlier."Number") <= (parent."Number", unit."Number")
                    ) END AS "AbsoluteNumber",
                    unit."ReleasedOn",
                    unit."Id" IN (SELECT below."WorkUnitId" FROM cutoff_units AS below) AS "NeedsUpgrade"
                FROM
                    "WantedItems" AS wanted
                    JOIN "Works" AS work ON work."Id" = wanted."WorkId"
                    JOIN "WorkUnits" AS unit ON unit."WorkId" = work."Id"
                    LEFT JOIN "WorkUnits" AS parent ON parent."Id" = unit."ParentWorkUnitId"
                WHERE
                    wanted."Id" = @WantedItemId
                    AND unit."IsMonitored" AND (unit."WorkUnitTypeId" = 2 OR unit."WorkUnitTypeId" = 3 AND work."MediaSubtypeId" = 2)
                    AND unit."Number" = trunc(unit."Number")
                ORDER BY
                    parent."Number" NULLS FIRST,
                    unit."Number";
                """;
            sql.Parameters.Add(new WantedItemParameters(wantedItemId));
            sql.DisableJit = true;
            return ctx.ReadSql.ReadListAsync<UnitStateData>(sql, ct);
        }

        public static Task<IReadOnlyList<UnitStateData>> ReadBookUnitStatesAsync(this LogicContext ctx, long wantedItemId, WorkUnitType unitType, CancellationToken ct)
        {
            // Every whole volume of a book, or every whole chapter with the volume it belongs to, monitored or not, and whether a present file holds it.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    unit."Id" AS "WorkUnitId",
                    unit."Title",
                    parent."Number"::integer AS "ParentNumber",
                    unit."Number"::integer AS "Number",
                    TRUE AS "IsAvailable",
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "MediaAssets" AS asset
                            JOIN "StoredFiles" AS available ON available."MediaAssetId" = asset."Id"
                        WHERE
                            asset."WorkUnitId" = unit."Id"
                            AND asset."MediaAssetTypeId" <> 2
                            AND available."MissingSince" IS NULL
                    ) AS "HasMedia",
                    FALSE AS "IsCovered",
                    NULL::integer AS "AbsoluteNumber",
                    NULL::date AS "ReleasedOn",
                    FALSE AS "NeedsUpgrade"
                FROM
                    "WantedItems" AS wanted
                    JOIN "WorkUnits" AS unit ON unit."WorkId" = wanted."WorkId"
                    LEFT JOIN "WorkUnits" AS parent ON parent."Id" = unit."ParentWorkUnitId"
                WHERE
                    wanted."Id" = @WantedItemId
                    AND unit."WorkUnitTypeId" = @WorkUnitTypeId
                    AND (unit."WorkUnitTypeId" = 4 OR unit."ParentWorkUnitId" IS NULL)
                    AND unit."Number" = trunc(unit."Number")
                    AND (parent."Number" IS NULL OR parent."Number" = trunc(parent."Number"))
                ORDER BY
                    unit."Number";
                """;
            sql.Parameters.Add(new WantedUnitTypeParameters(wantedItemId, unitType));
            return ctx.ReadSql.ReadListAsync<UnitStateData>(sql, ct);
        }

        public static async Task<IReadOnlySet<string>> ReadAssignedStoredPathsAsync(this LogicContext ctx, StoredFolderData data, CancellationToken ct)
        {
            // Names the inventory still gives an assigned file, also one that went missing, below the folders an import writes to.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."LibraryRootId",
                    file."RelativePath"
                FROM
                    "StoredFiles" AS file
                WHERE
                    file."LibraryRootId" = @LibraryRootId
                    AND file."MediaAssetId" IS NOT NULL
                    AND EXISTS (
                        SELECT
                            1
                        FROM
                            jsonb_array_elements_text(@Folders::jsonb) AS folder ("Path")
                        WHERE
                            folder."Path" = ''
                            OR starts_with(file."RelativePath", folder."Path" || '/')
                    );
                """;
            sql.Parameters.Add(data);
            return (await ctx.ReadSql.ReadListAsync<LibraryFilePathData>(sql, ct)).Select(file => file.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        public static Task<IReadOnlyList<DownloadData>> ReadActiveDownloadsAsync(this LogicContext ctx, CancellationToken ct, long? operationId = null)
        {
            // Grouped by client for one queue and history read each; a source that waits for a person or for its own countdown is not asked again.
            // A download without a work (the search across the indexers) has no target: no wanted item, work or media type, and the release's own title.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    operation."Id" AS "OperationId",
                    coalesce(release."WantedItemId", 0) AS "WantedItemId",
                    coalesce(work."Id", 0) AS "WorkId",
                    work."MediaTypeId",
                    work."MediaSubtypeId",
                    coalesce(work."CanonicalTitle", release."Title") AS "CanonicalTitle",
                    work."ReleaseYear"::integer AS "ReleaseYear",
                    operation."AcquisitionConnectionId",
                    operation."ExternalId",
                    release."Title",
                    operation."StartedAt",
                    release."ParentUnitNumber"::integer AS "ExpectedParentUnitNumber",
                    release."UnitStart"::integer AS "ExpectedUnitStart",
                    release."UnitEnd"::integer AS "ExpectedUnitEnd",
                    release."QualityKey",
                    release."SourceUrl",
                    operation."SourceLinkUrl",
                    operation."DownloadWaitUntil",
                    coalesce(operation."DownloadStateTypeId" = 3, FALSE) AS "IsPaused",
                    release."AcquisitionConnectionId" AS "IndexerConnectionId",
                    release."ProtectedDownloadUrl",
                    release."IsChosenByHand",
                    (
                        SELECT
                            count(*)::integer
                        FROM
                            "WorkUnits" AS track
                        WHERE
                            track."WorkId" = work."Id"
                            AND track."WorkUnitTypeId" = 5
                            AND track."Number" <= 1000
                    ) AS "TrackCount",
                    platform."Id" AS "GamePlatformId",
                    platform."Name" AS "PlatformName",
                    (
                        SELECT
                            creator."Creator"
                        FROM
                            "WorkCreators" AS creator
                        WHERE
                            creator."WorkId" = work."Id"
                    ) AS "Author"
                FROM
                    "Operations" AS operation
                    JOIN "AcquisitionReleases" AS release ON release."Id" = operation."AcquisitionReleaseId"
                    LEFT JOIN "WantedItems" AS wanted ON wanted."Id" = release."WantedItemId"
                    LEFT JOIN "Works" AS work ON work."Id" = wanted."WorkId"
                    LEFT JOIN "GamePlatforms" AS platform ON platform."Id" = wanted."GamePlatformId"
                WHERE
                    operation."OperationTypeId" = 2
                    AND operation."OperationStatusTypeId" IN (1, 2)
                    AND operation."AcquisitionConnectionId" IS NOT NULL
                    AND operation."AttentionUrl" IS NULL
                    AND operation."AttentionProposal" IS NULL
                    AND (@OperationId::bigint IS NULL OR operation."Id" = @OperationId)
                    AND (operation."DownloadWaitUntil" IS NULL OR operation."DownloadWaitUntil" <= now())
                ORDER BY
                    -- A client takes its downloads by priority, then in the order a person gave them.
                    operation."DownloadPriorityTypeId" DESC,
                    operation."QueuePosition" NULLS LAST,
                    operation."AcquisitionConnectionId",
                    operation."Id";
                """;
            sql.Parameters.Add(new DownloadLookupData(operationId));
            return ctx.ReadSql.ReadListAsync<DownloadData>(sql, ct);
        }

        // Client job states in Jularr terms.
        public static DownloadStateType ReadDownloadState(string? status) => status switch
        {
            "Paused" => DownloadStateType.Paused,
            "Queued" => DownloadStateType.Queued,
            "QuickCheck" or "Verifying" => DownloadStateType.Verifying,
            "Repairing" => DownloadStateType.Repairing,
            "Extracting" => DownloadStateType.Extracting,
            "Moving" => DownloadStateType.Moving,
            "Running" => DownloadStateType.PostProcessing,
            "Completed" => DownloadStateType.Completed,
            "Grabbing" => DownloadStateType.Resolving,
            _ => DownloadStateType.Downloading
        };

        // A downloader's stage changes independently of the operation, which stays open until its import is settled.
        public static async Task SetDownloadStageAsync(this LogicContext ctx, DownloadOperationParameters data, DownloadStateType stage, CancellationToken ct)
        {
            var progress = new[] { new { data.OperationId, DownloadStateTypeId = (byte)stage,
                RemainingBytes = DownloadStates.IsHistory(stage) ? (long?)0 : null, EtaSeconds = (int?)null } };
            await ctx.UpdateDownloadProgressAsync(new DownloadProgressData(global::System.Text.Json.JsonSerializer.Serialize(progress)), ct);
        }

        public static async Task UpdateDownloadProgressAsync(this LogicContext ctx, DownloadProgressData data, CancellationToken ct)
        {
            // One write per client pass; unchanged state is not rewritten. Jularr's own downloaders report with KeepsPause: a pause the Owner set stays
            // while their pass winds down (an external client reports its own paused state).
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Operations" AS operation
                SET
                    "ProgressPercent" = coalesce(item."ProgressPercent", operation."ProgressPercent"),
                    "SizeBytes" = coalesce(item."SizeBytes", operation."SizeBytes"),
                    "RemainingBytes" = item."RemainingBytes",
                    "EtaSeconds" = item."EtaSeconds",
                    "DownloadStateTypeId" = CASE WHEN item."KeepsPause" AND operation."DownloadStateTypeId" = 3 AND item."DownloadStateTypeId" = 2 THEN 3 ELSE item."DownloadStateTypeId" END,
                    "DownloadCompletedAt" = CASE WHEN item."DownloadStateTypeId" = 5 THEN coalesce(operation."DownloadCompletedAt", now()) ELSE operation."DownloadCompletedAt" END,
                    "DownloadPriorityTypeId" = coalesce(item."DownloadPriorityTypeId", operation."DownloadPriorityTypeId"),
                    "QueuePosition" = coalesce(item."QueuePosition", operation."QueuePosition")
                FROM
                    jsonb_to_recordset(@Progress::jsonb) AS item ("OperationId" bigint, "ProgressPercent" smallint, "SizeBytes" bigint, "RemainingBytes" bigint, "EtaSeconds" integer,
                        "DownloadStateTypeId" smallint, "DownloadPriorityTypeId" smallint, "QueuePosition" integer, "KeepsPause" boolean)
                WHERE
                    operation."Id" = item."OperationId"
                    AND operation."OperationTypeId" = 2
                    AND operation."OperationStatusTypeId" = 2
                    AND ((operation."ProgressPercent", operation."SizeBytes", operation."RemainingBytes", operation."EtaSeconds", operation."DownloadStateTypeId",
                        operation."DownloadPriorityTypeId", operation."QueuePosition")
                        IS DISTINCT FROM (coalesce(item."ProgressPercent", operation."ProgressPercent"), coalesce(item."SizeBytes", operation."SizeBytes"), item."RemainingBytes",
                        item."EtaSeconds", CASE WHEN item."KeepsPause" AND operation."DownloadStateTypeId" = 3 AND item."DownloadStateTypeId" = 2 THEN 3 ELSE item."DownloadStateTypeId" END, coalesce(item."DownloadPriorityTypeId", operation."DownloadPriorityTypeId"),
                        coalesce(item."QueuePosition", operation."QueuePosition"))
                        OR item."DownloadStateTypeId" = 5 AND operation."DownloadCompletedAt" IS NULL);
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task FailDownloadAsync(this LogicContext ctx, DownloadFailureData data, CancellationToken ct)
        {
            // The target is searched again; only release faults exclude the release. As Sonarr's, a failed download leaves the queue at once (it needs no person) and stays in the history.
            // A grab the indexer limited is no failure and never comes here (WaitForIndexerAsync); rows of it from before are left out of the history's events.
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH failed AS (
                    UPDATE
                        "Operations" AS operation
                    SET
                        "OperationStatusTypeId" = 4,
                        "ErrorKey" = @ReasonKey,
                        "FinishedAt" = now(),
                        "DismissedAt" = now(),
                        "AttentionKey" = NULL,
                        "AttentionUrl" = NULL,
                        "AttentionProposal" = NULL,
                        "SourceLinkUrl" = NULL,
                        "DownloadWaitUntil" = NULL,
                        "EtaSeconds" = NULL
                    WHERE
                        operation."Id" = @OperationId
                        AND operation."OperationTypeId" = 2
                        AND operation."OperationStatusTypeId" IN (1, 2)
                    RETURNING
                        operation."AcquisitionReleaseId"
                ), released AS (
                    UPDATE
                        "AcquisitionReleases" AS release
                    SET
                        "AcquisitionReleaseStatusTypeId" = 3,
                        "ReasonKey" = @ReasonKey,
                        "ProtectedDownloadUrl" = NULL,
                        "UpdatedAt" = now()
                    FROM
                        failed
                    WHERE
                        release."Id" = failed."AcquisitionReleaseId"
                    RETURNING
                        release."WantedItemId",
                        release."Title"
                ), searched AS (
                    UPDATE
                        "WantedItems" AS wanted
                    SET
                        "NextSearchAt" = @NextSearchAt,
                        "LastOutcomeKey" = @ReasonKey
                    FROM
                        released
                    WHERE
                        wanted."Id" = released."WantedItemId"
                )
                -- A download sent without a work has no target to search; its failure is told under the release's name.
                SELECT
                    wanted."WorkId",
                    coalesce(work."CanonicalTitle", released."Title") AS "Title"
                FROM
                    released
                    LEFT JOIN "WantedItems" AS wanted ON wanted."Id" = released."WantedItemId"
                    LEFT JOIN "Works" AS work ON work."Id" = wanted."WorkId";
                """;
            sql.Parameters.Add(data);
            if (await ctx.ReadOptionalAsync<FailedWorkData>(sql, ct) is { } failed && data.ReasonKey != RateLimitedReasonKey)
            {
                await ctx.RecordActivityAsync(new ActivityEventData(ActivityEventType.DownloadFailed, operationId: data.OperationId, reasonKey: data.ReasonKey), ct);
                await ctx.NotifyStaffAsync(new StaffNotificationData(NotificationType.DownloadFailed, failed.WorkId, failed.Title, "/Admin/Queue"), ct);
            }
        }

        public const string RemovedReasonKey = "download_removed";

        public const string RateLimitedReasonKey = "acquisition_rate_limited";

        // Failed downloads from before the queue held open downloads only (or left behind by an interrupted batch) are settled by the same rule once, by the cleanup pass:
        // out of the queue, the target of a release fault due now unless it downloads or is paused (the search keeps its indexers' pauses), and the history's event where it has none.
        public static async Task SettleFailedDownloadsAsync(this LogicContext ctx, CancellationToken ct)
        {
            // What is still to settle, a pass at a time, and which of it the history has no event of yet (a limited grab is no failure and gets none).
            var read = new SqlStatement();
            read.Statement =
                $"""
                SELECT
                    operation."Id" AS "OperationId",
                    operation."ErrorKey" AS "ReasonKey",
                    operation."ErrorKey" IS DISTINCT FROM '{RateLimitedReasonKey}' AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "ActivityEvents" AS event
                        WHERE
                            event."ActivityEventTypeId" = 2
                            AND event."AcquisitionReleaseId" = operation."AcquisitionReleaseId"
                    ) AS "IsUnrecorded"
                FROM
                    "Operations" AS operation
                WHERE
                    operation."OperationTypeId" = 2
                    AND operation."OperationStatusTypeId" = 4
                    AND operation."DismissedAt" IS NULL
                ORDER BY
                    operation."Id"
                LIMIT 64;
                """;
            var unsettled = await ctx.ReadSql.ReadListAsync<SettledDownloadData>(read, ct);
            if (unsettled.Count == 0) return;

            var sql = new SqlStatement();
            sql.Statement =
                $"""
                WITH settled AS (
                    UPDATE
                        "Operations" AS operation
                    SET
                        "DismissedAt" = now()
                    WHERE
                        operation."Id" = ANY(@OperationIds)
                        AND operation."OperationStatusTypeId" = 4
                        AND operation."DismissedAt" IS NULL
                    RETURNING
                        operation."AcquisitionReleaseId"
                )
                UPDATE
                    "WantedItems" AS wanted
                SET
                    "NextSearchAt" = now()
                FROM
                    settled
                    JOIN "AcquisitionReleases" AS release ON release."Id" = settled."AcquisitionReleaseId"
                WHERE
                    wanted."Id" = release."WantedItemId"
                    AND release."AcquisitionReleaseStatusTypeId" = 3
                    AND {ReleaseFaultSql}
                    AND NOT wanted."IsPaused"
                    AND (wanted."NextSearchAt" IS NULL OR wanted."NextSearchAt" > now())
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "Operations" AS open
                            JOIN "AcquisitionReleases" AS sibling ON sibling."Id" = open."AcquisitionReleaseId"
                        WHERE
                            sibling."WantedItemId" = wanted."Id"
                            AND open."OperationTypeId" = 2
                            AND open."OperationStatusTypeId" IN (1, 2)
                    );
                """;
            sql.Parameters.Add(new SettledOperationsData([.. unsettled.Select(item => item.OperationId)]));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            foreach (var unrecorded in unsettled.Where(item => item.IsUnrecorded))
            {
                await ctx.RecordActivityAsync(new ActivityEventData(ActivityEventType.DownloadFailed, operationId: unrecorded.OperationId, reasonKey: unrecorded.ReasonKey), ct);
            }
        }

        // Downloads that wait with "nothing placeable" although every file the import kept for a person is one it cannot take (the proposal lists them with the reason "extension"),
        // or no file at all, and nothing of them was placed: there is nothing to assign, so they are no use as a failed download is none.
        public static Task<IReadOnlyList<UnassignableDownloadData>> ReadUnassignableDownloadsAsync(this LogicContext ctx, CancellationToken ct)
        {
            // A list the document does not hold (or holds as null) counts as empty.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    operation."Id" AS "OperationId",
                    proposal."FileCount" = 0 AS "IsEmpty"
                FROM
                    "Operations" AS operation
                    CROSS JOIN LATERAL (
                        SELECT
                            CASE WHEN jsonb_typeof(operation."AttentionProposal" -> 'Files') = 'array' THEN operation."AttentionProposal" -> 'Files' ELSE '[]'::jsonb END AS "Files",
                            CASE WHEN jsonb_typeof(operation."AttentionProposal" -> 'Handled') = 'array' THEN jsonb_array_length(operation."AttentionProposal" -> 'Handled') ELSE 0 END AS "HandledCount",
                            CASE WHEN jsonb_typeof(operation."AttentionProposal" -> 'Files') = 'array' THEN jsonb_array_length(operation."AttentionProposal" -> 'Files') ELSE 0 END AS "FileCount"
                        OFFSET 0
                    ) AS proposal
                WHERE
                    operation."OperationTypeId" = 2
                    AND operation."OperationStatusTypeId" IN (1, 2)
                    AND operation."AttentionKey" = 'import_nothing_placeable'
                    AND proposal."HandledCount" = 0
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            jsonb_array_elements(proposal."Files") AS proposed ("File")
                        WHERE
                            proposed."File" ->> 'Reason' IS DISTINCT FROM 'extension'
                    )
                ORDER BY
                    operation."Id"
                LIMIT 64;
                """;
            return ctx.ReadSql.ReadListAsync<UnassignableDownloadData>(sql, ct);
        }

        // The open downloads of one client in the order it takes them: priority first, then the order a person gave, then the oldest.
        public static Task<IReadOnlyList<DownloadQueueEntryData>> ReadDownloadQueueAsync(this LogicContext ctx, DownloadQueueScopeData scope, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    operation."Id" AS "OperationId",
                    operation."DownloadPriorityTypeId",
                    operation."QueuePosition"
                FROM
                    "Operations" AS operation
                    JOIN "AcquisitionConnections" AS connection ON connection."Id" = operation."AcquisitionConnectionId"
                WHERE
                    operation."OperationTypeId" = 2
                    AND operation."OperationStatusTypeId" IN (1, 2)
                    AND (@AcquisitionConnectionId::bigint IS NULL OR connection."Id" = @AcquisitionConnectionId)
                    AND (@DownloadClientKindId::smallint IS NULL OR CASE connection."AcquisitionConnectionTypeId" WHEN 6 THEN 1 WHEN 2 THEN 2 WHEN 9 THEN 3 WHEN 12 THEN 4 WHEN 3 THEN 5 WHEN 4 THEN 5 WHEN 5 THEN 5 WHEN 11 THEN 5 END = @DownloadClientKindId)
                ORDER BY
                    operation."DownloadPriorityTypeId" DESC,
                    operation."QueuePosition" NULLS LAST,
                    operation."Id"
                LIMIT 10000;
                """;
            sql.Parameters.Add(scope);
            return ctx.ReadSql.ReadListAsync<DownloadQueueEntryData>(sql, ct);
        }

        // Every download of the list takes its place in it, from 0.
        public static async Task SaveDownloadQueueOrderAsync(this LogicContext ctx, DownloadQueueOrderData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Operations" AS operation
                SET
                    "QueuePosition" = item."Position" - 1
                FROM
                    unnest(@OperationIds::bigint[]) WITH ORDINALITY AS item ("Id", "Position")
                WHERE
                    operation."Id" = item."Id"
                    AND operation."OperationTypeId" = 2
                    AND operation."OperationStatusTypeId" IN (1, 2)
                    AND operation."QueuePosition" IS DISTINCT FROM item."Position" - 1;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task SetDownloadPriorityAsync(this LogicContext ctx, DownloadPriorityData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Operations" AS operation
                SET
                    "DownloadPriorityTypeId" = @DownloadPriorityTypeId
                WHERE
                    operation."Id" = ANY(@OperationIds)
                    AND operation."OperationTypeId" = 2
                    AND operation."OperationStatusTypeId" IN (1, 2);
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The chosen finished downloads, or every completed one of a client, leave the history; what happened stays in the media history (ActivityEvents).
        public static Task<int> DeleteFinishedDownloadsAsync(this LogicContext ctx, DownloadHistoryDeletionData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "Operations" AS operation
                WHERE
                    operation."OperationTypeId" = 2
                    AND (
                        @OperationIds::bigint[] IS NOT NULL AND operation."Id" = ANY(@OperationIds) AND operation."OperationStatusTypeId" IN (3, 4)
                        OR @OperationIds::bigint[] IS NULL AND operation."OperationStatusTypeId" = 3
                            AND (@AcquisitionConnectionId::bigint IS NULL OR operation."AcquisitionConnectionId" = @AcquisitionConnectionId)
                            AND (
                                @DownloadClientKindId::smallint IS NULL
                                OR EXISTS (
                                    SELECT
                                        1
                                    FROM
                                        "AcquisitionConnections" AS connection
                                    WHERE
                                        connection."Id" = operation."AcquisitionConnectionId"
                                        AND CASE connection."AcquisitionConnectionTypeId" WHEN 6 THEN 1 WHEN 2 THEN 2 WHEN 9 THEN 3 WHEN 12 THEN 4 WHEN 3 THEN 5 WHEN 4 THEN 5 WHEN 5 THEN 5 WHEN 11 THEN 5 END = @DownloadClientKindId
                                )
                            )
                    );
                """;
            sql.Parameters.Add(data);
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // A download still in the queue, whether it runs or waits; its client says what an action does.
        public static async Task<DownloadActionData?> ReadDownloadActionAsync(this LogicContext ctx, long operationId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    operation."Id" AS "OperationId",
                    operation."AcquisitionConnectionId",
                    operation."ExternalId",
                    connection."AcquisitionConnectionTypeId",
                    operation."AttentionKey",
                    operation."AttentionProposal" IS NOT NULL AS "HasProposal",
                    operation."DownloadStateTypeId",
                    operation."DownloadPriorityTypeId",
                    operation."QueuePosition",
                    operation."AttentionKey" IS NOT NULL AND operation."AttentionUrl" IS NULL AS "CanIgnore"
                FROM
                    "Operations" AS operation
                    JOIN "AcquisitionConnections" AS connection ON connection."Id" = operation."AcquisitionConnectionId"
                WHERE
                    operation."Id" = @OperationId
                    AND operation."OperationTypeId" = 2
                    AND operation."OperationStatusTypeId" IN (1, 2);
                """;
            sql.Parameters.Add(new ActivityOperationData(operationId));
            return await ctx.ReadSql.ReadOptionalAsync<DownloadActionData>(sql, ct);
        }

        // A download in the queue that kept where its finished files are, for a person to import them by hand.
        public static Task<ManualImportDownloadData?> ReadManualImportDownloadAsync(this LogicContext ctx, long operationId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    operation."Id" AS "OperationId",
                    release."WantedItemId",
                    operation."AcquisitionConnectionId",
                    operation."ExternalId",
                    operation."AttentionProposal"::text AS "AttentionProposal",
                    release."Title" AS "ReleaseTitle"
                FROM
                    "Operations" AS operation
                    JOIN "AcquisitionReleases" AS release ON release."Id" = operation."AcquisitionReleaseId"
                WHERE
                    operation."Id" = @OperationId
                    AND operation."OperationTypeId" = 2
                    AND operation."OperationStatusTypeId" IN (1, 2)
                    AND operation."AttentionProposal" IS NOT NULL;
                """;
            sql.Parameters.Add(new ActivityOperationData(operationId));
            return ctx.ReadSql.ReadOptionalAsync<ManualImportDownloadData>(sql, ct);
        }

        // The files a person imported so far stay with the download that keeps waiting for the others.
        public static async Task SaveManualImportProgressAsync(this LogicContext ctx, ManualImportProgressData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Operations" AS operation
                SET
                    "AttentionProposal" = @AttentionProposal::jsonb
                WHERE
                    operation."Id" = @OperationId
                    AND operation."OperationTypeId" = 2
                    AND operation."OperationStatusTypeId" IN (1, 2)
                    AND operation."AttentionProposal" IS NOT NULL;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Taken out of the queue: it finishes as removed, its release is blocked or may be taken again, and the target is searched from the given time.
        public static async Task RemoveDownloadAsync(this LogicContext ctx, DownloadRemovalData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH removed AS (
                    UPDATE
                        "Operations" AS operation
                    SET
                        "OperationStatusTypeId" = 4,
                        "ErrorKey" = 'download_removed',
                        "FinishedAt" = now(),
                        "DismissedAt" = now(),
                        "AttentionKey" = NULL,
                        "AttentionUrl" = NULL,
                        "AttentionProposal" = NULL,
                        "SourceLinkUrl" = NULL
                    WHERE
                        operation."Id" = @OperationId
                        AND operation."OperationTypeId" = 2
                        AND operation."OperationStatusTypeId" IN (1, 2)
                    RETURNING
                        operation."Id",
                        operation."AcquisitionReleaseId"
                ), released AS (
                    UPDATE
                        "AcquisitionReleases" AS release
                    SET
                        "AcquisitionReleaseStatusTypeId" = CASE WHEN @BlocksRelease THEN 4 ELSE 5 END,
                        "ReasonKey" = 'download_removed',
                        "UpdatedAt" = now()
                    FROM
                        removed
                    WHERE
                        release."Id" = removed."AcquisitionReleaseId"
                    RETURNING
                        release."WantedItemId"
                ), searched AS (
                    UPDATE
                        "WantedItems" AS wanted
                    SET
                        "NextSearchAt" = @NextSearchAt,
                        "LastOutcomeKey" = 'download_removed'
                    FROM
                        released
                    WHERE
                        wanted."Id" = released."WantedItemId"
                )
                -- A download sent without a work has no target to search; it is removed all the same.
                SELECT
                    removed."Id" AS "OperationId"
                FROM
                    removed;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ReadOptionalAsync<OperationIdData>(sql, ct) is null)
            {
                throw new KeyNotFoundException("The download is not in the queue.");
            }

            await ctx.RecordActivityAsync(new ActivityEventData(data.BlocksRelease ? ActivityEventType.Blocked : ActivityEventType.DownloadFailed, operationId: data.OperationId,
                reasonKey: RemovedReasonKey), ct);
        }

        // A client's pause or resume shows at once; the next progress read confirms it.
        // The downloads that run now and are not waiting for a person.
        public static async Task<IReadOnlyList<long>> ReadRunningDownloadIdsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    operation."Id" AS "OperationId"
                FROM
                    "Operations" AS operation
                WHERE
                    operation."OperationTypeId" = 2
                    AND operation."OperationStatusTypeId" = 2
                    AND operation."AttentionKey" IS NULL
                ORDER BY
                    operation."Id";
                """;
            return (await ctx.ReadSql.ReadListAsync<OperationIdData>(sql, ct)).Select(item => item.OperationId).ToArray();
        }

        public static async Task SetDownloadPausedAsync(this LogicContext ctx, DownloadPauseData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Operations" AS operation
                SET
                    "DownloadStateTypeId" = CASE WHEN @IsPaused THEN 3 ELSE 2 END
                WHERE
                    operation."Id" = @OperationId
                    AND operation."OperationTypeId" = 2
                    AND operation."OperationStatusTypeId" = 2
                    AND operation."AttentionKey" IS NULL;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // A waiting download is read again: a library that was offline, a decision that changed.
        public static async Task<bool> RetryDownloadImportAsync(this LogicContext ctx, ActivityOperationData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Operations" AS operation
                SET
                    "AttentionKey" = NULL,
                    "AttentionProposal" = NULL
                WHERE
                    operation."Id" = @OperationId
                    AND operation."OperationTypeId" = 2
                    AND operation."OperationStatusTypeId" IN (1, 2)
                    AND operation."AttentionKey" IS NOT NULL
                    AND operation."AttentionUrl" IS NULL;
                """;
            sql.Parameters.Add(data);
            return await ctx.ExecuteAsyncForAffectedRows(sql, ct) == 1;
        }

        // A running download says why nothing moves; unchanged hints are not rewritten.
        public static async Task SetDownloadHintAsync(this LogicContext ctx, DownloadHintData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Operations" AS operation
                SET
                    "HintKey" = @HintKey
                WHERE
                    operation."Id" = @OperationId
                    AND operation."OperationTypeId" = 2
                    AND operation."OperationStatusTypeId" IN (1, 2)
                    AND operation."HintKey" IS DISTINCT FROM @HintKey;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task SetDownloadAttentionAsync(this LogicContext ctx, DownloadAttentionData data, CancellationToken ct)
        {
            // A waiting import or source tells the Owner why; unchanged reasons are not rewritten.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Operations" AS operation
                SET
                    "AttentionKey" = @AttentionKey,
                    "AttentionUrl" = @AttentionUrl,
                    "AttentionProposal" = @AttentionProposal::jsonb,
                    "SourceLinkUrl" = NULL,
                    "DownloadWaitUntil" = NULL,
                    "EtaSeconds" = NULL
                WHERE
                    operation."Id" = @OperationId
                    AND operation."OperationTypeId" = 2
                    AND operation."OperationStatusTypeId" IN (1, 2)
                    AND (
                        operation."AttentionKey" IS DISTINCT FROM @AttentionKey
                        OR operation."AttentionUrl" IS DISTINCT FROM @AttentionUrl
                        OR operation."AttentionProposal" IS DISTINCT FROM @AttentionProposal::jsonb
                        OR operation."SourceLinkUrl" IS NOT NULL
                    );
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) == 0 || data.AttentionKey is null)
            {
                return;
            }

            // Staff are told once, not per title: every waiting download folds into the one unread notice, and the queue lists which.
            await ctx.NotifyStaffAsync(new StaffNotificationData(NotificationType.DownloadWaiting, null, NotificationSubject.DownloadsWaiting, "/Admin/Queue"), ct);
        }

        // A grab its indexer limited stays in the queue, waiting for the indexer's pause; its release keeps the protected link it is fetched from again, which marks the wait.
        public static async Task WaitForIndexerAsync(this LogicContext ctx, DownloadIndexerWaitData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH waiting AS (
                    UPDATE
                        "Operations" AS operation
                    SET
                        "DownloadWaitUntil" = @DownloadWaitUntil,
                        "ExternalId" = NULL,
                        "DownloadStateTypeId" = 1
                    WHERE
                        operation."Id" = @OperationId
                        AND operation."OperationTypeId" = 2
                        AND operation."OperationStatusTypeId" = 1
                    RETURNING
                        operation."AcquisitionReleaseId"
                )
                UPDATE
                    "AcquisitionReleases" AS release
                SET
                    "ProtectedDownloadUrl" = @ProtectedDownloadUrl
                FROM
                    waiting
                WHERE
                    release."Id" = waiting."AcquisitionReleaseId";
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task SetDownloadWaitAsync(this LogicContext ctx, DownloadWaitData data, CancellationToken ct)
        {
            // A source countdown keeps the download active but not due; the monitor resumes it at the announced time.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Operations" AS operation
                SET
                    "DownloadWaitUntil" = @DownloadWaitUntil,
                    "EtaSeconds" = @EtaSeconds,
                    "DownloadStateTypeId" = 1,
                    "SizeBytes" = NULL,
                    "RemainingBytes" = NULL,
                    "ProgressPercent" = NULL
                WHERE
                    operation."Id" = @OperationId
                    AND operation."OperationTypeId" = 2
                    AND operation."OperationStatusTypeId" IN (1, 2);
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task MarkAcquisitionReleaseAsync(this LogicContext ctx, AcquisitionReleaseMarkData data, CancellationToken ct)
        {
            // Blocked releases are never taken; allowed ones may be taken again.
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                UPDATE
                    "AcquisitionReleases" AS release
                SET
                    "AcquisitionReleaseStatusTypeId" = @AcquisitionReleaseStatusTypeId,
                    "UpdatedAt" = now()
                WHERE
                    release."Id" = @AcquisitionReleaseId
                    AND release."WantedItemId" = @WantedItemId
                    AND CASE @AcquisitionReleaseStatusTypeId
                        WHEN 4 THEN release."AcquisitionReleaseStatusTypeId" IN (2, 3, 5)
                        WHEN 5 THEN release."AcquisitionReleaseStatusTypeId" = 4 OR release."AcquisitionReleaseStatusTypeId" = 3 AND {ReleaseFaultSql}
                        ELSE FALSE
                    END;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new DataValidationException(nameof(data.AcquisitionReleaseStatusTypeId), "invalid_transition");
            }
        }

        // Closing the source browser, or a browser that reads the source again, retries its unresolved links; ordinary download/import failures stay untouched.
        // Without a connection every enabled Anna's Archive source is meant.
        public static Task<int> ResumeSourceDownloadsAsync(this LogicContext ctx, SourceResumeData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Operations" AS operation
                SET
                    "AttentionKey" = NULL,
                    "AttentionUrl" = NULL,
                    "DownloadWaitUntil" = NULL
                FROM
                    "AcquisitionConnections" AS connection
                WHERE
                    (@AcquisitionConnectionId::bigint IS NULL OR operation."AcquisitionConnectionId" = @AcquisitionConnectionId)
                    AND connection."Id" = operation."AcquisitionConnectionId"
                    AND connection."AcquisitionConnectionTypeId" = 5
                    AND connection."IsEnabled"
                    AND operation."OperationTypeId" = 2
                    AND operation."OperationStatusTypeId" IN (1, 2)
                    AND operation."AttentionKey" = 'source_manual_link'
                    AND operation."AttentionUrl" IS NOT NULL
                    AND operation."SourceLinkUrl" IS NULL
                    AND operation."AttentionProposal" IS NULL;
                """;
            sql.Parameters.Add(data);
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The downloads that wait for the source's check say when they are tried again; the release clears it with the check.
        public static Task<int> ShowSourceRetryAsync(this LogicContext ctx, SourceRetryData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Operations" AS operation
                SET
                    "DownloadWaitUntil" = @DownloadWaitUntil
                FROM
                    "AcquisitionConnections" AS connection
                WHERE
                    connection."Id" = operation."AcquisitionConnectionId"
                    AND connection."AcquisitionConnectionTypeId" = 5
                    AND connection."IsEnabled"
                    AND operation."OperationTypeId" = 2
                    AND operation."OperationStatusTypeId" IN (1, 2)
                    AND operation."AttentionKey" = 'source_manual_link'
                    AND operation."AttentionUrl" IS NOT NULL
                    AND operation."SourceLinkUrl" IS NULL
                    AND operation."AttentionProposal" IS NULL
                    AND operation."DownloadWaitUntil" IS DISTINCT FROM @DownloadWaitUntil;
                """;
            sql.Parameters.Add(data);
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task SetSourceLinkAsync(this LogicContext ctx, SourceLinkData data, CancellationToken ct)
        {
            // Files are fetched over HTTPS only.
            if (!Uri.TryCreate(data.SourceLinkUrl, UriKind.Absolute, out var link) || link.Scheme != Uri.UriSchemeHttps)
            {
                throw new DataValidationException(nameof(data.SourceLinkUrl), "invalid_url");
            }

            // Only a download that waits for a person takes a link; a user only for their own request while instance and account allow it.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Operations" AS operation
                SET
                    "AttentionKey" = NULL,
                    "AttentionUrl" = NULL,
                    "AttentionProposal" = NULL,
                    "SourceLinkUrl" = @SourceLinkUrl,
                    "DownloadWaitUntil" = NULL
                WHERE
                    operation."Id" = @OperationId
                    AND operation."OperationTypeId" = 2
                    AND operation."OperationStatusTypeId" IN (1, 2)
                    AND operation."AttentionUrl" IS NOT NULL
                    AND (
                        @AcquisitionRequestId::bigint IS NULL
                        OR EXISTS (
                            SELECT
                                1
                            FROM
                                "AcquisitionReleases" AS release
                                JOIN "RequestTargets" AS target ON target."WantedItemId" = release."WantedItemId"
                                JOIN "AcquisitionRequests" AS request ON request."Id" = target."AcquisitionRequestId"
                                JOIN "ProfileWorks" AS visible ON visible."WorkId" = request."WorkId" AND visible."ProfileId" = request."RequestedByProfileId"
                                JOIN "InstanceSettings" AS settings ON settings."UsersConfirmSources"
                                JOIN "Accounts" AS account ON account."Id" = @AccountId AND account."MayConfirmSources"
                            WHERE
                                release."Id" = operation."AcquisitionReleaseId"
                                AND request."Id" = @AcquisitionRequestId
                                AND request."RequestedByProfileId" = @ProfileId
                        )
                    );
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw data.AcquisitionRequestId is null ? new DataValidationException(nameof(data.OperationId), "invalid_transition") : new KeyNotFoundException("No waiting download may be confirmed.");
            }
        }

        public static async Task<bool> IsDownloadImportedAsync(this LogicContext ctx, DownloadOperationParameters data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    operation."OperationStatusTypeId" = 3 AS "IsFinished"
                FROM
                    "Operations" AS operation
                WHERE
                    operation."Id" = @OperationId;
                """;
            sql.Parameters.Add(data);
            return (await ctx.ReadSql.ReadOptionalAsync<DownloadFinishedData>(sql, ct))?.IsFinished ?? false;
        }

        // A direct download's working files may go after import or a definitive failure, never while awaiting review.
        public static async Task<bool> IsDownloadTerminalAsync(this LogicContext ctx, DownloadOperationParameters data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    operation."OperationStatusTypeId" IN (3, 4) AS "IsFinished"
                FROM
                    "Operations" AS operation
                WHERE
                    operation."Id" = @OperationId;
                """;
            sql.Parameters.Add(data);
            return (await ctx.ReadSql.ReadOptionalAsync<DownloadFinishedData>(sql, ct))?.IsFinished ?? false;
        }

        // A file of the release is in the library while its download still waits for a person: the release is imported, the download stays.
        public static async Task MarkDownloadReleaseImportedAsync(this LogicContext ctx, DownloadOperationParameters data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AcquisitionReleases" AS release
                SET
                    "AcquisitionReleaseStatusTypeId" = 2,
                    "ReasonKey" = NULL,
                    "UpdatedAt" = now()
                FROM
                    "Operations" AS operation
                WHERE
                    operation."Id" = @OperationId
                    AND operation."OperationTypeId" = 2
                    AND release."Id" = operation."AcquisitionReleaseId"
                    AND release."AcquisitionReleaseStatusTypeId" = 1;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task CompleteDownloadAsync(this LogicContext ctx, DownloadOperationParameters data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH completed AS (
                    UPDATE
                        "Operations" AS operation
                    SET
                        "OperationStatusTypeId" = 3,
                        "ProgressPercent" = 100,
                        "FinishedAt" = now(),
                        "AttentionKey" = NULL,
                        "AttentionUrl" = NULL,
                        "AttentionProposal" = NULL,
                        "SourceLinkUrl" = NULL,
                        "DownloadWaitUntil" = NULL,
                        "EtaSeconds" = NULL
                    WHERE
                        operation."Id" = @OperationId
                        AND operation."OperationTypeId" = 2
                        AND operation."OperationStatusTypeId" = 2
                    RETURNING
                        operation."AcquisitionReleaseId"
                ), imported AS (
                    UPDATE
                        "AcquisitionReleases" AS release
                    SET
                        "AcquisitionReleaseStatusTypeId" = 2,
                        "ReasonKey" = NULL,
                        "UpdatedAt" = now()
                    FROM
                        completed
                    WHERE
                        release."Id" = completed."AcquisitionReleaseId"
                    RETURNING
                        release."WantedItemId"
                )
                UPDATE
                    "WantedItems" AS wanted
                SET
                    "LastOutcomeKey" = 'imported'
                FROM
                    imported
                WHERE
                    wanted."Id" = imported."WantedItemId"
                RETURNING
                    wanted."Id" AS "WantedItemId";
                """;
            sql.Parameters.Add(data);
            if (await ctx.ReadOptionalAsync<WantedItemParameters>(sql, ct) is not { } wanted)
            {
                return;
            }

            // Requesters hear about every arrival, not only the last one.
            await ctx.NotifyRequestersAsync(new WantedNotificationData(wanted.WantedItemId, NotificationType.MediaAvailable), ct);
            await ctx.CompleteRequestsAsync(wanted, ct);
        }

        // Requests complete once their Work has media and no monitored aired episode or volume is missing.
        internal static async Task CompleteRequestsAsync(this LogicContext ctx, WantedItemParameters data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AcquisitionRequests" AS request
                SET
                    "AcquisitionRequestStatusTypeId" = 6,
                    "UpdatedAt" = now(),
                    "Version" = request."Version" + 1
                WHERE
                    request."Id" IN (
                        SELECT
                            asked."AcquisitionRequestId"
                        FROM
                            "RequestTargets" AS asked
                        WHERE
                            asked."WantedItemId" = @WantedItemId
                    )
                    AND request."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 5
                    -- A request for e-book and audiobook waits for both.
                    AND (request."IsPartial" OR NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "RequestTargets" AS target
                            JOIN "WantedItems" AS wanted ON wanted."Id" = target."WantedItemId"
                            JOIN "Works" AS work ON work."Id" = wanted."WorkId"
                        WHERE
                            target."AcquisitionRequestId" = request."Id"
                            AND NOT (
                            EXISTS (
                                SELECT
                                    1
                                FROM
                                    "MediaAssets" AS asset
                                    JOIN "StoredFiles" AS available ON available."MediaAssetId" = asset."Id" AND available."MissingSince" IS NULL
                                WHERE
                                    asset."WorkId" = work."Id"
                                    AND (work."MediaTypeId" <> 3 OR (asset."MediaAssetTypeId" = 2) = wanted."IsAudiobook")
                            )
                            AND NOT EXISTS (
                                SELECT
                                    1
                                FROM
                                    "WorkUnits" AS unit
                                WHERE
                                    unit."WorkId" = work."Id"
                                    AND unit."IsMonitored" AND (unit."WorkUnitTypeId" = 2 OR unit."WorkUnitTypeId" = 3 AND work."MediaSubtypeId" = 2)
                                    AND (unit."ReleasedOn" <= current_date OR unit."WorkUnitTypeId" = 3 AND unit."ReleasedOn" IS NULL)
                                    AND NOT EXISTS (
                                        SELECT
                                            1
                                        FROM
                                            "MediaAssets" AS asset
                                            JOIN "StoredFiles" AS available ON available."MediaAssetId" = asset."Id" AND available."MissingSince" IS NULL
                                        WHERE
                                            asset."WorkUnitId" = unit."Id"
                                            AND (work."MediaTypeId" <> 3 OR (asset."MediaAssetTypeId" = 2) = wanted."IsAudiobook")
                                    )
                            )
                            )
                    ))
                    -- One for single seasons or episodes waits for those alone.
                    AND (NOT request."IsPartial" OR (
                        SELECT
                            coalesce(bool_or(here."IsHere"), FALSE) AND NOT coalesce(bool_or(NOT here."IsHere" AND unit."ReleasedOn" <= current_date), FALSE)
                        FROM
                            "WorkUnits" AS unit
                            CROSS JOIN LATERAL (
                                SELECT
                                    EXISTS (
                                        SELECT
                                            1
                                        FROM
                                            "MediaAssets" AS asset
                                            JOIN "StoredFiles" AS available ON available."MediaAssetId" = asset."Id" AND available."MissingSince" IS NULL
                                        WHERE
                                            asset."WorkUnitId" = unit."Id"
                                    ) AS "IsHere"
                            ) AS here
                        WHERE
                            unit."WorkId" = request."WorkId"
                            AND unit."WorkUnitTypeId" = 2
                            AND EXISTS (
                                SELECT
                                    1
                                FROM
                                    "AcquisitionRequestUnits" AS part
                                WHERE
                                    part."AcquisitionRequestId" = request."Id"
                                    AND part."WorkUnitId" IN (unit."Id", unit."ParentWorkUnitId")
                            )
                    ));
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static Task<LibraryRootLocationData?> ReadImportRootAsync(this LogicContext ctx, long wantedItemId, CancellationToken ct)
        {
            // The target's chosen library, else the first one of its type and enabled subtype.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    root."Id",
                    root."MediaTypeId",
                    root."MediaSubtypeId",
                    root."StorageMountId",
                    root."RelativePath"
                FROM
                    "WantedItems" AS wanted
                    JOIN "Works" AS work ON work."Id" = wanted."WorkId"
                    LEFT JOIN "WorkClasses" AS class ON class."WorkId" = work."Id"
                    JOIN "LibraryRoots" AS root ON root."MediaTypeId" = work."MediaTypeId"
                    JOIN "StorageMounts" AS mount ON mount."Id" = root."StorageMountId"
                WHERE
                    wanted."Id" = @WantedItemId
                    AND NOT mount."IsReadOnly"
                    AND (root."Id" = wanted."LibraryRootId" OR root."MediaSubtypeId" IS NOT DISTINCT FROM CASE WHEN class."WorkId" IS NULL THEN work."MediaSubtypeId" ELSE class."MediaSubtypeId" END)
                ORDER BY
                    root."Id" = wanted."LibraryRootId" DESC NULLS LAST,
                    root."Id"
                LIMIT 1;
                """;
            sql.Parameters.Add(new WantedItemParameters(wantedItemId));
            return ctx.ReadSql.ReadOptionalAsync<LibraryRootLocationData>(sql, ct);
        }

        public static Task<IReadOnlyList<SameSizeFileData>> ReadSameSizeFilesAsync(this LogicContext ctx, SameSizeFileSearchData data, CancellationToken ct)
        {
            // Present video files of one film or episode that could be the file an import is about to place, oldest first.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."Id",
                    asset."Id" AS "MediaAssetId",
                    file."RelativePath"
                FROM
                    "MediaAssets" AS asset
                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id"
                WHERE
                    asset."WorkId" = @WorkId
                    AND file."LibraryRootId" = @LibraryRootId
                    AND file."SizeBytes" = @SizeBytes
                    AND file."MissingSince" IS NULL
                    AND NOT file."IsSubtitle"
                    AND (
                        @UnitNumber::numeric IS NULL AND asset."WorkUnitId" IS NULL
                        OR EXISTS (
                            SELECT
                                1
                            FROM
                                "MediaAssetUnitCoverage" AS coverage
                                JOIN "WorkUnits" AS unit ON unit."Id" = coverage."WorkUnitId"
                                LEFT JOIN "WorkUnits" AS parent ON parent."Id" = unit."ParentWorkUnitId"
                            WHERE
                                coverage."MediaAssetId" = asset."Id"
                                AND unit."WorkUnitTypeId" = @WorkUnitTypeId
                                AND unit."Number" = @UnitNumber
                                AND parent."Number" IS NOT DISTINCT FROM @ParentUnitNumber
                        )
                    )
                ORDER BY
                    file."Id";
                """;
            sql.Parameters.Add(data);
            return ctx.ReadSql.ReadListAsync<SameSizeFileData>(sql, ct);
        }

        public static Task<StoredFileIdData?> ReadStoredFileIdAsync(this LogicContext ctx, LibraryFilePathData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."Id"
                FROM
                    "StoredFiles" AS file
                WHERE
                    file."LibraryRootId" = @LibraryRootId
                    AND file."RelativePath" = @RelativePath
                    AND file."MediaAssetId" IS NULL;
                """;
            sql.Parameters.Add(data);
            return ctx.ReadOptionalAsync<StoredFileIdData>(sql, ct);
        }

        private static async Task AdvanceRequestsAsync(this LogicContext ctx, RequestProgressData data, CancellationToken ct)
        {
            // Approved requests follow their shared target forward only.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AcquisitionRequests" AS request
                SET
                    "AcquisitionRequestStatusTypeId" = @AcquisitionRequestStatusTypeId,
                    "UpdatedAt" = now(),
                    "Version" = request."Version" + 1
                FROM
                    "RequestTargets" AS target
                WHERE
                    target."WantedItemId" = @WantedItemId
                    AND request."Id" = target."AcquisitionRequestId"
                    AND request."AcquisitionRequestStatusTypeId" BETWEEN 2 AND @AcquisitionRequestStatusTypeId - 1;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
