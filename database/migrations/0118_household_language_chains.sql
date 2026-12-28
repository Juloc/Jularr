-- A disabled account wants nothing: its languages are neither searched for nor kept.
CREATE OR REPLACE VIEW "ProfileLanguages" AS
SELECT
    profile."Id" AS "ProfileId",
    coalesce(profile."FirstContentLanguage", CASE WHEN lower(split_part(locale."Locale", '-', 1)) ~ '^[a-z]{2}$' THEN lower(split_part(locale."Locale", '-', 1)) ELSE 'en' END)::varchar(2) AS "FirstLanguage",
    profile."SecondContentLanguage" AS "SecondLanguage",
    profile."LanguageUsesOriginal" AS "UsesOriginal"
FROM "Profiles" AS profile
    JOIN "UiLocales" AS locale ON locale."Id" = profile."UiLocaleId"
    JOIN "Accounts" AS account ON account."Id" = profile."OwnerAccountId" AND account."IsEnabled";

CREATE TRIGGER "TR_Accounts_WantedState_Update" AFTER UPDATE OF "IsEnabled" ON "Accounts" FOR EACH ROW
    WHEN (OLD."IsEnabled" IS DISTINCT FROM NEW."IsEnabled") EXECUTE FUNCTION "RequestWantedState"();

-- What a video file's languages are read from: its evidence and the sound tracks read from it, one without a language as null (it could be any, so "AudioLanguageCodes"
-- would not do). Apart from "Evidence", so the custom formats are not evaluated again. A scalar subquery: it costs nothing where the column is not asked for.
CREATE OR REPLACE VIEW "StoredFileFormatEvidence" AS
SELECT file."Id" AS "StoredFileId", work."Id" AS "WorkId", asset."WorkUnitId", work."MediaTypeId", file."QualityKey", facts."Evidence",
    CASE WHEN work."MediaTypeId" IN (1, 2) THEN coalesce(facts."Evidence" || (
        SELECT jsonb_build_object('Audio', jsonb_agg(DISTINCT track."Language"))
        FROM "MediaTracks" AS track
        WHERE track."StoredFileId" = file."Id" AND track."MediaTrackTypeId" = 2
        HAVING count(*) > 0
    ), facts."Evidence") ELSE facts."Evidence" END AS "LanguageEvidence"
FROM "StoredFiles" AS file
    JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId"
    JOIN "Works" AS work ON work."Id" = asset."WorkId"
    LEFT JOIN LATERAL (
        SELECT taken."IndexerFlags"
        FROM "AcquisitionReleases" AS taken JOIN "WantedItems" AS wanted ON wanted."Id" = taken."WantedItemId"
        WHERE wanted."WorkId" = work."Id" AND left(taken."Title", 500) = file."ReleaseName"
        ORDER BY taken."Id" DESC LIMIT 1
    ) AS release ON TRUE
    CROSS JOIN LATERAL (
        SELECT jsonb_build_object(
            'ReleaseName', coalesce(file."ReleaseName", file."RelativePath"),
            'SizeBytes', file."SizeBytes",
            'IndexerFlags', coalesce(release."IndexerFlags", '{}'::varchar[]),
            'Movie', work."MediaTypeId" = 1,
            'MediaTypeId', work."MediaTypeId",
            'OriginalLanguage', work."OriginalLanguage",
            'Year', work."ReleaseYear"
        ) AS "Evidence"
    ) AS facts
WHERE file."MissingSince" IS NULL AND NOT file."IsSubtitle";

-- A video that came with a season pack or multi-episode release: beside a present file that is as good or better, it goes again (ReplacementLogic).
ALTER TABLE "PendingReplacements" ADD COLUMN IF NOT EXISTS "IsFromCollection" boolean NOT NULL DEFAULT FALSE;

-- A release a person chose by hand: what it brings is kept, also when it is a pack (LibraryReplacements).
ALTER TABLE "AcquisitionReleases" ADD COLUMN IF NOT EXISTS "IsChosenByHand" boolean NOT NULL DEFAULT FALSE;

