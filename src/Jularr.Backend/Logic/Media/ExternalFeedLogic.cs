using System.Security;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Media
{
    internal static class ExternalFeedLogic
    {
        // The catalog a list's titles belong to: TMDB's series lists give only the order of TheTVDB series.
        public static string CatalogOf(string feedNamespace) => feedNamespace == "tmdb_tv" ? "tvdb" : feedNamespace;

        public static async Task<IReadOnlyList<ExternalFeedData>> ReadMissingExternalFeedsAsync(this LogicContext ctx, ExternalFeedRefreshData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH candidates AS (
                    SELECT
                        entry."Namespace",
                        entry."MediaTypeId",
                        entry."MediaSubtypeId",
                        entry."DiscoverFeedTypeId",
                        entry."Page",
                        entry."SourceValue"
                    FROM
                        jsonb_to_recordset(@Feeds::jsonb) AS entry (
                            "Namespace" varchar(16), "MediaTypeId" smallint, "MediaSubtypeId" smallint,
                            "DiscoverFeedTypeId" smallint, "Page" integer, "SourceValue" varchar(64)
                        )
                    UNION ALL
                    SELECT
                        identity."Namespace",
                        CASE WHEN identity."Namespace" = 'tmdb_movie' THEN 1 ELSE 2 END::smallint,
                        NULL::smallint,
                        NULL::smallint,
                        1,
                        identity."Value"
                    FROM
                        -- Recommendations are prepared for Works with details or a tie to the library, not for every catalog title.
                        (
                            SELECT
                                work."Id"
                            FROM
                                "Works" AS work
                            WHERE
                                work."DetailedAt" IS NOT NULL
                            UNION
                            SELECT
                                library."WorkId"
                            FROM
                                "WorkLibraryRelations" AS library
                        ) AS kept
                        JOIN "WorkExternalIdentities" AS identity ON identity."WorkId" = kept."Id"
                    WHERE
                        identity."Namespace" IN ('tmdb_movie', 'tmdb_tv')
                        AND CASE WHEN identity."Value" ~ '^[1-9][0-9]{0,9}$' THEN identity."Value"::bigint BETWEEN 1 AND 2147483647 ELSE FALSE END
                ), localized AS (
                    SELECT
                        candidate."Namespace",
                        candidate."MediaTypeId",
                        candidate."MediaSubtypeId",
                        candidate."DiscoverFeedTypeId",
                        candidate."Page",
                        candidate."SourceValue",
                        CASE WHEN candidate."Namespace" IN ('tmdb_movie', 'tmdb_tv') THEN locale."Locale" END AS "Language"
                    FROM
                        candidates AS candidate
                        JOIN "MediaTypes" AS type ON type."Id" = candidate."MediaTypeId" AND type."IsEnabled"
                        LEFT JOIN "MediaSubtypes" AS subtype ON subtype."Id" = candidate."MediaSubtypeId"
                        JOIN "Providers" AS provider ON provider."Key" = CASE WHEN candidate."Namespace" IN ('tmdb_movie', 'tmdb_tv') THEN 'tmdb' ELSE candidate."Namespace" END
                        CROSS JOIN "InstanceSettings" AS settings
                        JOIN "UiLocales" AS locale ON locale."Id" = settings."UiLocaleId"
                    WHERE
                        (candidate."MediaSubtypeId" IS NULL OR subtype."IsEnabled")
                        AND provider."IsEnabled"
                        AND (provider."Key" <> 'tmdb' OR provider."ProtectedSecret" IS NOT NULL)
                        -- AniList's trending lists (1 trending, 5 this season) are kept also over its whole catalog (DiscoverScopes.IsProviderOrdered).
                        AND (candidate."SourceValue" IS NOT NULL OR candidate."Namespace" <> ALL(@WholeCatalogs) OR candidate."Namespace" = 'anilist' AND candidate."DiscoverFeedTypeId" IN (1, 5))
                )
                SELECT
                    candidate."Namespace",
                    candidate."MediaTypeId",
                    candidate."MediaSubtypeId",
                    candidate."DiscoverFeedTypeId",
                    candidate."Page",
                    candidate."SourceValue",
                    candidate."Language"
                FROM
                    localized AS candidate
                WHERE NOT EXISTS (
                    SELECT 1
                    FROM "ExternalWorkFeeds" AS feed
                    WHERE
                        feed."Namespace" = candidate."Namespace"
                        AND feed."MediaTypeId" = candidate."MediaTypeId"
                        AND feed."MediaSubtypeId" IS NOT DISTINCT FROM candidate."MediaSubtypeId"
                        AND feed."DiscoverFeedTypeId" IS NOT DISTINCT FROM candidate."DiscoverFeedTypeId"
                        AND feed."Page" = candidate."Page"
                        AND feed."SourceValue" IS NOT DISTINCT FROM candidate."SourceValue"
                        AND feed."Language" IS NOT DISTINCT FROM candidate."Language"
                )
                ORDER BY
                    candidate."SourceValue" NULLS FIRST,
                    candidate."Namespace",
                    candidate."MediaSubtypeId" NULLS FIRST,
                    candidate."DiscoverFeedTypeId"
                LIMIT @Limit;
                """;
            sql.Parameters.Add(data);
            return await ctx.ReadSql.ReadListAsync<ExternalFeedData>(sql, ct);
        }

        // Only the refresh service calls this selection. Cache reads never compare timestamps.
        public static async Task<IReadOnlyList<ExternalFeedData>> ReadDueExternalFeedsAsync(this LogicContext ctx, ExternalFeedRefreshData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    feed."Namespace",
                    feed."MediaTypeId",
                    feed."MediaSubtypeId",
                    feed."DiscoverFeedTypeId",
                    feed."Page",
                    feed."SourceValue",
                    feed."Language"
                FROM
                    "ExternalWorkFeeds" AS feed
                    JOIN "MediaTypes" AS type ON type."Id" = feed."MediaTypeId" AND type."IsEnabled"
                    LEFT JOIN "MediaSubtypes" AS subtype ON subtype."Id" = feed."MediaSubtypeId"
                    JOIN "Providers" AS provider ON provider."Key" = CASE WHEN feed."Namespace" IN ('tmdb_movie', 'tmdb_tv') THEN 'tmdb' ELSE feed."Namespace" END
                    CROSS JOIN "InstanceSettings" AS settings
                    JOIN "UiLocales" AS locale ON locale."Id" = settings."UiLocaleId"
                WHERE
                    (feed."MediaSubtypeId" IS NULL OR subtype."IsEnabled")
                    AND provider."IsEnabled"
                    AND (provider."Key" <> 'tmdb' OR provider."ProtectedSecret" IS NOT NULL)
                    AND (provider."Key" <> 'tmdb' OR feed."Language" = locale."Locale")
                    -- AniList's trending lists (1 trending, 5 this season) are kept also over its whole catalog (DiscoverScopes.IsProviderOrdered).
                    AND (feed."SourceValue" IS NOT NULL OR feed."Namespace" <> ALL(@WholeCatalogs) OR feed."Namespace" = 'anilist' AND feed."DiscoverFeedTypeId" IN (1, 5))
                    AND feed."RetryAfter" <= @Now
                    AND (
                        feed."RefreshedAt" IS NULL
                        OR feed."RefreshedAt" <= @Now - CASE
                            WHEN feed."SourceValue" IS NOT NULL THEN interval '12 hours'
                            WHEN feed."Namespace" NOT IN ('tmdb_movie', 'tmdb_tv') OR (feed."DiscoverFeedTypeId" = 1 AND feed."Page" = 1) THEN interval '6 hours'
                            ELSE interval '3 minutes'
                        END
                    )
                ORDER BY
                    feed."RetryAfter",
                    feed."Id"
                LIMIT @Limit;
                """;
            sql.Parameters.Add(data);
            return await ctx.ReadSql.ReadListAsync<ExternalFeedData>(sql, ct);
        }

        public static async Task<IReadOnlyList<ExternalWorkData>?> ReadExternalFeedAsync(this LogicContext ctx, ExternalFeedData feed, CancellationToken ct)
        {
            if (!await ctx.KeepsDiscoverListsAsync(ct))
            {
                throw new SecurityException("Discover keeps no lists without the Caching module.");
            }

            var state = new SqlStatement();
            state.Statement =
                """
                SELECT
                    feed."Id" AS "FeedId"
                FROM
                    "ExternalWorkFeeds" AS feed
                WHERE
                    feed."Key" = @Key
                    AND feed."RefreshedAt" IS NOT NULL;
                """;
            state.Parameters.Add(feed);
            if (await ctx.ReadSql.ReadOptionalAsync<ExternalFeedStateData>(state, ct) is null)
            {
                return null;
            }

            // Each Work under its identity in the list's catalog; an anime season under the entry of that season. A Work's own cover comes before the catalog's.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    CASE feed."Namespace" WHEN 'tmdb_tv' THEN 'tvdb' ELSE feed."Namespace" END AS "Namespace",
                    coalesce(season."Value", identity."Value") AS "Value",
                    work."CanonicalTitle" AS "Title",
                    work."OriginalTitle",
                    work."ReleaseYear"::integer AS "ReleaseYear",
                    work."Overview",
                    work."Creator",
                    coalesce(cover."PosterUrl", work."ImageUrl") AS "ImageUrl",
                    coalesce(work."BackdropUrl", cover."BackdropUrl") AS "BackdropUrl",
                    work."FetchedAt",
                    work."Rating",
                    work."Id" AS "WorkId",
                    item."SeasonNumber"::integer AS "SeasonNumber"
                FROM
                    "ExternalWorkFeeds" AS feed
                    JOIN "ExternalWorkFeedItems" AS item ON item."FeedId" = feed."Id"
                    JOIN "Works" AS work ON work."Id" = item."WorkId"
                    LEFT JOIN "WorkExternalIdentities" AS identity ON identity."WorkId" = work."Id"
                        AND identity."Namespace" = CASE feed."Namespace" WHEN 'tmdb_tv' THEN 'tvdb' ELSE feed."Namespace" END
                    LEFT JOIN LATERAL (
                        SELECT
                            mapped."Value"
                        FROM
                            "WorkUnits" AS unit
                            JOIN "WorkUnitExternalIdentities" AS mapped ON mapped."WorkUnitId" = unit."Id" AND mapped."Namespace" = feed."Namespace"
                        WHERE
                            item."SeasonNumber" IS NOT NULL
                            AND unit."WorkId" = work."Id"
                            AND unit."WorkUnitTypeId" = 1
                            AND unit."Number" = item."SeasonNumber"
                        ORDER BY
                            mapped."EpisodeOffset",
                            mapped."Id"
                        LIMIT 1
                    ) AS season ON TRUE
                    LEFT JOIN LATERAL (
                        SELECT
                            (array_agg(fact."Value" ORDER BY fact."Value" LIKE '/api/v1/covers/%' DESC, fact."IsManual" DESC) FILTER (WHERE fact."FactKey" = 'Poster'))[1] AS "PosterUrl",
                            (array_agg(fact."Value" ORDER BY fact."Value" LIKE '/api/v1/covers/%' DESC, fact."IsManual" DESC) FILTER (WHERE fact."FactKey" = 'Backdrop'))[1] AS "BackdropUrl"
                        FROM
                            "WorkMetadataFacts" AS fact
                        WHERE
                            fact."WorkId" = work."Id"
                            AND fact."FactKey" IN ('Poster', 'Backdrop')
                    ) AS cover ON TRUE
                WHERE
                    feed."Key" = @Key
                    AND coalesce(season."Value", identity."Value") IS NOT NULL
                ORDER BY
                    item."Position";
                """;
            sql.Parameters.Add(feed);
            return await ctx.ReadSql.ReadListAsync<ExternalWorkData>(sql, ct);
        }

        // The first page of many kept lists in one statement, each in its provider's order and as old as it is; Shelf keeps them apart. A list the profile's view does
        // not hold a title of (a blocked or hidden category) leaves that title out, as adult titles are left out. Where one list is kept in several languages, the
        // one refreshed last counts.
        public static async Task<IReadOnlyList<ExternalKeptShelfItemData>> ReadKeptExternalShelvesAsync(this LogicContext ctx, ExternalWorkShelfQueryData data, CancellationToken ct)
        {
            var sql = new SqlStatement { DisableJit = true };
            sql.Statement =
                """
                SELECT
                    shelf."Shelf",
                    listed."Namespace",
                    listed."Value",
                    listed."Title",
                    listed."ReleaseYear",
                    listed."Overview",
                    listed."Creator",
                    listed."ImageUrl",
                    listed."BackdropUrl",
                    listed."Rating",
                    listed."WorkId",
                    listed."MediaStateTypeId",
                    listed."PlexUrl",
                    listed."CatalogFormatId",
                    listed."SeasonNumber"
                FROM
                    jsonb_to_recordset(@Shelves::jsonb) AS shelf ("Shelf" integer, "Namespace" text, "MediaTypeId" smallint, "MediaSubtypeId" smallint, "Feed" smallint)
                    CROSS JOIN LATERAL (
                        SELECT
                            kept."Id",
                            kept."Namespace"
                        FROM
                            "ExternalWorkFeeds" AS kept
                        WHERE
                            kept."Namespace" = shelf."Namespace"
                            AND kept."MediaTypeId" = shelf."MediaTypeId"
                            AND coalesce(kept."MediaSubtypeId", 0) = shelf."MediaSubtypeId"
                            AND kept."DiscoverFeedTypeId" = shelf."Feed"
                            AND kept."Page" = 1
                            AND kept."SourceValue" IS NULL
                        ORDER BY
                            kept."RefreshedAt" DESC NULLS LAST,
                            kept."Id"
                        LIMIT 1
                    ) AS feed
                    CROSS JOIN LATERAL (
                        SELECT
                            CASE feed."Namespace" WHEN 'tmdb_tv' THEN 'tvdb' ELSE feed."Namespace" END AS "Namespace",
                            coalesce(season."Value", identity."Value") AS "Value",
                            work."CanonicalTitle" AS "Title",
                            work."ReleaseYear"::integer AS "ReleaseYear",
                            work."Overview",
                            work."Creator",
                            coalesce(cover."PosterUrl", work."ImageUrl") AS "ImageUrl",
                            coalesce(work."BackdropUrl", cover."BackdropUrl") AS "BackdropUrl",
                            work."Rating",
                            work."Id" AS "WorkId",
                            state."MediaStateTypeId",
                            (
                                SELECT
                                    'https://app.plex.tv/desktop/#!/server/' || provider."ExternalId" || '/details?key=%2Flibrary%2Fmetadata%2F' || plex."Value"
                                FROM
                                    "WorkExternalIdentities" AS plex
                                    JOIN "Providers" AS provider ON provider."Key" = 'plex' AND provider."IsEnabled" AND provider."ExternalId" IS NOT NULL
                                WHERE
                                    plex."WorkId" = work."Id"
                                    AND plex."Namespace" = 'plex'
                                LIMIT 1
                            ) AS "PlexUrl",
                            work."CatalogFormatId",
                            item."SeasonNumber"::integer AS "SeasonNumber",
                            item."Position"
                        FROM
                            "ExternalWorkFeedItems" AS item
                            JOIN "Works" AS work ON work."Id" = item."WorkId"
                            LEFT JOIN "WorkExternalIdentities" AS identity ON identity."WorkId" = work."Id"
                                AND identity."Namespace" = CASE feed."Namespace" WHEN 'tmdb_tv' THEN 'tvdb' ELSE feed."Namespace" END
                            LEFT JOIN LATERAL (
                                SELECT
                                    mapped."Value"
                                FROM
                                    "WorkUnits" AS unit
                                    JOIN "WorkUnitExternalIdentities" AS mapped ON mapped."WorkUnitId" = unit."Id" AND mapped."Namespace" = feed."Namespace"
                                WHERE
                                    item."SeasonNumber" IS NOT NULL
                                    AND unit."WorkId" = work."Id"
                                    AND unit."WorkUnitTypeId" = 1
                                    AND unit."Number" = item."SeasonNumber"
                                ORDER BY
                                    mapped."EpisodeOffset",
                                    mapped."Id"
                                LIMIT 1
                            ) AS season ON TRUE
                            LEFT JOIN LATERAL (
                                SELECT
                                    (array_agg(fact."Value" ORDER BY fact."IsManual" DESC) FILTER (WHERE fact."FactKey" = 'Poster'))[1] AS "PosterUrl",
                                    (array_agg(fact."Value" ORDER BY fact."IsManual" DESC) FILTER (WHERE fact."FactKey" = 'Backdrop'))[1] AS "BackdropUrl"
                                FROM
                                    "WorkMetadataFacts" AS fact
                                WHERE
                                    fact."WorkId" = work."Id"
                                    AND fact."FactKey" IN ('Poster', 'Backdrop')
                                    AND fact."Value" LIKE '/api/v1/covers/%'
                            ) AS cover ON TRUE
                            LEFT JOIN LATERAL (
                                SELECT
                                    scoped."MediaStateTypeId"
                                FROM
                                    "ProfileWorkStates" AS scoped
                                WHERE
                                    scoped."ProfileId" = @ProfileId
                                    AND scoped."WorkId" = work."Id"
                                OFFSET 0
                            ) AS state ON TRUE
                        WHERE
                            item."FeedId" = feed."Id"
                            AND NOT work."IsAdult"
                            AND coalesce(season."Value", identity."Value") IS NOT NULL
                            AND EXISTS (
                                SELECT
                                    1
                                FROM
                                    (
                                        SELECT
                                            scoped."IsHidden"
                                        FROM
                                            "ProfileWorks" AS scoped
                                        WHERE
                                            scoped."ProfileId" = @ProfileId
                                            AND scoped."WorkId" = work."Id"
                                        OFFSET 0
                                    ) AS visible
                                WHERE
                                    NOT visible."IsHidden"
                            )
                        ORDER BY
                            item."Position"
                        LIMIT @Limit
                    ) AS listed
                ORDER BY
                    shelf."Shelf",
                    listed."Position";
                """;
            sql.Parameters.Add(data);
            sql.Parameters.Add(new ExternalKeptShelfData(ExternalWorkLogic.ShelfSize));
            return await ctx.ReadSql.ReadListAsync<ExternalKeptShelfItemData>(sql, ct);
        }

        public static async Task SaveExternalFeedAsync(this LogicContext ctx, ExternalFeedData feed, IReadOnlyList<ExternalWorkData> works, CancellationToken ct)
        {
            if (!await ctx.KeepsDiscoverListsAsync(ct))
            {
                throw new SecurityException("Discover keeps no lists without the Caching module.");
            }

            var list = new ExternalWorkListData(CatalogOf(feed.Namespace), feed.MediaTypeId, feed.MediaSubtypeId);
            var saved = await ctx.SaveExternalWorksAsync(new ExternalWorkBatchData(list, works, feed.DiscoverFeedTypeId == DiscoverFeedType.Trending && feed.Page == 1 && feed.SourceValue is null), ct);
            var data = new ExternalFeedUpdateData(feed, works, saved);

            var upsert = new SqlStatement();
            upsert.Statement =
                """
                INSERT INTO "ExternalWorkFeeds" (
                    "Key",
                    "Namespace",
                    "MediaTypeId",
                    "MediaSubtypeId",
                    "DiscoverFeedTypeId",
                    "Page",
                    "SourceValue",
                    "Language",
                    "RefreshedAt"
                ) VALUES (
                    @Key,
                    @Namespace,
                    @MediaTypeId,
                    @MediaSubtypeId,
                    @DiscoverFeedTypeId,
                    @Page,
                    @SourceValue,
                    @Language,
                    statement_timestamp()
                )
                ON CONFLICT ("Key") DO UPDATE SET
                    "RefreshedAt" = statement_timestamp(),
                    "RetryAfter" = statement_timestamp();
                """;
            upsert.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(upsert, ct) != 1)
            {
                throw new InvalidOperationException("The feed was not saved.");
            }

            var remove = new SqlStatement();
            remove.Statement =
                """
                DELETE FROM "ExternalWorkFeedItems" AS item
                USING "ExternalWorkFeeds" AS feed
                WHERE
                    feed."Key" = @Key
                    AND item."FeedId" = feed."Id";
                """;
            remove.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(remove, ct);

            var insert = new SqlStatement();
            insert.Statement =
                """
                INSERT INTO "ExternalWorkFeedItems" (
                    "FeedId",
                    "Position",
                    "WorkId",
                    "SeasonNumber"
                )
                SELECT
                    feed."Id",
                    entry."Position",
                    entry."WorkId",
                    entry."SeasonNumber"
                FROM
                    "ExternalWorkFeeds" AS feed
                    CROSS JOIN jsonb_to_recordset(@Items::jsonb) AS entry ("Position" integer, "WorkId" bigint, "SeasonNumber" smallint)
                WHERE
                    feed."Key" = @Key;
                """;
            insert.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(insert, ct) != data.Count)
            {
                throw new InvalidOperationException("The feed contains an unknown provider identity.");
            }
        }

        public static async Task PostponeExternalFeedAsync(this LogicContext ctx, ExternalFeedRetryData data, CancellationToken ct)
        {
            if (!await ctx.KeepsDiscoverListsAsync(ct))
            {
                throw new SecurityException("Discover keeps no lists without the Caching module.");
            }
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO "ExternalWorkFeeds" (
                    "Key",
                    "Namespace",
                    "MediaTypeId",
                    "MediaSubtypeId",
                    "DiscoverFeedTypeId",
                    "Page",
                    "SourceValue",
                    "Language",
                    "RetryAfter"
                ) VALUES (
                    @Key,
                    @Namespace,
                    @MediaTypeId,
                    @MediaSubtypeId,
                    @DiscoverFeedTypeId,
                    @Page,
                    @SourceValue,
                    @Language,
                    @RetryAfter
                )
                ON CONFLICT ("Key") DO UPDATE SET
                    "RetryAfter" = EXCLUDED."RetryAfter";
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new InvalidOperationException("The feed retry was not saved.");
            }
        }

        // With the Caching module's sub-option on, the catalogs whose Discover lists get their details in advance, each with its own request budget; none while it is off.
        // A catalog without settings of its own has no budget. The refresh runs only while Discover keeps its lists.
        public static async Task<IReadOnlyList<CatalogPrefetchData>> ReadCatalogPrefetchesAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    sync."Namespace",
                    sync."RequestsPerMinute"::integer AS "RequestsPerMinute",
                    sync."PausesWhileUsed"
                FROM
                    "ExternalWorkSyncs" AS sync
                    JOIN "InstanceSettings" AS settings ON settings."Id" = 1 AND settings."DetailsDiscoverAhead"
                ORDER BY
                    sync."Namespace";
                """;
            return await ctx.ReadSql.ReadListAsync<CatalogPrefetchData>(sql, ct);
        }

        // The next titles of a catalog's Discover lists that have no details yet and a catalog entry that can give them, in the lists' order; TMDB's series lists
        // are TheTVDB's. Recommendations of a Work are no Discover list.
        public static async Task<IReadOnlyList<WorkIdData>> ReadUndetailedDiscoverWorksAsync(this LogicContext ctx, CatalogPrefetchQueryData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    listed."Id"
                FROM (
                    SELECT DISTINCT ON (work."Id")
                        work."Id",
                        item."Position",
                        feed."Id" AS "FeedId"
                    FROM
                        "ExternalWorkFeeds" AS feed
                        JOIN "ExternalWorkFeedItems" AS item ON item."FeedId" = feed."Id"
                        JOIN "Works" AS work ON work."Id" = item."WorkId"
                    WHERE
                        CASE feed."Namespace" WHEN 'tmdb_tv' THEN 'tvdb' ELSE feed."Namespace" END = @Namespace
                        AND feed."SourceValue" IS NULL
                        AND work."DetailedAt" IS NULL
                        AND work."Id" <> ALL(@Skipped)
                        AND EXISTS (
                            SELECT 1
                            FROM
                                "WorkExternalIdentities" AS identity
                            WHERE
                                identity."WorkId" = work."Id"
                                AND (identity."Namespace" IN ('tmdb_movie', 'tvdb', 'openlibrary', 'musicbrainz', 'igdb') OR identity."Namespace" = 'anilist' AND work."MediaTypeId" = 3))
                    ORDER BY
                        work."Id",
                        item."Position",
                        feed."Id"
                ) AS listed
                ORDER BY
                    listed."Position",
                    listed."FeedId",
                    listed."Id"
                LIMIT @Limit;
                """;
            sql.Parameters.Add(data);
            return await ctx.ReadSql.ReadListAsync<WorkIdData>(sql, ct);
        }
    }
}
