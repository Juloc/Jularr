using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Media
{
    // MyDubList's anime with a German dub, as AniList entries. A new list replaces all rows at once; cards and title pages read them.
    internal static class AnimeDubLogic
    {
        // A Work (as work."Id") as a whole has a German dub: its own AniList entry or any AniList entry in its TheTVDB series has one.
        public const string WorkHasGermanDub =
            """
            EXISTS (
                SELECT
                    1
                FROM
                    "WorkExternalIdentities" AS dub_identity
                    JOIN "AnimeGermanDubs" AS dub ON dub."AniListId" = CASE WHEN dub_identity."Value" ~ '^[1-9][0-9]{0,8}$' THEN dub_identity."Value"::integer END
                WHERE
                    dub_identity."WorkId" = work."Id"
                    AND dub_identity."Namespace" = 'anilist'
            )
            OR EXISTS (
                SELECT
                    1
                FROM
                    "WorkExternalIdentities" AS dub_identity
                    JOIN "AnimeMappings" AS dub_mapping ON dub_mapping."TvdbId" = CASE WHEN dub_identity."Value" ~ '^[1-9][0-9]{0,8}$' THEN dub_identity."Value"::integer END
                    JOIN "AnimeGermanDubs" AS dub ON dub."AniListId" = dub_mapping."AniListId"
                WHERE
                    dub_identity."WorkId" = work."Id"
                    AND dub_identity."Namespace" = 'tvdb'
            )
            """;

        public static Task<AnimeDubSourceData> ReadAnimeDubSourceAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    source."ListETag" AS "ETag",
                    source."MappingETag",
                    (SELECT count(*) FROM "AnimeGermanDubs") AS "Rows"
                FROM
                    "AnimeDubSources" AS source;
                """;
            return ctx.ReadSql.ReadRequiredAsync<AnimeDubSourceData>(sql, ct);
        }

        // The entries of the new list replace the old ones, and the list is the loaded one.
        public static async Task SaveAnimeDubsAsync(this LogicContext ctx, AnimeDubLoadData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                LOCK TABLE "AnimeGermanDubs" IN EXCLUSIVE MODE;

                DELETE FROM
                    "AnimeGermanDubs";

                INSERT INTO
                    "AnimeGermanDubs" ("AniListId")
                SELECT DISTINCT
                    item.value::integer
                FROM
                    jsonb_array_elements_text(@AniListIds::jsonb) AS item
                WHERE
                    item.value ~ '^[1-9][0-9]{0,8}$';

                UPDATE
                    "AnimeDubSources"
                SET
                    "ListETag" = @ETag,
                    "MappingETag" = @MappingETag,
                    "CheckedAt" = now(),
                    "LoadedAt" = now()
                WHERE
                    "Id";
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The loaded list is still the current one.
        public static async Task MarkAnimeDubsCheckedAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "AnimeDubSources"
                SET
                    "CheckedAt" = now()
                WHERE
                    "Id";
                """;
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Which of the Works have a German dub: as a whole, its own AniList entry or any AniList entry in its TheTVDB series; at a season, an entry in that season.
        public static Task<IReadOnlyList<AnimeDubWorkData>> ReadGermanDubWorksAsync(this LogicContext ctx, AnimeDubLookupData works, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT DISTINCT
                    item."WorkId",
                    item."SeasonNumber"
                FROM
                    jsonb_to_recordset(@Works::jsonb) AS item ("WorkId" bigint, "SeasonNumber" integer)
                WHERE
                    item."SeasonNumber" IS NULL AND EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkExternalIdentities" AS identity
                            JOIN "AnimeGermanDubs" AS dub ON dub."AniListId" = CASE WHEN identity."Value" ~ '^[1-9][0-9]{0,8}$' THEN identity."Value"::integer END
                        WHERE
                            identity."WorkId" = item."WorkId"
                            AND identity."Namespace" = 'anilist'
                    )
                    OR EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkExternalIdentities" AS identity
                            JOIN "AnimeMappings" AS mapping ON mapping."TvdbId" = CASE WHEN identity."Value" ~ '^[1-9][0-9]{0,8}$' THEN identity."Value"::integer END
                            JOIN "AnimeGermanDubs" AS dub ON dub."AniListId" = mapping."AniListId"
                        WHERE
                            identity."WorkId" = item."WorkId"
                            AND identity."Namespace" = 'tvdb'
                            AND (item."SeasonNumber" IS NULL OR mapping."SeasonNumber" = item."SeasonNumber")
                    )
                LIMIT 1000;
                """;
            sql.Parameters.Add(works);
            return ctx.ReadSql.ReadListAsync<AnimeDubWorkData>(sql, ct);
        }
    }
}