-- The household's first languages hold for requested films and series too: a request's chain comes first, the monitored chains follow it, so another account's language is still wanted.
-- Books and everything else keep the chains as in 0087; a title's own chain still replaces every other source.
-- The request of a disabled account counts only for a title nobody else wants in a language.
CREATE OR REPLACE VIEW "WantedItemChains" AS
WITH sources AS (
    SELECT own."WantedItemId", own."FirstLanguage", own."SecondLanguage", own."UsesOriginal", 0::bigint AS "Rank", 0 AS "Source", FALSE AS "IsDisabled"
    FROM "WantedItemLanguageChains" AS own
    UNION ALL
    SELECT target."WantedItemId", coalesce(request."ContentLanguage", lower(split_part(locale."Locale", '-', 1)))::varchar(2),
        (CASE WHEN requester."FirstContentLanguage" = coalesce(request."ContentLanguage", lower(split_part(locale."Locale", '-', 1))) THEN requester."SecondContentLanguage" END)::varchar(2),
        coalesce(requester."LanguageUsesOriginal", TRUE), request."Id", 0, coalesce(NOT account."IsEnabled", FALSE)
    FROM "RequestTargets" AS target
        JOIN "AcquisitionRequests" AS request ON request."Id" = target."AcquisitionRequestId" AND request."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 6
        JOIN "UiLocales" AS locale ON locale."Id" = request."UiLocaleId"
        LEFT JOIN "Profiles" AS requester ON requester."Id" = request."RequestedByProfileId"
        LEFT JOIN "Accounts" AS account ON account."Id" = requester."OwnerAccountId"
    WHERE NOT EXISTS (SELECT 1 FROM "WantedItemLanguageChains" AS own WHERE own."WantedItemId" = target."WantedItemId")
    UNION ALL
    SELECT wanted."Id", chain."FirstLanguage", chain."SecondLanguage", chain."UsesOriginal", chain."ProfileId", 1, FALSE
    FROM "WantedItems" AS wanted
        JOIN "Works" AS work ON work."Id" = wanted."WorkId"
        CROSS JOIN "InstanceSettings" AS settings
        CROSS JOIN "ProfileLanguages" AS chain
    WHERE settings."MonitoredLanguageModeId" = 1
        AND NOT EXISTS (SELECT 1 FROM "WantedItemLanguageChains" AS own WHERE own."WantedItemId" = wanted."Id")
        AND (work."MediaTypeId" IN (1, 2) OR NOT EXISTS (
            SELECT 1 FROM "RequestTargets" AS target
                JOIN "AcquisitionRequests" AS request ON request."Id" = target."AcquisitionRequestId" AND request."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 6
            WHERE target."WantedItemId" = wanted."Id"))
    UNION ALL
    SELECT wanted."Id", settings."MonitoredFirstLanguage", settings."MonitoredSecondLanguage", settings."MonitoredUsesOriginal", 0, 1, FALSE
    FROM "WantedItems" AS wanted
        JOIN "Works" AS work ON work."Id" = wanted."WorkId"
        CROSS JOIN "InstanceSettings" AS settings
    WHERE settings."MonitoredLanguageModeId" = 2 AND settings."MonitoredFirstLanguage" IS NOT NULL
        AND NOT EXISTS (SELECT 1 FROM "WantedItemLanguageChains" AS own WHERE own."WantedItemId" = wanted."Id")
        AND (work."MediaTypeId" IN (1, 2) OR NOT EXISTS (
            SELECT 1 FROM "RequestTargets" AS target
                JOIN "AcquisitionRequests" AS request ON request."Id" = target."AcquisitionRequestId" AND request."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 6
            WHERE target."WantedItemId" = wanted."Id"))
), counted AS (
    SELECT sources.*, bool_and(sources."IsDisabled") OVER (PARTITION BY sources."WantedItemId") AS "IsOnlyDisabled"
    FROM sources
), first_of_each AS (
    SELECT DISTINCT ON (sources."WantedItemId", sources."FirstLanguage") sources.*
    FROM counted AS sources
    WHERE NOT sources."IsDisabled" OR sources."IsOnlyDisabled"
    ORDER BY sources."WantedItemId", sources."FirstLanguage", sources."Source", sources."Rank"
)
SELECT
    first_of_each."WantedItemId",
    first_of_each."FirstLanguage",
    first_of_each."SecondLanguage",
    first_of_each."UsesOriginal",
    row_number() OVER (PARTITION BY first_of_each."WantedItemId" ORDER BY first_of_each."Source", first_of_each."Rank", first_of_each."FirstLanguage")::integer AS "Position"
