using Jularr.Backend.Service.User.Playback.V1;

namespace Jularr.Backend.Service.User.Library.V1
{
    // The detail columns a list of rows asks for on top of the card, read for the page's Works alone in the same statement.
    internal static class WorkCardDetails
    {
        public const string Columns =
            $$"""
            coalesce((
                SELECT fact."Value" FROM "WorkMetadataFacts" AS fact
                WHERE fact."WorkId" = work."Id" AND fact."FactKey" = 'Overview'
                ORDER BY fact."IsManual" DESC LIMIT 1
            ), work."Overview") AS "Overview",
            nullif(ARRAY({{WorkCardFilters.Genres}}), '{}') AS "Genres",
            CASE WHEN work."MediaTypeId" IN (1, 2) THEN coalesce(
                play."UnitRuntimeMinutes",
                work."RuntimeMinutes",
                work."DurationMinutes",
                (
                    SELECT episode."RuntimeMinutes" FROM "WorkUnits" AS episode
                    WHERE episode."WorkId" = work."Id" AND episode."WorkUnitTypeId" = 2 AND episode."RuntimeMinutes" IS NOT NULL
                    ORDER BY episode."Number", episode."Id" LIMIT 1
                ),
                CASE WHEN play."FileDurationMs" >= 60000 THEN least(1440, round(play."FileDurationMs" / 60000.0)) END
            )::integer END AS "RuntimeMinutes",
            unitTotals."SeasonCount",
            -- a title whose units Jularr does not hold has the count its catalog knows
            coalesce(unitTotals."UnitCount", CASE work."MediaTypeId" WHEN 2 THEN work."Episodes" WHEN 3 THEN work."Volumes" END) AS "UnitCount",
            (
                SELECT min(added."CreatedAt")
                FROM "MediaAssets" AS asset
                JOIN "StoredFiles" AS added ON added."MediaAssetId" = asset."Id" AND added."MissingSince" IS NULL AND NOT added."IsSubtitle"
                WHERE asset."WorkId" = work."Id"
            ) AS "AddedAt",
            preferred."Id" AS "PlayAssetId",
            play."PlayAssetTypeId",
            play."PlayUnitTypeId",
            play."PlayUnitNumber",
            play."PlayParentUnitNumber",
            play."PositionMs",
            play."DurationMs",
            play."Progression"
            """;

