namespace Jularr.Backend.Service.User.Playback.V1
{
    // Which of the files of one unit is played. Every query that picks one sorts by this, descending, before the asset "Id"; it needs @ProfileId and @LanguageAliases.
    internal static class PreferredAssetOrder
    {
        // The sort key of the asset the query calls by this alias: [has the profile's audio language, picture height, bytes].
        // Only videos of a profile with a preferred audio language differ; for everything else the key is the same and the "Id" decides.
        public static string Key(string asset) =>
            $$"""
            (
                SELECT
                    ARRAY[
                        coalesce(max((file."AudioLanguageCodes" && wanted."Codes")::integer), 0),
                        coalesce(max(picture."Height"), 0),
                        coalesce(sum(file."SizeBytes"), 0)
                    ]::bigint[]
                FROM
                    (
                        SELECT
                            ARRAY(
                                SELECT
                                    alias.key
                                FROM
                                    "ProfilePlaybackPreferences" AS preference
                                    JOIN jsonb_each_text(@LanguageAliases::jsonb) AS alias ON alias.value = preference."AudioLanguage"
                                WHERE
                                    preference."ProfileId" = @ProfileId
                            ) AS "Codes"
                    ) AS wanted
                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = {{asset}}."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                    CROSS JOIN LATERAL (
                        SELECT
                            max(track."Height") AS "Height"
                        FROM
                            "MediaTracks" AS track
                        WHERE
                            track."StoredFileId" = file."Id"
                            AND track."MediaTrackTypeId" = 1
                    ) AS picture
                WHERE
                    {{asset}}."MediaAssetTypeId" = 1
                    AND cardinality(wanted."Codes") > 0
            )
            """;

        // The file of the same unit and kind as the one a query already chose (by "Id" alone), as the lateral "preferred".
        public static string OfSameUnit(string chosenAssetId) =>
            $$"""
            LEFT JOIN LATERAL (
                SELECT
                    sibling."Id"
                FROM
                    "MediaAssets" AS chosen
                    JOIN "MediaAssets" AS sibling ON sibling."WorkId" = chosen."WorkId"
                        AND sibling."WorkUnitId" IS NOT DISTINCT FROM chosen."WorkUnitId"
                        AND sibling."MediaAssetTypeId" = chosen."MediaAssetTypeId"
                WHERE
                    chosen."Id" = {{chosenAssetId}}
                    AND EXISTS (SELECT 1 FROM "StoredFiles" AS present WHERE present."MediaAssetId" = sibling."Id" AND present."MissingSince" IS NULL AND NOT present."IsSubtitle")
                ORDER BY
                    {{Key("sibling")}} DESC,
                    sibling."Id"
                LIMIT 1
            ) AS preferred ON TRUE
            """;
    }
}