FROM first_of_each;

-- The films and episodes whose present files state their audio but lack a first language of the target's chains: a release that has it may come beside them (the feed offers it).
-- A file that states no audio (a library file without a release name, a work without an original language for an untagged name) covers every language: it is never searched for.
-- IsFirstMissing: the language of the chain at position 1 is not there (the Wanted list shows these); otherwise only a later one is.
ALTER VIEW "WantedVideoLanguages" RENAME COLUMN "IsNoneCovered" TO "IsFirstMissing";

CREATE OR REPLACE VIEW "WantedVideoLanguages" AS
WITH firsts AS MATERIALIZED (
    SELECT
        chain."WantedItemId",
        array_agg(DISTINCT chain."FirstLanguage"::text) AS "Firsts",
        min(chain."FirstLanguage"::text) FILTER (WHERE chain."Position" = 1) AS "Leading"
    FROM
        "WantedItemChains" AS chain
    GROUP BY
        chain."WantedItemId"
), coverage AS MATERIALIZED (
    -- Once: joined as it is, the view is evaluated again for every file.
    SELECT
        covered_unit."MediaAssetId",
        covered_unit."WorkUnitId"
    FROM
        "MediaAssetUnitCoverage" AS covered_unit
), present AS MATERIALIZED (
    SELECT
        wanted."Id" AS "WantedItemId",
        coverage."WorkUnitId",
        available."ReleaseLanguages"
    FROM
        "WantedItems" AS wanted
        JOIN "Works" AS work ON work."Id" = wanted."WorkId" AND work."MediaTypeId" IN (1, 2)
        JOIN "MediaAssets" AS asset ON asset."WorkId" = work."Id"
        JOIN "StoredFiles" AS available ON available."MediaAssetId" = asset."Id" AND available."MissingSince" IS NULL AND cardinality(available."ReleaseLanguages") > 0
        LEFT JOIN coverage ON coverage."MediaAssetId" = asset."Id"
        LEFT JOIN "WorkUnits" AS unit ON unit."Id" = coverage."WorkUnitId"
    WHERE
        unit."Id" IS NULL OR unit."IsMonitored"
), covered AS (
    SELECT
        present."WantedItemId",
        present."WorkUnitId",
        array_agg(DISTINCT language) AS "Languages"
    FROM
        present
        CROSS JOIN LATERAL unnest(present."ReleaseLanguages") AS language
    GROUP BY
        present."WantedItemId", present."WorkUnitId"
)
SELECT
    covered."WantedItemId",
    covered."WorkUnitId",
    NOT (firsts."Leading" = ANY (covered."Languages"::text[])) AS "IsFirstMissing"
FROM
    covered
    JOIN firsts ON firsts."WantedItemId" = covered."WantedItemId"
    JOIN "WantedItemProfiles" AS resolved ON resolved."WantedItemId" = covered."WantedItemId"
    JOIN "AcquisitionProfiles" AS profile ON profile."Id" = resolved."AcquisitionProfileId"
WHERE
    (profile."Definition" ->> 'UpgradeAllowed')::boolean
    AND NOT (firsts."Firsts" <@ covered."Languages"::text[]);

-- The stored states are worked out again with the new chains.
INSERT INTO "WantedStateRequests" ("RequestedAt") SELECT now() WHERE NOT EXISTS (SELECT 1 FROM "WantedStateRequests");