        public static readonly string Joins =
            $$"""
            CROSS JOIN LATERAL (
                -- Specials (season 0) count neither as a season nor as episodes. A song kept behind its album's edition (above MusicEditionLogic.LeftOverNumber) counts only with a file.
                SELECT
                    nullif(count(*) FILTER (WHERE unit."WorkUnitTypeId" = 1 AND unit."Number" > 0), 0)::integer AS "SeasonCount",
                    nullif(count(*) FILTER (WHERE unit."WorkUnitTypeId" IN (2, 3, 5) AND coalesce(parent."Number", 1) > 0 AND (unit."WorkUnitTypeId" <> 5 OR unit."Number" <= 1000
                        OR EXISTS (SELECT 1 FROM "MediaAssetUnitCoverage" AS held WHERE held."WorkUnitId" = unit."Id"))), 0)::integer AS "UnitCount"
                FROM
                    "WorkUnits" AS unit
                    LEFT JOIN "WorkUnits" AS parent ON parent."Id" = unit."ParentWorkUnitId"
                WHERE
                    unit."WorkId" = work."Id"
            ) AS unitTotals
            LEFT JOIN LATERAL (
                -- The episode finished last: what follows it is the next one to watch, as the continue row has it.
                SELECT
                    progress."UpdatedAt",
                    season."Number" AS "SeasonNumber",
                    unit."Number" AS "UnitNumber"
                FROM
                    "MediaProgress" AS progress
                    JOIN "WorkUnits" AS unit ON unit."Id" = progress."WorkUnitId" AND unit."WorkUnitTypeId" = 2
                    JOIN "WorkUnits" AS season ON season."Id" = unit."ParentWorkUnitId"
                WHERE
                    progress."ProfileId" = @ProfileId
                    AND progress."WorkId" = work."Id"
                    AND progress."IsCompleted"
                ORDER BY
                    progress."UpdatedAt" DESC,
                    progress."Id" DESC
                LIMIT 1
            ) AS lastFinished ON TRUE
            LEFT JOIN LATERAL (
                -- The file to go on with: the begun unit or the one after the last finished, whichever was touched last; else the first unwatched one.
                SELECT
                    asset."Id" AS "PlayAssetId",
                    asset."MediaAssetTypeId" AS "PlayAssetTypeId",
                    unit."WorkUnitTypeId" AS "PlayUnitTypeId",
                    unit."Number" AS "PlayUnitNumber",
                    season."Number" AS "PlayParentUnitNumber",
                    unit."RuntimeMinutes" AS "UnitRuntimeMinutes",
                    present."DurationMs" AS "FileDurationMs",
                    CASE WHEN state."IsBegun" THEN own."PositionMs" END AS "PositionMs",
                    CASE WHEN state."IsBegun" THEN own."DurationMs" END AS "DurationMs",
                    CASE WHEN state."IsBegun" THEN own."Progression" END AS "Progression"
                FROM
                    "MediaAssets" AS asset
                    JOIN LATERAL (
                        SELECT
                            file."DurationMs"
                        FROM
                            "StoredFiles" AS file
                        WHERE
                            file."MediaAssetId" = asset."Id"
                            AND file."MissingSince" IS NULL
                            AND NOT file."IsSubtitle"
                        ORDER BY
                            file."Id"
                        LIMIT 1
                    ) AS present ON TRUE
                    JOIN "InstanceModules" AS module ON module."Key" = CASE
                        WHEN asset."MediaAssetTypeId" IN (3, 4) THEN 'Reading'
                        WHEN asset."MediaAssetTypeId" IN (1, 2) THEN 'Playback'
                    END AND module."IsEnabled"
                    LEFT JOIN "WorkUnits" AS unit ON unit."Id" = asset."WorkUnitId"
                    LEFT JOIN "WorkUnits" AS season ON season."Id" = unit."ParentWorkUnitId"
                    LEFT JOIN "MediaProgress" AS own ON own."ProfileId" = @ProfileId AND own."WorkId" = work."Id" AND own."WorkUnitId" IS NOT DISTINCT FROM asset."WorkUnitId"
                    CROSS JOIN LATERAL (
                        SELECT
                            coalesce(NOT own."IsCompleted" AND (own."PositionMs" > 0 OR own."Locator" IS NOT NULL), FALSE) AS "IsBegun",
                            coalesce(own."IsCompleted", FALSE) AS "IsDone"
                    ) AS state
                WHERE
                    asset."WorkId" = work."Id"
                ORDER BY
                    -- The audio of a book is listened to only when there is nothing to read.
                    (asset."MediaAssetTypeId" = 2 AND work."MediaTypeId" = 3),
                    CASE
                        WHEN state."IsBegun" THEN own."UpdatedAt"
                        WHEN NOT state."IsDone" AND season."Number" > 0 AND (season."Number", unit."Number") > (lastFinished."SeasonNumber", lastFinished."UnitNumber") THEN lastFinished."UpdatedAt"
                    END DESC NULLS LAST,
                    state."IsDone",
                    coalesce(season."Number" = 0, FALSE),
                    season."Number" NULLS FIRST,
                    unit."Number" NULLS FIRST,
                    asset."Id"
                LIMIT 1
            ) AS play ON TRUE
            -- Of that unit's files the one in the preferred audio language.
            {{PreferredAssetOrder.OfSameUnit("play.\"PlayAssetId\"")}}
            """;
    }
}
