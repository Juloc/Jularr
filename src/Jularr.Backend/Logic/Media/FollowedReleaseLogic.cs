using Jularr.Backend.Data.Logic.Media;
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

        // True while the date (text: a day, a month or a year; a column or NULL) is out and not before the moment of following. A date as precise as a month or a year
        // counts from its first day for "after following" and from its last day for "out", so nothing is proposed that may have been out before.
        public static string OutSinceFollowing(string date, string followedAt) =>
            $"""
            EXISTS (
                SELECT
                    1
                FROM
                    (SELECT {date} || CASE length({date}) WHEN 10 THEN '' WHEN 7 THEN '-01' ELSE '-01-01' END AS "Day") AS written
                    -- A date that does not exist (30 February) counts as none; it must not stop the other proposals.
                    CROSS JOIN LATERAL (
                        SELECT
                            CASE WHEN pg_input_is_valid(written."Day", 'date') THEN written."Day"::date END AS "First"
                    ) AS out
                WHERE
                    out."First" >= {followedAt}::date
                    AND (out."First" + CASE length({date})
                        WHEN 10 THEN interval '0 days'
                        WHEN 7 THEN interval '1 month' - interval '1 day'
                        ELSE interval '1 year' - interval '1 day'
                    END)::date <= current_date
            )
            """;

        // Proposes every release that is out, of a counting kind, and not out before the profile followed. Once per profile and release.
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
                WHERE
                    follow."PersonRoleId" = 9
                    AND {OutSinceFollowing("release.\"FirstReleaseDate\"", "follow.\"FollowedAt\"")}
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

        // Proposals not told about yet that still wait, while the notifications module is on. A profile whose account has no base person is not listed.
        public static Task<IReadOnlyList<FollowedReleaseNoticeData>> ReadDueReleaseNoticesAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    item."Id",
                    item."ProfileId",
                    who."BaseUserId",
                    release."Title",
                    person."Name" AS "ArtistName",
                    locale."Locale"
                FROM
                    "FollowedReleases" AS item
                    JOIN "PersonFollows" AS follow ON follow."ProfileId" = item."ProfileId" AND follow."PersonId" = item."PersonId" AND follow."PersonRoleId" = item."PersonRoleId"
                    JOIN "AccountBaseUsers" AS who ON who."AccountId" = follow."AccountId"
                    JOIN "Profiles" AS profile ON profile."Id" = item."ProfileId"
                    JOIN "UiLocales" AS locale ON locale."Id" = profile."UiLocaleId"
                    JOIN "People" AS person ON person."Id" = item."PersonId"
                    JOIN "MusicArtistReleases" AS release ON release."PersonId" = item."PersonId" AND release."ReleaseGroupId" = item."ReleaseKey"
                    JOIN "InstanceModules" AS module ON module."Key" = 'Notifications' AND module."IsEnabled"
                WHERE
                    item."NotifiedAt" IS NULL
                    AND item."DismissedAt" IS NULL
                    AND {Open("item.\"ProfileId\"")}
                ORDER BY
                    item."ProfileId",
                    item."Id"
                LIMIT 200;
                """;
            return ctx.ReadSql.ReadListAsync<FollowedReleaseNoticeData>(sql, ct);
        }

        public static async Task MarkReleaseNoticesSentAsync(this LogicContext ctx, FollowedReleaseListData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = """UPDATE "FollowedReleases" AS item SET "NotifiedAt" = now() WHERE item."Id" = ANY(@ReleaseIds);""";
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Proposals to request at once: proposed since the switch is on, not tried yet, while requests are on and the account that switched it on may still act for the profile.
        public static Task<IReadOnlyList<FollowedReleaseLoadData>> ReadDueReleaseLoadsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    item."Id",
                    item."ProfileId",
                    follow."AccountId",
                    follow."IsOwnerSession" AND account."AccountRoleTypeId" = 1 AS "IsOwner",
                    profile."UiLocaleId",
                    release."ReleaseGroupId",
                    release."Title",
                    release."FirstReleaseDate",
                    person."Name" AS "ArtistName"
                FROM
                    "FollowedReleases" AS item
                    JOIN "PersonFollows" AS follow ON follow."ProfileId" = item."ProfileId" AND follow."PersonId" = item."PersonId" AND follow."PersonRoleId" = item."PersonRoleId"
                    JOIN "Accounts" AS account ON account."Id" = follow."AccountId" AND account."IsEnabled"
                    JOIN "AccountProfiles" AS member ON member."AccountId" = follow."AccountId" AND member."ProfileId" = item."ProfileId"
                    JOIN "Profiles" AS profile ON profile."Id" = item."ProfileId"
                    JOIN "People" AS person ON person."Id" = item."PersonId"
                    JOIN "MusicArtistReleases" AS release ON release."PersonId" = item."PersonId" AND release."ReleaseGroupId" = item."ReleaseKey"
                    JOIN "InstanceModules" AS module ON module."Key" = 'Requests' AND module."IsEnabled"
                WHERE
                    item."LoadTriedAt" IS NULL
                    AND item."DismissedAt" IS NULL
                    AND follow."LoadsAtOnceSince" <= item."ProposedAt"
                    AND {Open("item.\"ProfileId\"")}
                ORDER BY
                    item."Id"
                LIMIT 5;
                """;
            return ctx.ReadSql.ReadListAsync<FollowedReleaseLoadData>(sql, ct);
        }

        public static async Task MarkReleaseLoadTriedAsync(this LogicContext ctx, FollowedReleaseListData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = """UPDATE "FollowedReleases" AS item SET "LoadTriedAt" = now() WHERE item."Id" = ANY(@ReleaseIds);""";
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
