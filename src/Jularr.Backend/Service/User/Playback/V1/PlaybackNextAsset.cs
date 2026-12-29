namespace Jularr.Backend.Service.User.Playback.V1
{
    // The asset after the one a query calls "asset", with its "unit" and "parent" unit: the next one of the same kind that has a file. Of several files of
    // that unit the profile's languages win (PreferredAssetOrder[1:3]), then the same version, then the rest of PreferredAssetOrder; the query needs @ProfileId and @LanguageAliases.
    internal static class PlaybackNextAsset
    {
        public static readonly string Sql =
            $$"""
            (
                SELECT
                    other."Id"
                FROM
                    "MediaAssets" AS other
                    JOIN "WorkUnits" AS otherUnit ON otherUnit."Id" = other."WorkUnitId"
                    LEFT JOIN "WorkUnits" AS otherParent ON otherParent."Id" = otherUnit."ParentWorkUnitId"
                WHERE
                    other."WorkId" = asset."WorkId"
                    AND other."MediaAssetTypeId" = asset."MediaAssetTypeId"
                    AND (coalesce(otherParent."Number", 0), otherUnit."Number") > (coalesce(parent."Number", 0), unit."Number")
                    AND EXISTS (
                        SELECT
                            1
                        FROM
                            "StoredFiles" AS file
                        WHERE
                            file."MediaAssetId" = other."Id"
                            AND file."MissingSince" IS NULL
                            AND NOT file."IsSubtitle"
                    )
                ORDER BY
                    coalesce(otherParent."Number", 0),
                    otherUnit."Number",
                    {{PreferredAssetOrder.Key("other")}}[1:3] DESC,
                    other."WorkVersionId" = asset."WorkVersionId" DESC,
                    {{PreferredAssetOrder.Key("other")}} DESC,
                    other."Id"
                LIMIT 1
            )
            """;
    }
}
