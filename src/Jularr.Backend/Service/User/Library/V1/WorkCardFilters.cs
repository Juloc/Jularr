using Jularr.Backend.Data.Enums.Media;

namespace Jularr.Backend.Service.User.Library.V1
{
    // The filters over the facts of a title, the same for the library and the watchlist. The candidate is "work"; the values are bound as WorkFactFilterData.
    internal static class WorkCardFilters
    {
        // The genres of the Work, the manual list before the provider's.
        public const string Genres =
            """
                SELECT
                    btrim(genre) AS "Genre"
                FROM unnest(string_to_array((
                    SELECT fact."Value" FROM "WorkMetadataFacts" AS fact
                    WHERE fact."WorkId" = work."Id" AND fact."FactKey" = 'Genres'
                    ORDER BY fact."IsManual" DESC LIMIT 1
                ), ',')) AS genre
                WHERE btrim(genre) <> ''
            """;

        // The languages of the tracks of every present file.
        public const string Tracks =
            """
                SELECT
                    asset."WorkId",
                    track."Language",
                    track."MediaTrackTypeId"
                FROM
                    "MediaAssets" AS asset
                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                    JOIN "MediaTracks" AS track ON track."StoredFileId" = file."Id"
                WHERE
                    track."Language" IS NOT NULL
                    AND btrim(track."Language") <> ''
            """;

        // The conditions of the filters that are set, each starting with AND.
        public static string Where(string[] genres, string[] excludedGenres, string[] audioLanguages, string[] subtitleLanguages, decimal? minimumRating) => string.Join('\n',
            genres.Length == 0 ? "" : "AND EXISTS (SELECT 1 FROM (" + Genres + ") AS genres WHERE genres.\"Genre\" = ANY(@Genres::text[]))",
            excludedGenres.Length == 0 ? "" : "AND NOT EXISTS (SELECT 1 FROM (" + Genres + ") AS genres WHERE genres.\"Genre\" = ANY(@ExcludedGenres::text[]))",
            audioLanguages.Length == 0 ? "" : Language(2, "@AudioLanguages"),
            subtitleLanguages.Length == 0 ? "" : Language(3, "@SubtitleLanguages"),
            minimumRating is null ? "" : "AND (" + WorkCardProjection.Rating + ") >= @MinimumRating");

        // Here is a present file; requested is an open request of the profile (or of another one). None asked: no condition.
        public static string Availability(LibraryAvailabilityType[] types) => types.Length == 0 ? "" :
            "AND (" + string.Join(" OR ", types.Distinct().Select(type => type switch
            {
                LibraryAvailabilityType.Available =>
                    """EXISTS (SELECT 1 FROM "MediaAssets" AS asset JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle" WHERE asset."WorkId" = work."Id")""",
                LibraryAvailabilityType.MyRequests =>
                    """EXISTS (SELECT 1 FROM "AcquisitionRequests" AS request WHERE request."WorkId" = work."Id" AND request."AcquisitionRequestStatusTypeId" BETWEEN 1 AND 5 AND request."RequestedByProfileId" = @ProfileId)""",
                _ =>
                    """EXISTS (SELECT 1 FROM "AcquisitionRequests" AS request WHERE request."WorkId" = work."Id" AND request."AcquisitionRequestStatusTypeId" BETWEEN 1 AND 5 AND request."RequestedByProfileId" IS DISTINCT FROM @ProfileId)""",
            })) + ")";

        private static string Language(int trackType, string parameter) =>
            "AND work.\"Id\" IN (SELECT tracks.\"WorkId\" FROM (" + Tracks + ") AS tracks WHERE tracks.\"MediaTrackTypeId\" = " + trackType + " AND tracks.\"Language\" = ANY(" + parameter + "::text[]))";
    }
}
