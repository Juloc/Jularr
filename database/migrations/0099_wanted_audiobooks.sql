-- Getting audiobooks (docs/plans/audiobooks.md): a book can be wished as e-book, as audiobook, or both. The two are separate wishes of one Work;
-- an e-book file never fulfils the audiobook wish and an audio file never the e-book wish.

ALTER TABLE "WantedItems" ADD COLUMN IF NOT EXISTS "IsAudiobook" boolean NOT NULL DEFAULT FALSE CHECK (NOT "IsAudiobook" OR "GamePlatformId" IS NULL);
DROP INDEX IF EXISTS "UX_WantedItems_Target";
CREATE UNIQUE INDEX "UX_WantedItems_Target" ON "WantedItems" ("WorkId", "GamePlatformId", "IsAudiobook") NULLS NOT DISTINCT;

-- What a request asks for. Every running request of a profile for a title asks for something no other one of them asks for.
ALTER TABLE "AcquisitionRequests" ADD COLUMN IF NOT EXISTS "IsEbookWanted" boolean NOT NULL DEFAULT TRUE;
ALTER TABLE "AcquisitionRequests" ADD COLUMN IF NOT EXISTS "IsAudiobookWanted" boolean NOT NULL DEFAULT FALSE CHECK ("IsEbookWanted" OR "IsAudiobookWanted");
DROP INDEX IF EXISTS "UX_AcquisitionRequests_ActiveIntent";
CREATE UNIQUE INDEX "UX_AcquisitionRequests_ActiveIntent"
    ON "AcquisitionRequests" ("RequestedByProfileId", "WorkId", "UiLocaleId", "GamePlatformId", "IsEbookWanted", "IsAudiobookWanted") NULLS NOT DISTINCT
    WHERE "AcquisitionRequestStatusTypeId" IN (1, 2, 3, 4, 5) AND "RequestedByProfileId" IS NOT NULL;

-- The administrators' list: a wished book is there when each kind it is wished as is there.
CREATE OR REPLACE VIEW "WorkListEntries" AS
SELECT
    work."Id",
    work."MediaTypeId",
    work."MediaSubtypeId",
    work."CanonicalTitle",
    work."ReleaseYear"::integer AS "ReleaseYear",
    work."CreatedAt",
    target."Id" AS "WantedItemId",
    coalesce(target."Targets", 0) AS "TargetCount",
    coalesce(target."IsMonitored", FALSE) AS "IsMonitored",
    target."AcquisitionProfileId",
    target."LibraryRootId",
    profile."Name" AS "ProfileName",
    coalesce(targetRoot."Name", fileRoot."Name") AS "LibraryName",
    coalesce(files."FileCount", 0) AS "FileCount",
    coalesce(files."SizeBytes", 0) AS "SizeBytes",
    CASE
        WHEN download."IsDownloading" THEN 3
        WHEN files."FileCount" > 0 AND (target."Id" IS NULL OR work."MediaTypeId" <> 3
            OR (NOT target."NeedsEbook" OR files."HasNonAudio") AND (NOT target."NeedsAudiobook" OR files."HasAudio")) AND NOT EXISTS (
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
                        JOIN "StoredFiles" AS present ON present."MediaAssetId" = asset."Id" AND present."MissingSince" IS NULL
                    WHERE
                        asset."WorkUnitId" = unit."Id"
                        AND asset."MediaAssetTypeId" <> 2
                )
        ) THEN 1
        WHEN coalesce(target."IsMonitored", FALSE) THEN 2
        ELSE 4
    END::smallint AS "WorkListStatusId"
FROM
    "Works" AS work
    LEFT JOIN LATERAL (
        SELECT
            (array_agg(wanted."Id" ORDER BY wanted."IsAudiobook", wanted."Id"))[1] AS "Id",
            (array_agg(wanted."AcquisitionProfileId" ORDER BY wanted."IsAudiobook", wanted."Id"))[1] AS "AcquisitionProfileId",
            (array_agg(wanted."LibraryRootId" ORDER BY wanted."IsAudiobook", wanted."Id"))[1] AS "LibraryRootId",
            count(*)::integer AS "Targets",
            bool_or(NOT wanted."IsPaused") AS "IsMonitored",
            -- A paused wish of one kind does not keep a book from being there while the other kind is wished too.
            coalesce(bool_or(NOT wanted."IsAudiobook" AND NOT wanted."IsPaused"), FALSE) OR bool_and(NOT wanted."IsAudiobook") AS "NeedsEbook",
            coalesce(bool_or(wanted."IsAudiobook" AND NOT wanted."IsPaused"), FALSE) OR bool_and(wanted."IsAudiobook") AS "NeedsAudiobook"
        FROM
            "WantedItems" AS wanted
        WHERE
            wanted."WorkId" = work."Id"
        HAVING
            count(*) > 0
    ) AS target ON TRUE
    LEFT JOIN "AcquisitionProfiles" AS profile ON profile."Id" = target."AcquisitionProfileId"
    LEFT JOIN "LibraryRoots" AS targetRoot ON targetRoot."Id" = target."LibraryRootId"
    LEFT JOIN LATERAL (
        SELECT
            count(*)::integer AS "FileCount",
            sum(file."SizeBytes")::bigint AS "SizeBytes",
            (array_agg(file."LibraryRootId" ORDER BY file."Id"))[1] AS "LibraryRootId",
            bool_or(asset."MediaAssetTypeId" <> 2) AS "HasNonAudio",
            bool_or(asset."MediaAssetTypeId" = 2) AS "HasAudio"
        FROM
            "MediaAssets" AS asset
            JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
        WHERE
            asset."WorkId" = work."Id"
    ) AS files ON TRUE
    LEFT JOIN "LibraryRoots" AS fileRoot ON fileRoot."Id" = files."LibraryRootId"
    LEFT JOIN LATERAL (
        SELECT
            EXISTS (
                SELECT
                    1
                FROM
                    "WantedItems" AS wanted
                    JOIN "AcquisitionReleases" AS release ON release."WantedItemId" = wanted."Id"
                    JOIN "Operations" AS operation ON operation."AcquisitionReleaseId" = release."Id"
                WHERE
                    wanted."WorkId" = work."Id"
                    AND operation."OperationStatusTypeId" IN (1, 2)
            ) AS "IsDownloading"
    ) AS download ON TRUE;

