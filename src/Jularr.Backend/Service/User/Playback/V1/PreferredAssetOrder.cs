namespace Jularr.Backend.Service.User.Playback.V1
{
    // Which of the files of one unit is played. Every query that picks one sorts by this, descending, before the asset "Id"; it needs @ProfileId and @LanguageAliases.
    internal static class PreferredAssetOrder
    {
        // The sort key of the asset the query calls by this alias: [has the profile's audio language, sound in its content languages, subtitles in them,
        // picture height, bytes]; the first content language ranks 2, the second 1. Only videos of a profile with a language set differ; for everything
        // else the key is the same and the "Id" decides. A file beside the video names its language and "forced" at the end of its name, as
        // PlaybackTracks.Describe reads it; the codes of the embedded tracks leave forced ones out already.
        public static string Key(string asset) =>
            $$"""
            (
                SELECT
                    ARRAY[
                        coalesce(max((file."AudioLanguageCodes" && wanted."Codes")::integer) FILTER (WHERE NOT file."IsSubtitle"), 0),
                        coalesce(max(CASE WHEN file."AudioLanguageCodes" && wanted."First" THEN 2 WHEN file."AudioLanguageCodes" && wanted."Second" THEN 1 ELSE 0 END)
                            FILTER (WHERE NOT file."IsSubtitle"), 0),
                        coalesce(max(CASE
                            WHEN NOT file."IsSubtitle" THEN
                                CASE WHEN file."SubtitleLanguageCodes" && wanted."First" THEN 2 WHEN file."SubtitleLanguageCodes" && wanted."Second" THEN 1 ELSE 0 END
                            ELSE (
                                SELECT
                                    CASE WHEN split_part(tag.value, '-', 1) = ANY (wanted."First") THEN 2 WHEN split_part(tag.value, '-', 1) = ANY (wanted."Second") THEN 1 ELSE 0 END
                                FROM
                                    (
                                        SELECT
                                            string_to_array(lower(regexp_replace(regexp_replace(file."RelativePath", '^.*/', ''), '\.[^.]*$', '')), '.') AS "Parts"
                                    ) AS name
                                    CROSS JOIN LATERAL (
                                        SELECT
                                            name."Parts"[greatest(2, cardinality(name."Parts") - 2):] AS "Tags"
                                    ) AS ending
                                    CROSS JOIN LATERAL unnest(ending."Tags") WITH ORDINALITY AS tag (value, position)
                                WHERE
                                    NOT 'forced' = ANY (ending."Tags")
                                    AND tag.value ~ '^[a-z]{2,3}(-[a-z]{2})?$'
                                    AND @LanguageAliases::jsonb ->> split_part(tag.value, '-', 1) IS NOT NULL
                                ORDER BY
                                    tag.position DESC
                                LIMIT 1
                            )
                        END), 0),
                        coalesce(max(picture."Height"), 0),
                        coalesce(sum(file."SizeBytes") FILTER (WHERE NOT file."IsSubtitle"), 0)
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
                            ) AS "Codes",
                            ARRAY(
                                SELECT
                                    alias.key
                                FROM
                                    "Profiles" AS profile
                                    JOIN jsonb_each_text(@LanguageAliases::jsonb) AS alias ON alias.value = profile."FirstContentLanguage"
                                WHERE
                                    profile."Id" = @ProfileId
                            ) AS "First",
                            ARRAY(
                                SELECT
                                    alias.key
                                FROM
                                    "Profiles" AS profile
                                    JOIN jsonb_each_text(@LanguageAliases::jsonb) AS alias ON alias.value = profile."SecondContentLanguage"
                                WHERE
                                    profile."Id" = @ProfileId
                            ) AS "Second"
                    ) AS wanted
                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = {{asset}}."Id" AND file."MissingSince" IS NULL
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
                    AND (cardinality(wanted."Codes") > 0 OR cardinality(wanted."First") > 0)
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
