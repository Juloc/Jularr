using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Media
{
    // The releases of followed artists as proposals to the profiles that follow them.
    internal static class FollowedReleaseLogic
    {
        // True while the profile's library neither has the release (or hides it) nor the profile has a request for it that still counts: rejected (7) and withdrawn (9) do not.
        // "release" is the "MusicArtistReleases" row; profile is the column that names the profile.
        public static string Open(string profile) =>
            $"""
            NOT EXISTS (
                SELECT
                    1
                FROM
                    "WorkExternalIdentities" AS identity
                    JOIN "ProfileWorks" AS visible ON visible."WorkId" = identity."WorkId" AND visible."ProfileId" = {profile}
                WHERE
                    identity."Namespace" = 'musicbrainz'
                    AND identity."Value" = release."ReleaseGroupId"
                    AND (
                        visible."IsHidden"
                        OR EXISTS (
                            SELECT
                                1
                            FROM
                                "MediaAssets" AS asset
                                JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                            WHERE
                                asset."WorkId" = identity."WorkId"
                        )
                        OR EXISTS (
                            SELECT
                                1
                            FROM
                                "AcquisitionRequests" AS asked
                            WHERE
                                asked."WorkId" = identity."WorkId"
                                AND asked."RequestedByProfileId" = {profile}
                                AND asked."AcquisitionRequestStatusTypeId" NOT IN (7, 9)
                        )
                    )
            )
            """;

        // Proposes every release that is out, of a counting kind, and not out before the profile followed. A date as precise as a month or a year counts from its
        // first day for "after following" and from its last day for "out", so nothing is proposed that may have been out before. Once per profile and release.
        public static async Task ProposeFollowedReleasesAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                INSERT INTO
                    "FollowedReleases" ("ProfileId", "PersonId", "PersonRoleId", "ReleaseKey")
                SELECT
                    follow."ProfileId",
                    follow."PersonId",
                    follow."PersonRoleId",
                    release."ReleaseGroupId"
                FROM
                    "PersonFollows" AS follow
                    JOIN "MusicArtistReleases" AS release ON release."PersonId" = follow."PersonId"
                    CROSS JOIN LATERAL (
                        SELECT
                            (CASE length(release."FirstReleaseDate")
                                WHEN 10 THEN release."FirstReleaseDate"
                                WHEN 7 THEN release."FirstReleaseDate" || '-01'
                                ELSE release."FirstReleaseDate" || '-01-01'
                            END)::date AS "First"
                    ) AS out
                WHERE
                    follow."PersonRoleId" = 9
                    AND release."FirstReleaseDate" IS NOT NULL
                    AND out."First" >= follow."FollowedAt"::date
                    AND (out."First" + CASE length(release."FirstReleaseDate")
                        WHEN 10 THEN interval '0 days'
                        WHEN 7 THEN interval '1 month' - interval '1 day'
                        ELSE interval '1 year' - interval '1 day'
                    END)::date <= current_date
                    AND CASE release."AlbumKindId"
                        WHEN 1 THEN follow."IsAlbumIncluded"
                        WHEN 2 THEN follow."IsEpIncluded"
                        WHEN 3 THEN follow."IsSingleIncluded"
                        ELSE FALSE
                    END
                    -- Live (1) and compilation (2) each need their switch; soundtracks, remixes and the rest are never proposed.
                    AND release."SecondaryKindIds" <@ array_remove(ARRAY[CASE WHEN follow."IsLiveIncluded" THEN 1 END, CASE WHEN follow."IsCompilationIncluded" THEN 2 END]::smallint[], NULL)
                    AND {Open("follow.\"ProfileId\"")}
                ON CONFLICT ("ProfileId", "PersonRoleId", "ReleaseKey") DO NOTHING;
                """;
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