-- An audio file of a book calls for no quality upgrade, and neither does an audiobook wish.
CREATE OR REPLACE VIEW "WantedUnitsBelowCutoff" AS
WITH present_assets AS MATERIALIZED (
    SELECT
        asset."WorkId",
        asset."WorkVersionId",
        asset."MediaAssetTypeId",
        coverage."WorkUnitId",
        available."Id" AS "StoredFileId",
        available."QualityKey",
        available."ReleaseLanguages"
    FROM
        "StoredFiles" AS available
        JOIN "MediaAssets" AS asset ON asset."Id" = available."MediaAssetId"
        LEFT JOIN "MediaAssetUnitCoverage" AS coverage ON coverage."MediaAssetId" = asset."Id"
    WHERE
        available."MissingSince" IS NULL
)
SELECT wanted."Id" AS "WantedItemId", asset."WorkUnitId"
FROM "WantedItems" AS wanted
    JOIN "Works" AS work ON work."Id" = wanted."WorkId"
    JOIN "WantedItemProfiles" AS resolved ON resolved."WantedItemId" = wanted."Id"
    JOIN "AcquisitionProfiles" AS profile ON profile."Id" = resolved."AcquisitionProfileId"
    JOIN present_assets AS asset ON asset."WorkId" = work."Id"
    JOIN jsonb_array_elements_text(profile."Definition" -> 'QualityOrder') WITH ORDINALITY AS quality ("Key", "Position")
        ON lower(quality."Key") = lower(asset."QualityKey")
        OR EXISTS (
            SELECT 1
            FROM jsonb_array_elements(coalesce(profile."Definition" -> 'QualityGroups', '[]'::jsonb)) AS grouped
                CROSS JOIN jsonb_array_elements_text(grouped -> 'Qualities') AS member ("Key")
            WHERE 'group:' || (grouped ->> 'Id') = quality."Key"
                AND lower(member."Key") = lower(asset."QualityKey")
        )
    LEFT JOIN "WorkUnits" AS unit ON unit."Id" = asset."WorkUnitId"
    LEFT JOIN LATERAL (
        SELECT score."FormatScore", score."IsComplete"
        FROM "StoredFileProfileScores" AS score
        WHERE score."StoredFileId" = asset."StoredFileId" AND score."AcquisitionProfileId" = profile."Id"
        OFFSET 0
    ) AS scores ON TRUE
    CROSS JOIN LATERAL (
        SELECT EXISTS (
            SELECT 1 FROM "RequestTargets" AS target
                JOIN "AcquisitionRequests" AS request ON request."Id" = target."AcquisitionRequestId"
                JOIN "UiLocales" AS locale ON locale."Id" = request."UiLocaleId"
            WHERE target."WantedItemId" = wanted."Id" AND request."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 6
                AND lower(split_part(locale."Locale", '-', 1)) = ANY(asset."ReleaseLanguages")
        ) AS "IsRequestedLanguage"
    ) AS preferred
WHERE (profile."Definition" ->> 'UpgradeAllowed')::boolean
    AND (unit."Id" IS NULL OR unit."IsMonitored")
    AND (work."MediaTypeId" <> 3 OR asset."MediaAssetTypeId" <> 2)
    AND NOT wanted."IsAudiobook"
    AND (wanted."GamePlatformId" IS NULL OR EXISTS (
        SELECT 1 FROM "GameReleases" AS game
        WHERE game."WorkVersionId" = asset."WorkVersionId" AND game."GamePlatformId" = wanted."GamePlatformId"
    ))
