using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Calendar.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Calendar.V1
{
    [ServiceEndpoint("GET", "/api/v1/calendar")]
    public sealed class ReadCalendarV1 : UserService<ReadCalendarParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<CalendarEntryV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadCalendarParametersV1 parameters) => ModuleRequirement.All("Library", "Calendar");
        protected override ServicePermission GetPermission(ReadCalendarParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            // Episodes, volumes and tracks, or the Work itself without units, of the profile's Works: watchlisted, requested by it or already in the library.
            // Both parts read only those Works (tied), so units and release dates of catalog titles are never scanned.
            // In a time zone an episode with a known moment stands on that zone's day of it, so one shown shortly before midnight in Tokyo can stand a day earlier than its provider's date.
            CalendarZone.Check(Parameters.TimeZone);
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH tied AS MATERIALIZED (
                    SELECT entry."WorkId" FROM "WatchlistEntries" AS entry WHERE entry."ProfileId" = @ProfileId
                    UNION
                    SELECT request."WorkId" FROM "AcquisitionRequests" AS request WHERE request."RequestedByProfileId" = @ProfileId
                    UNION
                    SELECT asset."WorkId" FROM "MediaAssets" AS asset
                )
                (
                SELECT
                    released."Day",
                    work."Id" AS "WorkId",
                    work."MediaTypeId",
                    visible."MediaSubtypeId",
                    visible."Title" AS "Title",
                    coalesce((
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
                    ), work."ImageUrl") AS "PosterUrl",
                    unit."WorkUnitTypeId",
                    unit."Number" AS "UnitNumber",
                    parent."Number" AS "ParentUnitNumber",
                    unit."Title" AS "UnitTitle",
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "MediaAssets" AS asset
                            JOIN "StoredFiles" AS available ON available."MediaAssetId" = asset."Id" AND available."MissingSince" IS NULL
                        WHERE
                            asset."WorkId" = work."Id"
                            AND asset."WorkUnitId" = unit."Id"
                            AND (work."MediaTypeId" <> 3 OR asset."MediaAssetTypeId" <> 2)
                    ) AS "IsAvailable",
                    entry."WorkId" IS NOT NULL AS "IsWatchlisted",
                    EXISTS (SELECT 1 FROM "AcquisitionRequests" AS asked WHERE asked."WorkId" = work."Id" AND asked."RequestedByProfileId" = @ProfileId) AS "IsRequested",
                    unit."IsMonitored" AND EXISTS (SELECT 1 FROM "WantedItems" AS wanted WHERE wanted."WorkId" = work."Id" AND NOT wanted."IsPaused") AS "IsMonitored",
                    playable."Id" AS "MediaAssetId",
                    playable."MediaAssetTypeId",
                    tracks."AudioLanguages",
                    tracks."SubtitleLanguages",
                    unit."ReleasedAt"
                FROM
                    "WorkUnits" AS unit
                    CROSS JOIN LATERAL (
                        SELECT
                            CASE WHEN @TimeZone::text IS NULL THEN unit."ReleasedOn" ELSE coalesce((unit."ReleasedAt" AT TIME ZONE @TimeZone::text)::date, unit."ReleasedOn") END AS "Day"
                    ) AS released
                    JOIN "Works" AS work ON work."Id" = unit."WorkId"
                    JOIN "ProfileWorks" AS visible ON visible."ProfileId" = @ProfileId AND visible."WorkId" = work."Id" AND NOT visible."IsHidden"
                    LEFT JOIN "WorkUnits" AS parent ON parent."Id" = unit."ParentWorkUnitId"
                    LEFT JOIN "WatchlistEntries" AS entry ON entry."ProfileId" = @ProfileId AND entry."WorkId" = work."Id"
                    LEFT JOIN LATERAL (
                        -- The first present file the profile can open; the audio of a book is listened to, not read.
                        SELECT
                            asset."Id",
                            asset."MediaAssetTypeId"
                        FROM
                            "MediaAssets" AS asset
                            JOIN "InstanceModules" AS module ON module."Key" = CASE
                                WHEN asset."MediaAssetTypeId" IN (3, 4) THEN 'Reading'
                                WHEN asset."MediaAssetTypeId" IN (1, 2) THEN 'Playback'
                            END AND module."IsEnabled"
                        WHERE
                            asset."WorkId" = work."Id"
                            AND asset."WorkUnitId" = unit."Id"
                            AND (work."MediaTypeId" <> 3 OR asset."MediaAssetTypeId" <> 2)
                            AND EXISTS (SELECT 1 FROM "StoredFiles" AS file WHERE file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle")
                        ORDER BY
                            asset."Id"
                        LIMIT 1
                    ) AS playable ON TRUE
                    CROSS JOIN LATERAL (
                        SELECT
                            coalesce(array_agg(DISTINCT track."Language") FILTER (WHERE track."MediaTrackTypeId" = 2 AND track."Language" IS NOT NULL), '{}') AS "AudioLanguages",
                            coalesce(array_agg(DISTINCT track."Language") FILTER (WHERE track."MediaTrackTypeId" = 3 AND track."Language" IS NOT NULL), '{}') AS "SubtitleLanguages"
                        FROM
                            "StoredFiles" AS file
                            JOIN "MediaTracks" AS track ON track."StoredFileId" = file."Id"
                        WHERE
                            file."MediaAssetId" = playable."Id"
                            AND file."MissingSince" IS NULL
                    ) AS tracks
                WHERE
                    unit."WorkId" = ANY(ARRAY(SELECT tied."WorkId" FROM tied))
                    AND visible."WorkId" = ANY(ARRAY(SELECT tied."WorkId" FROM tied))
                    AND released."Day" >= @From
                    AND released."Day" < @From + @Days
                    AND NOT EXISTS (SELECT 1 FROM "WorkUnits" AS child WHERE child."ParentWorkUnitId" = unit."Id")
                    AND (
                        entry."WorkId" IS NOT NULL
                        OR EXISTS (SELECT 1 FROM "AcquisitionRequests" AS request WHERE request."WorkId" = work."Id" AND request."RequestedByProfileId" = @ProfileId)
                        OR EXISTS (SELECT 1 FROM "MediaAssets" AS asset WHERE asset."WorkId" = work."Id")
                    )
                )
                UNION ALL
                (
                SELECT
                    work."ReleasedOn" AS "Day",
                    work."Id" AS "WorkId",
                    work."MediaTypeId",
                    visible."MediaSubtypeId",
                    visible."Title" AS "Title",
                    coalesce((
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
                    ), work."ImageUrl") AS "PosterUrl",
                    NULL AS "WorkUnitTypeId",
                    NULL AS "UnitNumber",
                    NULL AS "ParentUnitNumber",
                    NULL AS "UnitTitle",
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "MediaAssets" AS asset
                            JOIN "StoredFiles" AS available ON available."MediaAssetId" = asset."Id" AND available."MissingSince" IS NULL
                        WHERE
                            asset."WorkId" = work."Id"
                            AND (work."MediaTypeId" <> 3 OR asset."MediaAssetTypeId" <> 2)
                    ) AS "IsAvailable",
                    entry."WorkId" IS NOT NULL AS "IsWatchlisted",
                    EXISTS (SELECT 1 FROM "AcquisitionRequests" AS asked WHERE asked."WorkId" = work."Id" AND asked."RequestedByProfileId" = @ProfileId) AS "IsRequested",
                    EXISTS (SELECT 1 FROM "WantedItems" AS wanted WHERE wanted."WorkId" = work."Id" AND NOT wanted."IsPaused") AS "IsMonitored",
                    playable."Id" AS "MediaAssetId",
                    playable."MediaAssetTypeId",
                    tracks."AudioLanguages",
                    tracks."SubtitleLanguages",
                    NULL::timestamptz AS "ReleasedAt"
                FROM
                    "Works" AS work
                    JOIN "ProfileWorks" AS visible ON visible."ProfileId" = @ProfileId AND visible."WorkId" = work."Id" AND NOT visible."IsHidden"
                    LEFT JOIN "WatchlistEntries" AS entry ON entry."ProfileId" = @ProfileId AND entry."WorkId" = work."Id"
                    LEFT JOIN LATERAL (
                        -- The first present file the profile can open; the audio of a book is listened to, not read.
                        SELECT
                            asset."Id",
                            asset."MediaAssetTypeId"
                        FROM
                            "MediaAssets" AS asset
                            JOIN "InstanceModules" AS module ON module."Key" = CASE
                                WHEN asset."MediaAssetTypeId" IN (3, 4) THEN 'Reading'
                                WHEN asset."MediaAssetTypeId" IN (1, 2) THEN 'Playback'
                            END AND module."IsEnabled"
                        WHERE
                            asset."WorkId" = work."Id"
                            AND (work."MediaTypeId" <> 3 OR asset."MediaAssetTypeId" <> 2)
                            AND EXISTS (SELECT 1 FROM "StoredFiles" AS file WHERE file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle")
                        ORDER BY
                            asset."Id"
                        LIMIT 1
                    ) AS playable ON TRUE
                    CROSS JOIN LATERAL (
                        SELECT
                            coalesce(array_agg(DISTINCT track."Language") FILTER (WHERE track."MediaTrackTypeId" = 2 AND track."Language" IS NOT NULL), '{}') AS "AudioLanguages",
                            coalesce(array_agg(DISTINCT track."Language") FILTER (WHERE track."MediaTrackTypeId" = 3 AND track."Language" IS NOT NULL), '{}') AS "SubtitleLanguages"
                        FROM
                            "StoredFiles" AS file
                            JOIN "MediaTracks" AS track ON track."StoredFileId" = file."Id"
                        WHERE
                            file."MediaAssetId" = playable."Id"
                            AND file."MissingSince" IS NULL
                    ) AS tracks
                WHERE
                    visible."WorkId" = ANY(ARRAY(SELECT tied."WorkId" FROM tied))
                    AND work."ReleasedOn" >= @From
                    AND work."ReleasedOn" < @From + @Days
                    AND NOT EXISTS (SELECT 1 FROM "WorkUnits" AS unit WHERE unit."WorkId" = work."Id")
                    AND (
                        entry."WorkId" IS NOT NULL
                        OR EXISTS (SELECT 1 FROM "AcquisitionRequests" AS request WHERE request."WorkId" = work."Id" AND request."RequestedByProfileId" = @ProfileId)
                        OR EXISTS (SELECT 1 FROM "MediaAssets" AS asset WHERE asset."WorkId" = work."Id")
                    )
                )
                ORDER BY
                    "Day",
                    "ReleasedAt" NULLS FIRST,
                    "Title",
                    "ParentUnitNumber" NULLS FIRST,
                    "UnitNumber" NULLS FIRST
                LIMIT 500;
                """;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            return new BaseDataList<CalendarEntryV1>(await Context.ReadSql.ReadListAsync<CalendarEntryV1>(sql, CancellationToken));
        }
    }

    // The series and anime of a season of the year (three months), one row a title: those with episodes in it of the profile's own Works, and with IncludesCatalog also what the catalog starts in it, the best known first.
    [ServiceEndpoint("GET", "/api/v1/calendar/season")]
    public sealed class ReadCalendarSeasonV1 : UserService<ReadCalendarSeasonParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<CalendarSeasonTitleV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadCalendarSeasonParametersV1 parameters) => ModuleRequirement.All("Library", "Calendar");
        protected override ServicePermission GetPermission(ReadCalendarSeasonParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            CalendarZone.Check(Parameters.TimeZone);
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH tied AS MATERIALIZED (
                    SELECT entry."WorkId" FROM "WatchlistEntries" AS entry WHERE entry."ProfileId" = @ProfileId
                    UNION
                    SELECT request."WorkId" FROM "AcquisitionRequests" AS request WHERE request."RequestedByProfileId" = @ProfileId
                    UNION
                    SELECT asset."WorkId" FROM "MediaAssets" AS asset
                ), episodes AS MATERIALIZED (
                    SELECT
                        unit."Id",
                        unit."WorkId",
                        unit."IsMonitored",
                        unit."ReleasedAt",
                        released."Day"
                    FROM
                        "WorkUnits" AS unit
                        CROSS JOIN LATERAL (
                            SELECT
                                CASE WHEN @TimeZone::text IS NULL THEN unit."ReleasedOn" ELSE coalesce((unit."ReleasedAt" AT TIME ZONE @TimeZone::text)::date, unit."ReleasedOn") END AS "Day"
                        ) AS released
                    WHERE
                        unit."WorkId" = ANY(ARRAY(SELECT tied."WorkId" FROM tied))
                        AND unit."WorkUnitTypeId" = 2
                        AND released."Day" >= @From
                        AND released."Day" < @From + @Days
                ), airing AS (
                    -- The next episode names the day and the time; when none follows, the last one does.
                    SELECT DISTINCT ON (episode."WorkId")
                        episode."WorkId",
                        episode."Day",
                        episode."ReleasedAt",
                        (count(*) OVER (PARTITION BY episode."WorkId"))::integer AS "Releases",
                        (count(*) FILTER (WHERE episode."Day" <= current_date) OVER (PARTITION BY episode."WorkId"))::integer AS "OutReleases",
                        bool_or(episode."IsMonitored") OVER (PARTITION BY episode."WorkId") AS "IsMonitored"
                    FROM
                        episodes AS episode
                    ORDER BY
                        episode."WorkId",
                        episode."Day" < current_date,
                        CASE WHEN episode."Day" >= current_date THEN episode."Day" END,
                        episode."Day" DESC,
                        episode."Id"
                ), started AS (
                    SELECT
                        work."Id" AS "WorkId",
                        work."ReleasedOn" AS "Day"
                    FROM
                        "Works" AS work
                    WHERE
                        @IncludesCatalog
                        AND work."CatalogNamespace" IN ('anilist', 'tvdb', 'tmdb_tv')
                        AND work."MediaTypeId" = 2
                        AND coalesce(work."MediaSubtypeId", 0) IN (0, 1)
                        AND work."ReleasedOn" >= @From
                        AND work."ReleasedOn" < @From + @Days
                        AND work."ImageUrl" IS NOT NULL
                        AND NOT work."IsAdult"
                    ORDER BY
                        work."Popularity" DESC NULLS LAST,
                        work."Id"
                    LIMIT 200
                ), listed AS (
                    SELECT airing."WorkId", airing."Day", airing."ReleasedAt", airing."Releases", airing."OutReleases", airing."IsMonitored" FROM airing
                    UNION ALL
                    SELECT started."WorkId", started."Day", NULL, 0, 0, FALSE FROM started WHERE NOT EXISTS (SELECT 1 FROM airing WHERE airing."WorkId" = started."WorkId")
                )
                SELECT
                    work."Id" AS "WorkId",
                    visible."MediaSubtypeId",
                    visible."Title",
                    coalesce((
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
                    ), work."ImageUrl") AS "PosterUrl",
                    listed."Day",
                    listed."ReleasedAt",
                    listed."Releases",
                    listed."OutReleases",
                    (
                        SELECT
                            count(DISTINCT episode."Id")::integer
                        FROM
                            episodes AS episode
                            JOIN "MediaAssets" AS asset ON asset."WorkUnitId" = episode."Id"
                            JOIN "StoredFiles" AS available ON available."MediaAssetId" = asset."Id" AND available."MissingSince" IS NULL
                        WHERE
                            episode."WorkId" = work."Id"
                    ) AS "AvailableReleases",
                    entry."WorkId" IS NOT NULL AS "IsWatchlisted",
                    EXISTS (SELECT 1 FROM "AcquisitionRequests" AS asked WHERE asked."WorkId" = work."Id" AND asked."RequestedByProfileId" = @ProfileId) AS "IsRequested",
                    listed."IsMonitored" AND EXISTS (SELECT 1 FROM "WantedItems" AS wanted WHERE wanted."WorkId" = work."Id" AND NOT wanted."IsPaused") AS "IsMonitored"
                FROM
                    listed
                    JOIN "Works" AS work ON work."Id" = listed."WorkId"
                    CROSS JOIN LATERAL (
                        SELECT scoped."MediaSubtypeId", scoped."Title", scoped."IsHidden" FROM "ProfileWorks" AS scoped WHERE scoped."ProfileId" = @ProfileId AND scoped."WorkId" = work."Id" OFFSET 0
                    ) AS visible
                    LEFT JOIN "WatchlistEntries" AS entry ON entry."ProfileId" = @ProfileId AND entry."WorkId" = work."Id"
                WHERE
                    NOT visible."IsHidden"
                    AND work."MediaTypeId" = 2
                ORDER BY
                    listed."Releases" = 0,
                    work."Popularity" DESC NULLS LAST,
                    visible."Title"
                LIMIT 400;
                """;
            sql.Parameters.Add(Parameters);
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            return new BaseDataList<CalendarSeasonTitleV1>(await Context.ReadSql.ReadListAsync<CalendarSeasonTitleV1>(sql, CancellationToken));
        }
    }

    internal static class CalendarZone
    {
        // A name the system does not know is refused here, before the database is asked.
        public static void Check(string? timeZone)
        {
            if (timeZone is not null && !TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out _))
            {
                throw new DataValidationException("timeZone", "unknown_time_zone");
            }
        }
    }
}
