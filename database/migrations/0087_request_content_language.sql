-- The language a request is searched in, where it differs from the language of the interface it was made in: the requester's audio language, or one they chose later.
-- NULL: the interface language, as before.
ALTER TABLE "AcquisitionRequests" ADD COLUMN "ContentLanguage" varchar(2) NULL CHECK ("ContentLanguage" ~ '^[a-z]{2}$');

-- The chains as in 0046, with the request's own language where it has one.
CREATE OR REPLACE VIEW "WantedItemChains" AS
WITH sources AS (
    SELECT own."WantedItemId", own."FirstLanguage", own."SecondLanguage", own."UsesOriginal", 0::bigint AS "Rank"
    FROM "WantedItemLanguageChains" AS own
    UNION ALL
    SELECT target."WantedItemId", coalesce(request."ContentLanguage", lower(split_part(locale."Locale", '-', 1)))::varchar(2),
        (CASE WHEN requester."FirstContentLanguage" = coalesce(request."ContentLanguage", lower(split_part(locale."Locale", '-', 1))) THEN requester."SecondContentLanguage" END)::varchar(2),
        coalesce(requester."LanguageUsesOriginal", TRUE), request."Id"
    FROM "RequestTargets" AS target
        JOIN "AcquisitionRequests" AS request ON request."Id" = target."AcquisitionRequestId" AND request."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 6
        JOIN "UiLocales" AS locale ON locale."Id" = request."UiLocaleId"
        LEFT JOIN "Profiles" AS requester ON requester."Id" = request."RequestedByProfileId"
    WHERE NOT EXISTS (SELECT 1 FROM "WantedItemLanguageChains" AS own WHERE own."WantedItemId" = target."WantedItemId")
    UNION ALL
    SELECT wanted."Id", chain."FirstLanguage", chain."SecondLanguage", chain."UsesOriginal", chain."ProfileId"
    FROM "WantedItems" AS wanted
        CROSS JOIN "InstanceSettings" AS settings
        CROSS JOIN "ProfileLanguages" AS chain
    WHERE settings."MonitoredLanguageModeId" = 1
        AND NOT EXISTS (SELECT 1 FROM "WantedItemLanguageChains" AS own WHERE own."WantedItemId" = wanted."Id")
        AND NOT EXISTS (
            SELECT 1 FROM "RequestTargets" AS target
                JOIN "AcquisitionRequests" AS request ON request."Id" = target."AcquisitionRequestId" AND request."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 6
            WHERE target."WantedItemId" = wanted."Id")
    UNION ALL
    SELECT wanted."Id", settings."MonitoredFirstLanguage", settings."MonitoredSecondLanguage", settings."MonitoredUsesOriginal", 0
    FROM "WantedItems" AS wanted
        CROSS JOIN "InstanceSettings" AS settings
    WHERE settings."MonitoredLanguageModeId" = 2 AND settings."MonitoredFirstLanguage" IS NOT NULL
        AND NOT EXISTS (SELECT 1 FROM "WantedItemLanguageChains" AS own WHERE own."WantedItemId" = wanted."Id")
        AND NOT EXISTS (
            SELECT 1 FROM "RequestTargets" AS target
                JOIN "AcquisitionRequests" AS request ON request."Id" = target."AcquisitionRequestId" AND request."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 6
            WHERE target."WantedItemId" = wanted."Id")
), first_of_each AS (
    SELECT DISTINCT ON (sources."WantedItemId", sources."FirstLanguage") sources.*
    FROM sources
    ORDER BY sources."WantedItemId", sources."FirstLanguage", sources."Rank"
)
SELECT
    first_of_each."WantedItemId",
    first_of_each."FirstLanguage",
    first_of_each."SecondLanguage",
    first_of_each."UsesOriginal",
    row_number() OVER (PARTITION BY first_of_each."WantedItemId" ORDER BY first_of_each."Rank", first_of_each."FirstLanguage")::integer AS "Position"
FROM first_of_each;

-- A changed language changes what the Wanted states read.
DROP TRIGGER "TR_AcquisitionRequests_WantedState_Update" ON "AcquisitionRequests";
CREATE TRIGGER "TR_AcquisitionRequests_WantedState_Update" AFTER UPDATE ON "AcquisitionRequests" FOR EACH ROW
    WHEN ((OLD."AcquisitionRequestStatusTypeId", OLD."UiLocaleId", OLD."RequestedByProfileId", OLD."ContentLanguage")
        IS DISTINCT FROM (NEW."AcquisitionRequestStatusTypeId", NEW."UiLocaleId", NEW."RequestedByProfileId", NEW."ContentLanguage"))
    EXECUTE FUNCTION "RequestWantedState"();
