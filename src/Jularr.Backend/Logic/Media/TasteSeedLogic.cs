using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Media
{
    // "Because you watched X": the titles a profile finished last and what goes with each. The job behind "For you" computes and stores them, Discover only reads.
    internal static class TasteSeedLogic
    {
        // The titles of each kind the profile finished last (of a series, a book or an album: a part of it), the newest first. A hidden or adult title names no row.
        public static async Task<IReadOnlyList<TasteSeedData>> ReadTasteSeedsAsync(this LogicContext ctx, long profileId, int perKind, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                WITH finished AS (
                    SELECT
                        progress."WorkId",
                        max(progress."CompletedAt") AS "FinishedAt"
                    FROM
                        "MediaProgress" AS progress
                    WHERE
                        progress."ProfileId" = @ProfileId
                        AND progress."IsCompleted"
                    GROUP BY
                        progress."WorkId"
                ), placed AS (
                    SELECT
                        work."Id",
                        work."MediaTypeId",
                        work."MediaSubtypeId",
                        finished."FinishedAt",
                        row_number() OVER (PARTITION BY work."MediaTypeId", work."MediaSubtypeId" ORDER BY finished."FinishedAt" DESC, work."Id") AS "Place"
                    FROM
                        finished
                        JOIN "Works" AS work ON work."Id" = finished."WorkId" AND NOT work."IsAdult"
                    WHERE
                        EXISTS (SELECT FROM "ProfileWorks" AS visible WHERE visible."ProfileId" = @ProfileId AND visible."WorkId" = work."Id" AND NOT visible."IsHidden")
                )
                SELECT
                    placed."Id" AS "WorkId",
                    placed."MediaTypeId",
                    placed."MediaSubtypeId",
                    coalesce(CASE WHEN cardinality(work."GenreIds") > 0 THEN work."GenreIds" ELSE catalog."GenreIds" END, '{}') AS "GenreIds"
                FROM
                    placed
                    JOIN "Works" AS work ON work."Id" = placed."Id"
                    {{ExternalWorkLogic.CatalogGenres}}
                WHERE
                    placed."Place" <= @Limit
                ORDER BY
                    placed."FinishedAt" DESC,
                    placed."Id";
                """;
            sql.Parameters.Add(new ProfileParameters(profileId));
            sql.Parameters.Add(new ExternalWorkLimitData(perKind));
            return await ctx.ReadSql.ReadListAsync<TasteSeedData>(sql, ct);
        }

        // What the provider recommends for these titles, from the lists Jularr keeps of the library's films and series; nothing watched or kept.
        public static async Task<IReadOnlyList<TasteSeedTitleData>> ReadSeedRecommendationsAsync(this LogicContext ctx, long profileId, IReadOnlyList<long> seeds, CancellationToken ct)
        {
            if (seeds.Count == 0) return [];
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    identity."WorkId" AS "SeedWorkId",
                    item."WorkId"
                FROM
                    "WorkExternalIdentities" AS identity
                    JOIN "ExternalWorkFeeds" AS feed ON feed."Namespace" = identity."Namespace" AND feed."SourceValue" = identity."Value"
                    JOIN "ExternalWorkFeedItems" AS item ON item."FeedId" = feed."Id"
                    JOIN "Works" AS work ON work."Id" = item."WorkId"
                WHERE
                    identity."WorkId" = ANY(@WorkIds)
                    AND identity."Namespace" IN ('tmdb_movie', 'tmdb_tv')
                    AND item."WorkId" <> identity."WorkId"
                    AND NOT work."IsAdult"
                    AND work."ImageUrl" IS NOT NULL
                    AND NOT EXISTS (SELECT FROM "MediaProgress" AS seen WHERE seen."ProfileId" = @ProfileId AND seen."WorkId" = item."WorkId")
                    AND NOT EXISTS (SELECT FROM "WatchlistEntries" AS kept WHERE kept."ProfileId" = @ProfileId AND kept."WorkId" = item."WorkId")
                GROUP BY
                    identity."WorkId",
                    item."WorkId"
                ORDER BY
                    identity."WorkId",
                    min((feed."Page" - 1) * 1000 + item."Position"),
                    item."WorkId";
                """;
            sql.Parameters.Add(new TasteSeedQueryData(profileId, seeds));
            return await ctx.ReadSql.ReadListAsync<TasteSeedTitleData>(sql, ct);
        }

        // Replaces a profile's stored rows, the newest title first.
        public static async Task StoreTasteSeedsAsync(this LogicContext ctx, TasteSeedStoreData data, CancellationToken ct)
        {
            var remove = new SqlStatement();
            remove.Statement = """DELETE FROM "ProfileTasteSeeds" WHERE "ProfileId" = @ProfileId;""";
            remove.Parameters.Add(new ProfileParameters(data.ProfileId));
            await ctx.ExecuteAsyncForAffectedRows(remove, ct);

            var add = new SqlStatement();
            add.Statement =
                """
                INSERT INTO "ProfileTasteSeeds" ("ProfileId", "Place", "ScopeSlug", "WorkId", "WorkIds")
                SELECT @ProfileId, seed."Place", seed."Scope", seed."WorkId", ARRAY(SELECT title::bigint FROM jsonb_array_elements_text(seed."Works") WITH ORDINALITY AS item (title, place) ORDER BY item.place)
                FROM jsonb_to_recordset(@Seeds::jsonb) AS seed ("Place" smallint, "Scope" text, "WorkId" bigint, "Works" jsonb);
                """;
            add.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(add, ct);
        }

        // The stored rows of these scopes, the newest title first; what was watched or kept since the job ran is left out.
        public static async Task<IReadOnlyList<DiscoverSeedV1>> ReadStoredTasteSeedsAsync(this LogicContext ctx, long profileId, IReadOnlyList<string> scopeSlugs, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    seed."WorkId",
                    ARRAY(
                        SELECT item.title FROM unnest(seed."WorkIds") WITH ORDINALITY AS item (title, place)
                        WHERE NOT EXISTS (SELECT FROM "MediaProgress" AS seen WHERE seen."ProfileId" = @ProfileId AND seen."WorkId" = item.title)
                            AND NOT EXISTS (SELECT FROM "WatchlistEntries" AS kept WHERE kept."ProfileId" = @ProfileId AND kept."WorkId" = item.title)
                        ORDER BY item.place
                    ) AS "WorkIds"
                FROM
                    "ProfileTasteSeeds" AS seed
                WHERE
                    seed."ProfileId" = @ProfileId
                    AND seed."ScopeSlug" = ANY(@ScopeSlugs)
                ORDER BY
                    seed."Place";
                """;
            sql.Parameters.Add(new ProfileParameters(profileId));
            sql.Parameters.Add(new TasteSeedScopeData(scopeSlugs));
            return await ctx.ReadSql.ReadListAsync<DiscoverSeedV1>(sql, ct);
        }
    }
}