GROUP BY wanted."Id", asset."WorkUnitId", profile."Definition", work."MediaTypeId", work."MediaSubtypeId"
HAVING min(quality."Position") > coalesce((
    SELECT cutoff."Position"
    FROM jsonb_array_elements_text(profile."Definition" -> 'QualityOrder') WITH ORDINALITY AS cutoff ("Key", "Position")
    WHERE lower(cutoff."Key") = lower(profile."Definition" ->> 'UpgradeCutoffQuality')
    LIMIT 1
), 1)
OR bool_and(coalesce(scores."IsComplete", FALSE))
    AND (array_agg(scores."FormatScore" ORDER BY quality."Position", scores."FormatScore" DESC))[1]
        < coalesce((profile."Definition" ->> 'CutoffFormatScore')::integer, 0)
OR work."MediaTypeId" = 3 AND work."MediaSubtypeId" IS DISTINCT FROM 2
    AND EXISTS (
        SELECT 1 FROM "RequestTargets" AS target
            JOIN "AcquisitionRequests" AS request ON request."Id" = target."AcquisitionRequestId"
        WHERE target."WantedItemId" = wanted."Id" AND request."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 6
    )
    AND NOT (array_agg(preferred."IsRequestedLanguage" ORDER BY quality."Position", scores."FormatScore" DESC, preferred."IsRequestedLanguage" DESC))[1];

-- An audio file's language covers only the audiobook wish, any other file only the e-book wish.
CREATE OR REPLACE VIEW "WantedBookLanguages" AS
WITH books AS MATERIALIZED (
    SELECT
        wanted."Id" AS "WantedItemId",
        wanted."WorkId",
        wanted."IsAudiobook"
    FROM
        "WantedItems" AS wanted
    WHERE
        (SELECT work."MediaTypeId" = 3 AND work."MediaSubtypeId" IS DISTINCT FROM 2 FROM "Works" AS work WHERE work."Id" = wanted."WorkId")
), wanted_languages AS (
    SELECT
        chain."WantedItemId",
        chain."FirstLanguage"::text AS "Language",
        chain."Position"
    FROM
        books
        JOIN "WantedItemChains" AS chain ON chain."WantedItemId" = books."WantedItemId"
), present_files AS (
    SELECT
        books."WantedItemId",
        file."Id" AS "StoredFileId",
        coalesce(file."ReleaseLanguages", '{}'::varchar[]) AS "Languages"
    FROM
        books
        JOIN "MediaAssets" AS asset ON asset."WorkId" = books."WorkId"
        JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
    WHERE
        books."WantedItemId" IN (SELECT "WantedItemId" FROM wanted_languages)
        AND (asset."MediaAssetTypeId" = 2) = books."IsAudiobook"
), named AS (
    SELECT
        wanted_languages."WantedItemId",
        wanted_languages."Language",
        wanted_languages."Position",
        EXISTS (
            SELECT 1 FROM present_files AS present
            WHERE present."WantedItemId" = wanted_languages."WantedItemId" AND wanted_languages."Language" = ANY (present."Languages")
        )
        OR EXISTS (
            SELECT 1
            FROM "AcquisitionReleases" AS taken
                JOIN present_files AS present ON present."WantedItemId" = taken."WantedItemId"
                JOIN "StoredFiles" AS file ON file."Id" = present."StoredFileId" AND file."ReleaseName" = left(taken."Title", 500)
            WHERE taken."WantedItemId" = wanted_languages."WantedItemId" AND taken."TargetLanguage" = wanted_languages."Language"
        ) AS "IsNamed"
    FROM
        wanted_languages
), unnamed AS (
    SELECT
        present."WantedItemId",
        count(*)::integer AS "Files"
    FROM
        present_files AS present
    WHERE
        cardinality(present."Languages") = 0
        AND NOT EXISTS (
            SELECT 1
            FROM "AcquisitionReleases" AS taken
                JOIN "StoredFiles" AS file ON file."Id" = present."StoredFileId" AND file."ReleaseName" = left(taken."Title", 500)
            WHERE taken."WantedItemId" = present."WantedItemId" AND taken."TargetLanguage" IS NOT NULL
        )
    GROUP BY
        present."WantedItemId"
), ranked AS (
    SELECT
        named.*,
        CASE WHEN NOT named."IsNamed" THEN row_number() OVER (PARTITION BY named."WantedItemId" ORDER BY named."Position") END AS "UncoveredPosition"
    FROM
        named
)
SELECT
    ranked."WantedItemId",
    ranked."Language",
    ranked."Position",
    ranked."IsNamed" OR ranked."UncoveredPosition" <= coalesce(unnamed."Files", 0) AS "IsCovered"
FROM
    ranked
    LEFT JOIN unnamed ON unnamed."WantedItemId" = ranked."WantedItemId";

-- The kept wanted states come from these views: the worker works them out again.
INSERT INTO "WantedStateRequests" ("RequestedAt") SELECT now() WHERE NOT EXISTS (SELECT 1 FROM "WantedStateRequests");
