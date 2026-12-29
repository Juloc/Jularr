using System.Text.RegularExpressions;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Instance;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Instance;

namespace Jularr.Backend.Logic.Media
{
    // The provider catalog Discover keeps: every title it loaded once, the current trending lists in their order.
    internal static class ExternalWorkLogic
    {
        // The one rule for how much of the provider catalogs is kept, for the whole instance: without the Caching module (key DiscoverCache) only the library and
        // opened titles (lean), with it also Discover's lists (standard), with its sub-option LocalDiscovery the whole catalog (full).
        public static CachingTier CachingTierOf(bool caching, bool fullCatalog) => !caching ? CachingTier.Lean : fullCatalog ? CachingTier.Full : CachingTier.Standard;

        public static async Task<CachingTier> ReadCachingTierAsync(this LogicContext ctx, CancellationToken ct)
        {
            var modules = await ctx.ReadModuleStatesAsync(new InstanceModuleParameters(["DiscoverCache", "LocalDiscovery"]), ct);
            return CachingTierOf(modules.Any(module => module.Key == "DiscoverCache" && module.IsEnabled), modules.Any(module => module.Key == "LocalDiscovery" && module.IsEnabled));
        }

        // Catalogs with a full list may be kept whole; on the full tier every other one keeps Discover's lists.
        public static readonly IReadOnlySet<string> FullSyncCatalogs = new HashSet<string>(StringComparer.Ordinal) { "tmdb_movie", "anilist" };

        public static CachingTier CatalogTier(CachingTier tier, string @namespace) => tier == CachingTier.Full && !FullSyncCatalogs.Contains(@namespace) ? CachingTier.Standard : tier;

        // Above the lean tier Discover keeps its lists and answers from them; on the lean tier it asks the provider each time.
        public static async Task<bool> KeepsDiscoverListsAsync(this LogicContext ctx, CancellationToken ct) => await ctx.ReadCachingTierAsync(ct) != CachingTier.Lean;

        // The one owner of catalog rows: every title a list, search or relation names is a Work with its identity, found again by that identity.
        // An anime entry AniList knows as a season of a series is that series with the season, also while an earlier entry of its own still waits to be merged into it.
        // A TheTVDB series a TMDB list, TheTVDB's search or Sonarr named keeps TMDB's and IMDb's ids as well; a series Work known only by that TMDB or IMDb id is the
        // same Work and takes the TheTVDB id.
        public static async Task<IReadOnlyList<ExternalWorkSavedData>> SaveExternalWorksAsync(this LogicContext ctx, ExternalWorkBatchData data, CancellationToken ct)
        {
            if (data.Values.Length == 0) return [];

            // Saves of one catalog wait for each other, so a title never becomes two Works.
            var sql = new SqlStatement();
            sql.Statement = "SELECT pg_advisory_xact_lock(hashtextextended('catalog-works:' || @Namespace, 0));";
            sql.Parameters.Add(data);
            await ctx.Sql.ExecuteScalarAsync(sql, ct);

            // A new trending list replaces the old order of its type.
            if (data.IsTrending)
            {
                sql = new SqlStatement();
                sql.Statement =
                    """
                    UPDATE
                        "Works" AS work
                    SET
                        "TrendingRank" = NULL
                    WHERE
                        work."CatalogNamespace" = @Namespace
                        AND work."MediaTypeId" = @MediaTypeId
                        AND coalesce(work."MediaSubtypeId", 0) = coalesce(@MediaSubtypeId::smallint, 0)
                        AND work."TrendingRank" IS NOT NULL;
                    """;
                sql.Parameters.Add(data);
                await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            }

            // A list or search that knows less than an earlier read keeps what was known; only secure image addresses are kept.
            // A Work keeps its title, year and subtype once it has details, belongs to the library or a person chose its subtype, a list without a subtype never
            // clears one, and another catalog's Work keeps its catalog fields.
            sql = new SqlStatement();
            sql.Statement =
                """
                WITH item AS (
                    SELECT DISTINCT ON (entry."Value")
                        entry."Value",
                        entry."Title",
                        entry."OriginalTitle",
                        nullif(entry."ReleaseYear", 0)::smallint AS "ReleaseYear",
                        entry."Overview",
                        entry."Creator",
                        CASE WHEN entry."ImageUrl" ~ '^https://' AND length(entry."ImageUrl") <= 500 THEN entry."ImageUrl" END AS "ImageUrl",
                        CASE WHEN entry."BackdropUrl" ~ '^https://' AND length(entry."BackdropUrl") <= 500 THEN entry."BackdropUrl" END AS "BackdropUrl",
                        nullif(entry."Rating", 0) AS "Rating",
                        CASE WHEN @IsTrending THEN entry."Rank"::integer END AS "TrendingRank",
                        entry."TmdbValue",
                        entry."ImdbValue",
                        nullif(entry."CatalogFormatId", 0)::smallint AS "CatalogFormatId"
                    FROM
                        unnest(@Values, @Titles, @OriginalTitles, @ReleaseYears, @Overviews, @Creators, @ImageUrls, @BackdropUrls, @Ratings, @TmdbValues, @ImdbValues,
                            @CatalogFormatIds) WITH ORDINALITY
                            AS entry ("Value", "Title", "OriginalTitle", "ReleaseYear", "Overview", "Creator", "ImageUrl", "BackdropUrl", "Rating", "TmdbValue", "ImdbValue",
                                "CatalogFormatId", "Rank")
                    ORDER BY
                        entry."Value",
                        entry."Rank"
                ), resolved AS (
                    SELECT
                        item."Value",
                        item."TmdbValue",
                        item."ImdbValue",
                        coalesce(identity."WorkId", linked."WorkId") AS "KnownWorkId",
                        linked."WorkId" IS NOT NULL AS "IsLinked",
                        season."WorkId" AS "SeriesWorkId",
                        season."SeasonNumber",
                        EXISTS (SELECT 1 FROM "WorkLibraryRelations" AS library WHERE library."WorkId" = coalesce(identity."WorkId", linked."WorkId")) AS "IsInLibrary"
                    FROM
                        item
                        LEFT JOIN "WorkExternalIdentities" AS identity ON identity."Namespace" = @Namespace AND identity."Value" = item."Value"
                        LEFT JOIN LATERAL (
                            SELECT
                                other."WorkId"
                            FROM
                                "WorkExternalIdentities" AS other
                                JOIN "Works" AS work ON work."Id" = other."WorkId" AND work."MediaTypeId" = 2
                            WHERE
                                (other."Namespace" = 'tmdb_tv' AND other."Value" = item."TmdbValue" OR other."Namespace" = 'imdb' AND other."Value" = item."ImdbValue")
                                AND NOT EXISTS (SELECT 1 FROM "WorkExternalIdentities" AS own WHERE own."WorkId" = other."WorkId" AND own."Namespace" = @Namespace)
                            ORDER BY
                                other."Namespace" = 'tmdb_tv' DESC,
                                other."WorkId"
                            LIMIT 1
                        ) AS linked ON identity."WorkId" IS NULL
                        LEFT JOIN LATERAL (
                            SELECT
                                unit."WorkId",
                                unit."Number"::integer AS "SeasonNumber"
                            FROM
                                "WorkUnitExternalIdentities" AS mapped
                                JOIN "WorkUnits" AS unit ON unit."Id" = mapped."WorkUnitId" AND unit."WorkUnitTypeId" = 1
                            WHERE
                                mapped."Namespace" = @Namespace
                                AND mapped."Value" = item."Value"
                        ) AS season ON TRUE
                ), updated AS (
                    UPDATE
                        "Works" AS work
                    SET
                        "CatalogNamespace" = @Namespace,
                        "CanonicalTitle" = CASE WHEN work."DetailedAt" IS NULL AND NOT resolved."IsInLibrary" THEN item."Title" ELSE work."CanonicalTitle" END,
                        "ReleaseYear" = CASE WHEN work."DetailedAt" IS NULL AND NOT resolved."IsInLibrary" THEN coalesce(item."ReleaseYear", work."ReleaseYear") ELSE work."ReleaseYear" END,
                        "MediaSubtypeId" = CASE
                            WHEN work."DetailedAt" IS NULL AND NOT resolved."IsInLibrary" AND NOT work."IsMediaSubtypeManual" AND work."MediaTypeId" = @MediaTypeId
                                THEN coalesce(@MediaSubtypeId::smallint, work."MediaSubtypeId")
                            ELSE work."MediaSubtypeId"
                        END,
                        "OriginalTitle" = coalesce(item."OriginalTitle", work."OriginalTitle"),
                        "Overview" = coalesce(item."Overview", work."Overview"),
                        "Creator" = coalesce(item."Creator", work."Creator"),
                        "ImageUrl" = coalesce(item."ImageUrl", work."ImageUrl"),
                        "BackdropUrl" = coalesce(item."BackdropUrl", work."BackdropUrl"),
                        "Rating" = coalesce(item."Rating", work."Rating"),
                        "TrendingRank" = coalesce(item."TrendingRank", work."TrendingRank"),
                        "CatalogFormatId" = coalesce(item."CatalogFormatId", work."CatalogFormatId")
                    FROM
                        resolved
                        JOIN item ON item."Value" = resolved."Value"
                    WHERE
                        work."Id" = resolved."KnownWorkId"
                        AND resolved."KnownWorkId" = coalesce(resolved."SeriesWorkId", resolved."KnownWorkId")
                        AND (work."CatalogNamespace" IS NULL OR work."CatalogNamespace" = @Namespace)
                ), fresh AS (
                    SELECT
                        item."Value",
                        item."Title",
                        item."OriginalTitle",
                        item."ReleaseYear",
                        item."Overview",
                        item."Creator",
                        item."ImageUrl",
                        item."BackdropUrl",
                        item."Rating",
                        item."TrendingRank",
                        item."CatalogFormatId",
                        nextval(pg_get_serial_sequence('"Works"', 'Id')) AS "WorkId"
                    FROM
                        item
                        JOIN resolved ON resolved."Value" = item."Value"
                    WHERE
                        resolved."KnownWorkId" IS NULL
                        AND resolved."SeriesWorkId" IS NULL
                ), created AS (
                    INSERT INTO
                        "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "OriginalTitle", "ReleaseYear", "Overview", "Creator", "ImageUrl", "BackdropUrl", "Rating",
                            "TrendingRank", "CatalogNamespace", "CatalogFormatId")
                    SELECT
                        fresh."WorkId",
                        @MediaTypeId,
                        @MediaSubtypeId::smallint,
                        fresh."Title",
                        fresh."OriginalTitle",
                        fresh."ReleaseYear",
                        fresh."Overview",
                        fresh."Creator",
                        fresh."ImageUrl",
                        fresh."BackdropUrl",
                        fresh."Rating",
                        fresh."TrendingRank",
                        @Namespace,
                        fresh."CatalogFormatId"
                    FROM
                        fresh
                ), identified AS (
                    INSERT INTO
                        "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                    SELECT
                        fresh."WorkId",
                        @Namespace,
                        fresh."Value"
                    FROM
                        fresh
                ), links AS (
                    INSERT INTO
                        "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                    SELECT
                        resolved."KnownWorkId",
                        @Namespace,
                        resolved."Value"
                    FROM
                        resolved
                    WHERE
                        resolved."IsLinked"
                    UNION ALL
                    SELECT
                        coalesce(resolved."KnownWorkId", fresh."WorkId"),
                        'tmdb_tv',
                        resolved."TmdbValue"
                    FROM
                        resolved
                        LEFT JOIN fresh ON fresh."Value" = resolved."Value"
                    WHERE
                        resolved."TmdbValue" IS NOT NULL
                        AND resolved."SeriesWorkId" IS NULL
                        AND coalesce(resolved."KnownWorkId", fresh."WorkId") IS NOT NULL
                    UNION ALL
                    SELECT
                        coalesce(resolved."KnownWorkId", fresh."WorkId"),
                        'imdb',
                        resolved."ImdbValue"
                    FROM
                        resolved
                        LEFT JOIN fresh ON fresh."Value" = resolved."Value"
                    WHERE
                        resolved."ImdbValue" IS NOT NULL
                        AND resolved."SeriesWorkId" IS NULL
                        AND coalesce(resolved."KnownWorkId", fresh."WorkId") IS NOT NULL
                    ON CONFLICT DO NOTHING
                )
                SELECT
                    resolved."Value",
                    coalesce(resolved."SeriesWorkId", resolved."KnownWorkId") AS "WorkId",
                    resolved."SeasonNumber"
                FROM
                    resolved
                WHERE
                    coalesce(resolved."SeriesWorkId", resolved."KnownWorkId") IS NOT NULL
                UNION ALL
                SELECT
                    fresh."Value",
                    fresh."WorkId",
                    NULL::integer
                FROM
                    fresh;
                """;
            sql.Parameters.Add(data);
            return await ctx.Sql.ReadListAsync<ExternalWorkSavedData>(sql, ct);
        }

        // The current trending list of a type in its order.
        public static async Task<IReadOnlyList<ExternalWorkData>> ReadTrendingExternalWorksAsync(this LogicContext ctx, ExternalWorkListData list, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    work."CatalogNamespace" AS "Namespace",
                    identity."Value",
                    work."CanonicalTitle" AS "Title",
                    work."OriginalTitle",
                    work."ReleaseYear"::integer AS "ReleaseYear",
                    work."Overview",
                    work."Creator",
                    work."ImageUrl",
                    work."BackdropUrl",
                    work."FetchedAt",
                    work."Rating",
                    work."Id" AS "WorkId",
                    NULL::integer AS "SeasonNumber"
                FROM
                    "Works" AS work
                    JOIN "WorkExternalIdentities" AS identity ON identity."WorkId" = work."Id" AND identity."Namespace" = work."CatalogNamespace"
                WHERE
                    work."CatalogNamespace" = @Namespace
                    AND work."MediaTypeId" = @MediaTypeId
                    AND coalesce(work."MediaSubtypeId", 0) = coalesce(@MediaSubtypeId::smallint, 0)
                    AND work."TrendingRank" IS NOT NULL
                ORDER BY
                    work."TrendingRank",
                    work."Id"
                LIMIT 500;
                """;
            sql.Parameters.Add(list);
            return await ctx.ReadSql.ReadListAsync<ExternalWorkData>(sql, ct);
        }
        // A full sync reads the provider's id list once a day and its changes every six hours.
        public static readonly TimeSpan ChangesInterval = TimeSpan.FromHours(6);

        // Jularr counts as used while someone made a request within these minutes.
        public static readonly TimeSpan UseLasts = TimeSpan.FromMinutes(5);

        public static bool IsListDue(ExternalWorkSyncData sync, DateTimeOffset now) => sync.ListedOn != DateOnly.FromDateTime(now.UtcDateTime) && now.UtcDateTime.Hour >= 9;

        // A catalog without a daily id list walks all its titles; an unfinished walk goes on, a finished one starts again after a week.
        public static readonly TimeSpan FullPassInterval = TimeSpan.FromDays(7);

        public static bool IsFullPassDue(ExternalWorkSyncData sync, DateTimeOffset now) =>
            sync.Cursor is not null || sync.ListedOn is not { } listed || DateOnly.FromDateTime(now.UtcDateTime).DayNumber - listed.DayNumber >= FullPassInterval.Days;

        public static bool AreChangesDue(ExternalWorkSyncData sync, DateTimeOffset now) =>
            sync.ChangesReadAt is not { } read || now - new DateTimeOffset(read, TimeSpan.Zero) >= ChangesInterval;

        // A catalog syncs while it is kept whole, inside one of its windows (none: any time) and, if it waits, while nobody uses Jularr.
        public static bool MaySync(CachingTier tier, ExternalWorkSyncData sync, IReadOnlyList<ExternalWorkSyncWindowData> windows, TimeOnly localTime, bool isUsed)
        {
            if (CatalogTier(tier, sync.Namespace) != CachingTier.Full || sync.PausesWhileUsed && isUsed) return false;
            var own = windows.Where(window => window.Namespace == sync.Namespace).ToArray();
            return own.Length == 0 || own.Any(window => window.StartsAt < window.EndsAt
                ? localTime >= window.StartsAt && localTime < window.EndsAt
                : localTime >= window.StartsAt || localTime < window.EndsAt);
        }

        // Discover's lists of a whole catalog: trending in its order, top by rating among titles enough people rated,
        // new as the most popular of the last weeks and upcoming as the most popular of the coming months;
        // AniList's season lists, all-time popular and Korea's manga by popularity, its top 100 like top.
        public const int ShelfSize = 20;
        public const int TopVotes = 300;
        // The most popular titles of a profile's liked genres that "For you" ranks by shared genres.
        public const int TasteCandidates = 500;
        // From this rank on a stored row is a genre of its own type; below it one the profile likes over all types.
        public const int TypeGenreRank = 3;
        public const int NewWithinDays = 60;
        public const int UpcomingWithinDays = 180;
        public const int SuggestionsPerType = 6;

        // On the full tier a catalog read whole once answers Discover itself; only its full sync reads a catalog whole, and that runs only for a catalog with a full list.
        public static async Task<IReadOnlySet<string>> ReadWholeExternalWorkCatalogsAsync(this LogicContext ctx, CancellationToken ct)
        {
            if (await ctx.ReadCachingTierAsync(ct) != CachingTier.Full) return new HashSet<string>(StringComparer.Ordinal);

            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    sync."Namespace"
                FROM
                    "ExternalWorkSyncs" AS sync
                WHERE
                    sync."CompletedAt" IS NOT NULL;
                """;
            return (await ctx.ReadSql.ReadListAsync<ExternalWorkNamespaceData>(sql, ct)).Select(row => row.Namespace).ToHashSet(StringComparer.Ordinal);
        }

        // Every shelf in one statement, each in its own order; the Shelf number keeps them apart.
        // The genres of "work", or of its catalog entry when it has none itself.
        internal const string CatalogGenres =
            """
            -- A Work without genres takes those of the catalog entry of the same title, type and year, when the data has them; otherwise it adds none.
            LEFT JOIN LATERAL (
                SELECT
                    entry."GenreIds"
                FROM
                    "Works" AS entry
                WHERE
                    cardinality(work."GenreIds") = 0
                    AND entry."CanonicalTitle" = work."CanonicalTitle"
                    AND entry."CatalogNamespace" IS NOT NULL
                    AND entry."MediaTypeId" = work."MediaTypeId"
                    AND entry."ReleaseYear" IS NOT DISTINCT FROM work."ReleaseYear"
                    AND cardinality(entry."GenreIds") > 0
                ORDER BY
                    entry."Popularity" DESC NULLS LAST,
                    entry."Id"
                LIMIT 1
            ) AS catalog ON TRUE
            """;

        // The genres a profile likes in the given types: each Work it finished counts three, one it began two, one on its watchlist one; the most first.
        public static async Task<IReadOnlyList<Genre>> ReadTasteGenresAsync(this LogicContext ctx, ExternalWorkTasteData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                WITH liked AS (
                    SELECT
                        progress."WorkId",
                        max(CASE WHEN progress."IsCompleted" THEN 3 ELSE 2 END) AS "Weight"
                    FROM
                        "MediaProgress" AS progress
                    WHERE
                        progress."ProfileId" = @ProfileId
                    GROUP BY
                        progress."WorkId"
                    UNION ALL
                    SELECT
                        kept."WorkId",
                        1
                    FROM
                        "WatchlistEntries" AS kept
                    WHERE
                        kept."ProfileId" = @ProfileId
                )
                SELECT
                    genre AS "Genre"
                FROM
                    liked
                    JOIN "Works" AS work ON work."Id" = liked."WorkId"
                    {{CatalogGenres}}
                    CROSS JOIN LATERAL unnest(CASE WHEN cardinality(work."GenreIds") > 0 THEN work."GenreIds" ELSE catalog."GenreIds" END) AS genre
                WHERE
                    EXISTS (SELECT FROM unnest(@MediaTypeIds::smallint[], @MediaSubtypeIds::smallint[]) AS kind (type, subtype)
                        WHERE (kind.type = 0 OR work."MediaTypeId" = kind.type) AND coalesce(work."MediaSubtypeId", 0) = kind.subtype)
                GROUP BY
                    genre
                ORDER BY
                    sum(liked."Weight") DESC,
                    genre
                LIMIT @Limit;
                """;
            sql.Parameters.Add(data);
            return [.. (await ctx.ReadSql.ReadListAsync<ExternalWorkTasteGenreData>(sql, ct)).Select(row => row.Genre)];
        }

        // The genres most of the listed titles of each type have (its kept lists and what is trending in its catalog), the most common first: bounded by the lists.
        public static async Task<IReadOnlyList<ExternalWorkScopeGenreData>> ReadCommonGenresAsync(this LogicContext ctx, IReadOnlyList<DiscoverScopeV1> scopes, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    scope."Slug" AS "ScopeSlug",
                    genre AS "Genre"
                FROM
                    jsonb_to_recordset(@Scopes::jsonb) AS scope ("Slug" text, "Feed" text, "Catalog" text, "Type" smallint, "Subtype" smallint)
                    CROSS JOIN LATERAL (
                        SELECT item."WorkId"
                        FROM "ExternalWorkFeeds" AS feed
                            JOIN "ExternalWorkFeedItems" AS item ON item."FeedId" = feed."Id"
                        WHERE feed."Namespace" = scope."Feed" AND feed."MediaTypeId" = scope."Type" AND coalesce(feed."MediaSubtypeId", 0) = scope."Subtype" AND feed."SourceValue" IS NULL
                        UNION
                        SELECT trending."Id"
                        FROM "Works" AS trending
                        WHERE trending."CatalogNamespace" = scope."Catalog" AND trending."MediaTypeId" = scope."Type" AND coalesce(trending."MediaSubtypeId", 0) = scope."Subtype"
                            AND trending."TrendingRank" IS NOT NULL
                    ) AS listed
                    JOIN "Works" AS work ON work."Id" = listed."WorkId" AND NOT work."IsAdult"
                    CROSS JOIN LATERAL unnest(work."GenreIds") AS genre
                GROUP BY
                    scope."Slug",
                    genre
                ORDER BY
                    count(*) DESC,
                    genre;
                """;
            sql.Parameters.Add(new ExternalWorkScopesData(scopes));
            return await ctx.ReadSql.ReadListAsync<ExternalWorkScopeGenreData>(sql, ct);
        }

        // The profiles whose "For you" is missing, or older than three hours with a new watch or watchlist entry, or older than a day; the oldest first.
        public static async Task<IReadOnlyList<ProfileParameters>> ReadTasteDueProfilesAsync(this LogicContext ctx, int limit, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    profile."Id" AS "ProfileId"
                FROM
                    "Profiles" AS profile
                    LEFT JOIN "ProfileTasteRuns" AS run ON run."ProfileId" = profile."Id"
                WHERE
                    run."ProfileId" IS NULL
                    OR run."ComputedAt" < statement_timestamp() - interval '24 hours'
                    OR run."ComputedAt" < statement_timestamp() - interval '3 hours' AND (
                        EXISTS (SELECT FROM "MediaProgress" AS seen WHERE seen."ProfileId" = profile."Id" AND seen."UpdatedAt" > run."ComputedAt")
                        OR EXISTS (SELECT FROM "WatchlistEntries" AS kept WHERE kept."ProfileId" = profile."Id" AND kept."CreatedAt" > run."ComputedAt"))
                ORDER BY
                    run."ComputedAt" NULLS FIRST,
                    profile."Id"
                LIMIT @Limit;
                """;
            sql.Parameters.Add(new ExternalWorkLimitData(limit));
            return await ctx.ReadSql.ReadListAsync<ProfileParameters>(sql, ct);
        }

        // Replaces a profile's stored "For you" with the rows just computed.
        public static async Task StoreTasteAsync(this LogicContext ctx, ExternalWorkTasteStoreData data, CancellationToken ct)
        {
            var remove = new SqlStatement();
            remove.Statement = """DELETE FROM "ProfileTasteShelves" WHERE "ProfileId" = @ProfileId;""";
            remove.Parameters.Add(new ProfileParameters(data.ProfileId));
            await ctx.ExecuteAsyncForAffectedRows(remove, ct);

            var shelves = new SqlStatement();
            shelves.Statement =
                """
                INSERT INTO "ProfileTasteShelves" ("ProfileId", "ScopeSlug", "GenreRank", "GenreId")
                SELECT @ProfileId, shelf."Scope", shelf."Rank", shelf."Genre"
                FROM jsonb_to_recordset(@Shelves::jsonb) AS shelf ("Scope" text, "Rank" smallint, "Genre" smallint);
                """;
            shelves.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(shelves, ct);

            var titles = new SqlStatement();
            titles.Statement =
                """
                INSERT INTO "ProfileTasteTitles" ("ProfileId", "ScopeSlug", "GenreRank", "Place", "WorkId")
                SELECT @ProfileId, title."Scope", title."Rank", title."Place", title."WorkId"
                FROM jsonb_to_recordset(@Titles::jsonb) AS title ("Scope" text, "Rank" smallint, "Place" smallint, "WorkId" bigint);
                """;
            titles.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(titles, ct);

            var run = new SqlStatement();
            run.Statement =
                """
                INSERT INTO "ProfileTasteRuns" ("ProfileId", "ComputedAt") VALUES (@ProfileId, statement_timestamp())
                ON CONFLICT ("ProfileId") DO UPDATE SET "ComputedAt" = excluded."ComputedAt";
                """;
            run.Parameters.Add(new ProfileParameters(data.ProfileId));
            await ctx.ExecuteAsyncForAffectedRows(run, ct);
        }

        // The shelves stored for a profile; none before the job has run.
        public static async Task<IReadOnlyList<ExternalWorkTasteShelfData>> ReadStoredTasteShelvesAsync(this LogicContext ctx, long profileId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    shelf."ScopeSlug",
                    shelf."GenreRank"::integer AS "GenreRank",
                    shelf."GenreId"::integer AS "GenreId"
                FROM
                    "ProfileTasteShelves" AS shelf
                WHERE
                    shelf."ProfileId" = @ProfileId
                ORDER BY
                    shelf."GenreRank",
                    shelf."ScopeSlug";
                """;
            sql.Parameters.Add(new ProfileParameters(profileId));
            return await ctx.ReadSql.ReadListAsync<ExternalWorkTasteShelfData>(sql, ct);
        }

        public static async Task<IReadOnlyList<ExternalWorkShelfItemData>> ReadExternalWorkShelvesAsync(this LogicContext ctx, ExternalWorkShelfQueryData data, CancellationToken ct) =>
            data.ShelfList.Count == 0 ? [] : await ctx.ReadSql.ReadListAsync<ExternalWorkShelfItemData>(ShelfStatement(data), ct);

        // One SELECT per shelf, each with its own constants (ExternalWorkShelfSql), joined in one round trip. Read as one set of rows instead,
        // the planner does not know a shelf's values, takes the wrong index and reads the whole catalog.
        public static SqlStatement ShelfStatement(ExternalWorkShelfQueryData data)
        {
            var shelves = new ExternalWorkShelfSql(data.ShelfList);
            var branches = string.Join("\nUNION ALL\n", Enumerable.Range(0, shelves.Count)
                .Select(index => ShelfBranch.Replace(ShelfRow, ExternalWorkShelfSql.Row(index), StringComparison.Ordinal)));
            var sql = new SqlStatement { DisableJit = true };
            sql.Statement =
                $"""
                SELECT
                    "Shelf",
                    "Namespace",
                    "Value",
                    "Title",
                    "ReleaseYear",
                    "Overview",
                    "Creator",
                    "ImageUrl",
                    "BackdropUrl",
                    "Rating",
                    "WorkId",
                    "MediaStateTypeId",
                    "PlexUrl",
                    "CatalogFormatId"
                FROM (
                {branches}
                ) AS shelves
                ORDER BY
                    "Shelf",
                    "Place";
                """;
            sql.Parameters.Add(data);
            sql.Parameters.Add(shelves);
            sql.Parameters.Add(new ExternalWorkRankingData(ShelfSize, TasteCandidates, TopVotes, data.Today.AddDays(-NewWithinDays), data.Today.AddDays(UpcomingWithinDays), DiscoverScopes.Season(data.Today, 0),
                DiscoverScopes.Season(data.Today, 1)));
            return sql;
        }

        private const string ShelfRow = "/*shelf*/";

        // A shelf without a type (0) reads every type of its subtype, as anime's filter does with films and series.
        // Feed numbers as DiscoverFeedType: 1 trending, 2 top, 3 new, 4 upcoming, 5 this season, 6 next season, 7 popular, 8 manhwa, 9 top 100;
        // only the shelf's own list is read, in the order of its index. A chosen order (DiscoverSort) narrows the same way and sorts what it finds;
        // trending then reads the whole catalog, trending titles first.
        private static readonly string ShelfBranch =
            $$"""
                SELECT
                    shelf."Shelf",
                    work."CatalogNamespace" AS "Namespace",
                    identity."Value",
                    work."CanonicalTitle" AS "Title",
                    work."ReleaseYear"::integer AS "ReleaseYear",
                    work."Overview",
                    work."Creator",
                    coalesce(known."StoredImageUrl", work."ImageUrl") AS "ImageUrl",
                    work."BackdropUrl",
                    work."Rating",
                    work."Id" AS "WorkId",
                    known."MediaStateTypeId",
                    known."PlexUrl",
                    work."CatalogFormatId",
                    picked."Place"
                FROM
                    /*shelf*/ AS shelf
                    CROSS JOIN LATERAL unnest(CASE
                        -- A profile's stored "For you" shelf: an indexed read of what the job computed, minus what the profile has watched or kept since.
                        WHEN shelf."Stored" IS TRUE THEN ARRAY(
                            SELECT title."WorkId" FROM "ProfileTasteTitles" AS title
                            WHERE title."ProfileId" = @ProfileId AND title."ScopeSlug" = shelf."TasteScope" AND title."GenreRank" = shelf."TasteRank"
                                AND NOT EXISTS (SELECT FROM "MediaProgress" AS seen WHERE seen."ProfileId" = @ProfileId AND seen."WorkId" = title."WorkId")
                                AND NOT EXISTS (SELECT FROM "WatchlistEntries" AS kept WHERE kept."ProfileId" = @ProfileId AND kept."WorkId" = title."WorkId")
                            ORDER BY title."Place"
                            LIMIT @Limit OFFSET @Offset)
                        -- Without the whole catalog: the titles of Jularr's own Discover lists, the liked genres first, in the lists' order; a list holds at most 500 titles.
                        WHEN shelf."FromFeeds" IS TRUE THEN ARRAY(
                            SELECT work."Id" FROM (
                                SELECT item."WorkId", min(item."Position") AS "Position"
                                FROM "ExternalWorkFeeds" AS feed
                                    JOIN "ExternalWorkFeedItems" AS item ON item."FeedId" = feed."Id"
                                WHERE feed."Namespace" = shelf."Namespace" AND feed."SourceValue" IS NULL
                                    AND (shelf."MediaTypeId" = 0 OR feed."MediaTypeId" = shelf."MediaTypeId") AND coalesce(feed."MediaSubtypeId", 0) = shelf."MediaSubtypeId"
                                GROUP BY item."WorkId"
                            ) AS listed
                                JOIN "Works" AS work ON work."Id" = listed."WorkId"
                            WHERE (shelf."Adult" IS TRUE OR NOT work."IsAdult") AND work."ImageUrl" IS NOT NULL
                                AND (shelf."Genres" IS NULL OR work."GenreIds" @> shelf."Genres")
                                AND (shelf."Sharing" IS NOT TRUE OR work."GenreIds" && shelf."AnyGenres")
                                AND (shelf."Unseen" IS NOT TRUE OR NOT EXISTS (SELECT FROM "MediaProgress" AS seen WHERE seen."ProfileId" = @ProfileId AND seen."WorkId" = work."Id")
                                    AND NOT EXISTS (SELECT FROM "WatchlistEntries" AS kept WHERE kept."ProfileId" = @ProfileId AND kept."WorkId" = work."Id"))
                            ORDER BY
                                CASE WHEN shelf."AnyGenres" IS NOT NULL THEN cardinality(ARRAY(SELECT unnest(work."GenreIds") INTERSECT SELECT unnest(shelf."AnyGenres"))) END DESC NULLS LAST,
                                listed."Position",
                                work."Id"
                            LIMIT @Limit OFFSET @Offset)
                        -- The most popular titles of one type, however they are narrowed: read in the order of the index until the page is full. Sorting what
                        -- the filters leave reads the whole catalog, over ten seconds with a million films.
                        WHEN shelf."Sort" = 2 AND shelf."Feed" = 0 AND shelf."MediaTypeId" <> 0 AND shelf."AnyGenres" IS NULL AND shelf."Unseen" IS NOT TRUE
                            AND shelf."GermanDub" IS NOT TRUE THEN ARRAY(
                            SELECT work."Id" FROM "Works" AS work
                            WHERE work."CatalogNamespace" = shelf."Namespace" AND work."MediaTypeId" = shelf."MediaTypeId" AND coalesce(work."MediaSubtypeId", 0) = shelf."MediaSubtypeId"
                                AND (shelf."Adult" IS TRUE OR NOT work."IsAdult") AND work."ImageUrl" IS NOT NULL
                                AND (shelf."Genres" IS NULL OR work."GenreIds" @> shelf."Genres")
                                AND (shelf."ExcludedGenres" IS NULL OR NOT work."GenreIds" && shelf."ExcludedGenres")
                                AND (shelf."MinimumRating" IS NULL OR work."Rating" >= shelf."MinimumRating")
                                AND (shelf."Tags" IS NULL OR work."TagIds" @> shelf."Tags")
                                AND (shelf."Sites" IS NULL OR work."SiteIds" && shelf."Sites")
                                AND (shelf."Formats" IS NULL OR work."CatalogFormatId" = ANY(shelf."Formats"))
                                AND (shelf."Statuses" IS NULL OR work."ReleaseStatusId" = ANY(shelf."Statuses"))
                                AND (shelf."Sources" IS NULL OR work."CatalogSourceId" = ANY(shelf."Sources"))
                                AND (shelf."Country" IS NULL OR work."CountryOfOrigin" = shelf."Country")
                                AND (shelf."Season" IS NULL OR work."Season" = shelf."Season")
                                AND (shelf."YearFrom" IS NULL OR CASE WHEN shelf."Season" IS NULL THEN work."ReleaseYear" ELSE work."SeasonYear" END >= shelf."YearFrom")
                                AND (shelf."YearTo" IS NULL OR CASE WHEN shelf."Season" IS NULL THEN work."ReleaseYear" ELSE work."SeasonYear" END <= shelf."YearTo")
                                AND (shelf."EpisodesFrom" IS NULL OR work."Episodes" >= shelf."EpisodesFrom") AND (shelf."EpisodesTo" IS NULL OR work."Episodes" <= shelf."EpisodesTo")
                                AND (shelf."ChaptersFrom" IS NULL OR work."Chapters" >= shelf."ChaptersFrom") AND (shelf."ChaptersTo" IS NULL OR work."Chapters" <= shelf."ChaptersTo")
                                AND (shelf."VolumesFrom" IS NULL OR work."Volumes" >= shelf."VolumesFrom") AND (shelf."VolumesTo" IS NULL OR work."Volumes" <= shelf."VolumesTo")
                                AND (shelf."DurationFrom" IS NULL OR work."DurationMinutes" >= shelf."DurationFrom")
                                AND (shelf."DurationTo" IS NULL OR work."DurationMinutes" <= shelf."DurationTo")
                            ORDER BY work."Popularity" DESC NULLS LAST, work."Id"
                            LIMIT @Limit OFFSET @Offset)
                        WHEN shelf."Sort" > 0 THEN ARRAY(
                            SELECT work."Id" FROM "Works" AS work
                                JOIN "WorkExternalIdentities" AS listed ON listed."WorkId" = work."Id" AND listed."Namespace" = work."CatalogNamespace"
                            WHERE work."CatalogNamespace" = shelf."Namespace" AND (shelf."MediaTypeId" = 0 OR work."MediaTypeId" = shelf."MediaTypeId")
                                AND coalesce(work."MediaSubtypeId", 0) = shelf."MediaSubtypeId"
                                AND (shelf."Adult" IS TRUE OR NOT work."IsAdult") AND work."ImageUrl" IS NOT NULL
                                -- Discover's filters: genres and tags all, the lists any one; a season counts its own year.
                                AND (shelf."Genres" IS NULL OR work."GenreIds" @> shelf."Genres")
                                AND (shelf."ExcludedGenres" IS NULL OR NOT work."GenreIds" && shelf."ExcludedGenres")
                                AND (shelf."MinimumRating" IS NULL OR work."Rating" >= shelf."MinimumRating")
                                -- A profile's own shelf: any of its genres, and nothing it has seen or kept.
                                AND (shelf."AnyGenres" IS NULL OR work."GenreIds" && shelf."AnyGenres"
                                    -- Only the most popular titles of the liked genres are ranked by shared genres, so the sort never reads a catalog of a million films.
                                    AND work."Id" = ANY(ARRAY(
                                        SELECT near."Id" FROM "Works" AS near
                                        WHERE near."CatalogNamespace" = shelf."Namespace" AND (shelf."MediaTypeId" = 0 OR near."MediaTypeId" = shelf."MediaTypeId")
                                            AND coalesce(near."MediaSubtypeId", 0) = shelf."MediaSubtypeId" AND (shelf."Adult" IS TRUE OR NOT near."IsAdult")
                                            AND near."ImageUrl" IS NOT NULL AND near."GenreIds" && shelf."AnyGenres"
                                        ORDER BY near."Popularity" DESC NULLS LAST, near."Id"
                                        LIMIT @Candidates)))
                                AND (shelf."Unseen" IS NOT TRUE OR NOT EXISTS (SELECT FROM "MediaProgress" AS seen WHERE seen."ProfileId" = @ProfileId AND seen."WorkId" = work."Id")
                                    AND NOT EXISTS (SELECT FROM "WatchlistEntries" AS kept WHERE kept."ProfileId" = @ProfileId AND kept."WorkId" = work."Id"))
                                AND (shelf."Tags" IS NULL OR work."TagIds" @> shelf."Tags")
                                AND (shelf."Sites" IS NULL OR work."SiteIds" && shelf."Sites")
                                AND (shelf."Formats" IS NULL OR work."CatalogFormatId" = ANY(shelf."Formats"))
                                AND (shelf."Statuses" IS NULL OR work."ReleaseStatusId" = ANY(shelf."Statuses"))
                                AND (shelf."Sources" IS NULL OR work."CatalogSourceId" = ANY(shelf."Sources"))
                                AND (shelf."Country" IS NULL OR work."CountryOfOrigin" = shelf."Country")
                                AND (shelf."Season" IS NULL OR work."Season" = shelf."Season")
                                AND (shelf."YearFrom" IS NULL OR CASE WHEN shelf."Season" IS NULL THEN work."ReleaseYear" ELSE work."SeasonYear" END >= shelf."YearFrom")
                                AND (shelf."YearTo" IS NULL OR CASE WHEN shelf."Season" IS NULL THEN work."ReleaseYear" ELSE work."SeasonYear" END <= shelf."YearTo")
                                AND (shelf."EpisodesFrom" IS NULL OR work."Episodes" >= shelf."EpisodesFrom") AND (shelf."EpisodesTo" IS NULL OR work."Episodes" <= shelf."EpisodesTo")
                                AND (shelf."ChaptersFrom" IS NULL OR work."Chapters" >= shelf."ChaptersFrom") AND (shelf."ChaptersTo" IS NULL OR work."Chapters" <= shelf."ChaptersTo")
                                AND (shelf."VolumesFrom" IS NULL OR work."Volumes" >= shelf."VolumesFrom") AND (shelf."VolumesTo" IS NULL OR work."Volumes" <= shelf."VolumesTo")
                                AND (shelf."DurationFrom" IS NULL OR work."DurationMinutes" >= shelf."DurationFrom")
                                AND (shelf."DurationTo" IS NULL OR work."DurationMinutes" <= shelf."DurationTo")
                                AND (shelf."GermanDub" IS NOT TRUE OR listed."Namespace" = 'anilist'
                                    AND CASE WHEN listed."Value" ~ '^[0-9]{1,9}$' THEN listed."Value"::integer END IN (SELECT dub."AniListId" FROM "AnimeGermanDubs" AS dub))
                                AND (shelf."Feed" NOT IN (2, 9) OR work."Votes" >= @TopVotes)
                                AND (shelf."Feed" <> 3 OR work."ReleasedOn" BETWEEN @NewSince AND @Today)
                                AND (shelf."Feed" <> 4 OR work."ReleasedOn" > @Today AND work."ReleasedOn" <= @UpcomingUntil)
                                AND (shelf."Feed" <> 5 OR work."SeasonYear" = @SeasonYear AND work."Season" = @Season)
                                AND (shelf."Feed" <> 6 OR work."SeasonYear" = @NextSeasonYear AND work."Season" = @NextSeason)
                                AND (shelf."Feed" <> 8 OR work."CountryOfOrigin" = 'KR')
                            ORDER BY
                                CASE WHEN shelf."AnyGenres" IS NOT NULL THEN cardinality(ARRAY(SELECT unnest(work."GenreIds") INTERSECT SELECT unnest(shelf."AnyGenres"))) END DESC NULLS LAST,
                                CASE WHEN shelf."Sort" = 1 THEN coalesce(work."TrendingRank", 2147483647) END,
                                CASE WHEN shelf."Sort" IN (1, 2) THEN work."Popularity" END DESC NULLS LAST,
                                CASE WHEN shelf."Sort" = 3 THEN work."Rating" END DESC NULLS LAST,
                                CASE WHEN shelf."Sort" = 4 THEN work."Favourites" END DESC NULLS LAST,
                                CASE WHEN shelf."Sort" = 5 AND listed."Value" ~ '^[0-9]{1,9}$' THEN listed."Value"::integer END DESC NULLS LAST,
                                CASE WHEN shelf."Sort" = 6 THEN work."ReleasedOn" END DESC NULLS LAST,
                                CASE WHEN shelf."Sort" = 7 THEN lower(work."CanonicalTitle") END,
                                work."Id"
                            LIMIT @Limit OFFSET @Offset)
                        WHEN shelf."Feed" = 1 THEN ARRAY(
                            SELECT work."Id" FROM "Works" AS work
                            WHERE work."CatalogNamespace" = shelf."Namespace" AND work."MediaTypeId" = shelf."MediaTypeId" AND coalesce(work."MediaSubtypeId", 0) = shelf."MediaSubtypeId"
                                AND NOT work."IsAdult" AND work."ImageUrl" IS NOT NULL AND work."TrendingRank" IS NOT NULL
                            ORDER BY work."TrendingRank", work."Id"
                            LIMIT @Limit OFFSET @Offset)
                        WHEN shelf."Feed" IN (2, 9) THEN ARRAY(
                            SELECT work."Id" FROM "Works" AS work
                            WHERE work."CatalogNamespace" = shelf."Namespace" AND work."MediaTypeId" = shelf."MediaTypeId" AND coalesce(work."MediaSubtypeId", 0) = shelf."MediaSubtypeId"
                                AND NOT work."IsAdult" AND work."ImageUrl" IS NOT NULL
                                -- The number is written out: only then can the planner use the partial index "IX_Works_CatalogTop" (also with a generic plan).
                                AND work."Votes" >= {{TopVotes}}
                            ORDER BY work."Rating" DESC NULLS LAST, work."Votes" DESC, work."Id"
                            LIMIT @Limit OFFSET @Offset)
                        WHEN shelf."Feed" = 3 THEN ARRAY(
                            SELECT work."Id" FROM "Works" AS work
                            WHERE work."CatalogNamespace" = shelf."Namespace" AND work."MediaTypeId" = shelf."MediaTypeId" AND coalesce(work."MediaSubtypeId", 0) = shelf."MediaSubtypeId"
                                AND NOT work."IsAdult" AND work."ImageUrl" IS NOT NULL AND work."ReleasedOn" BETWEEN @NewSince AND @Today
                            ORDER BY work."Popularity" DESC NULLS LAST, work."Id"
                            LIMIT @Limit OFFSET @Offset)
                        WHEN shelf."Feed" = 4 THEN ARRAY(
                            SELECT work."Id" FROM "Works" AS work
                            WHERE work."CatalogNamespace" = shelf."Namespace" AND work."MediaTypeId" = shelf."MediaTypeId" AND coalesce(work."MediaSubtypeId", 0) = shelf."MediaSubtypeId"
                                AND NOT work."IsAdult" AND work."ImageUrl" IS NOT NULL AND work."ReleasedOn" > @Today AND work."ReleasedOn" <= @UpcomingUntil
                            ORDER BY work."Popularity" DESC NULLS LAST, work."Id"
                            LIMIT @Limit OFFSET @Offset)
                        WHEN shelf."Feed" IN (5, 6) THEN ARRAY(
                            SELECT work."Id" FROM "Works" AS work
                            WHERE work."CatalogNamespace" = shelf."Namespace" AND work."MediaTypeId" = shelf."MediaTypeId" AND coalesce(work."MediaSubtypeId", 0) = shelf."MediaSubtypeId"
                                AND NOT work."IsAdult" AND work."ImageUrl" IS NOT NULL
                                AND work."SeasonYear" = CASE shelf."Feed" WHEN 5 THEN @SeasonYear ELSE @NextSeasonYear END
                                AND work."Season" = CASE shelf."Feed" WHEN 5 THEN @Season ELSE @NextSeason END
                            ORDER BY work."Popularity" DESC NULLS LAST, work."Id"
                            LIMIT @Limit OFFSET @Offset)
                        WHEN shelf."Feed" IN (7, 8) THEN ARRAY(
                            SELECT work."Id" FROM "Works" AS work
                            WHERE work."CatalogNamespace" = shelf."Namespace" AND work."MediaTypeId" = shelf."MediaTypeId" AND coalesce(work."MediaSubtypeId", 0) = shelf."MediaSubtypeId"
                                AND NOT work."IsAdult" AND work."ImageUrl" IS NOT NULL AND (shelf."Feed" = 7 OR work."CountryOfOrigin" = 'KR')
                            ORDER BY work."Popularity" DESC NULLS LAST, work."Id"
                            LIMIT @Limit OFFSET @Offset)
                    END) WITH ORDINALITY AS picked ("Id", "Place")
                    JOIN "Works" AS work ON work."Id" = picked."Id"
                    JOIN "WorkExternalIdentities" AS identity ON identity."WorkId" = work."Id" AND identity."Namespace" = work."CatalogNamespace"
                    LEFT JOIN LATERAL (
                        -- The profile's view of the Work, only when the profile may see it.
                        SELECT
                            visible."WorkId",
                            state."MediaStateTypeId",
                            (
                                SELECT
                                    fact."Value"
                                FROM
                                    "WorkMetadataFacts" AS fact
                                WHERE
                                    fact."WorkId" = visible."WorkId"
                                    AND fact."FactKey" = 'Poster'
                                    AND fact."Value" LIKE '/api/v1/covers/%'
                                ORDER BY
                                    fact."IsManual" DESC
                                LIMIT 1
                            ) AS "StoredImageUrl",
                            (
                                SELECT
                                    'https://app.plex.tv/desktop/#!/server/' || provider."ExternalId" || '/details?key=%2Flibrary%2Fmetadata%2F' || plex."Value"
                                FROM
                                    "WorkExternalIdentities" AS plex
                                    JOIN "Providers" AS provider ON provider."Key" = 'plex' AND provider."IsEnabled" AND provider."ExternalId" IS NOT NULL
                                WHERE
                                    plex."WorkId" = visible."WorkId"
                                    AND plex."Namespace" = 'plex'
                                LIMIT 1
                            ) AS "PlexUrl"
                        FROM
                            (
                                SELECT
                                    scoped."WorkId"
                                FROM
                                    "ProfileWorks" AS scoped
                                WHERE
                                    scoped."ProfileId" = @ProfileId
                                    AND scoped."WorkId" = work."Id"
                                OFFSET 0
                            ) AS visible
                            LEFT JOIN LATERAL (
                                SELECT
                                    scoped."MediaStateTypeId"
                                FROM
                                    "ProfileWorkStates" AS scoped
                                WHERE
                                    scoped."ProfileId" = @ProfileId
                                    AND scoped."WorkId" = visible."WorkId"
                                OFFSET 0
                            ) AS state ON TRUE
                    ) AS known ON TRUE
            """;

        // Typed words as a prefix search: every word has to begin a word of the title.
        public static string? SearchTerms(string query)
        {
            var words = Regex.Matches(query.ToLowerInvariant(), @"[\p{L}\p{N}]+").Select(match => match.Value).Take(8).ToArray();
            return words.Length == 0 ? null : string.Join(" & ", words.Select(word => word + ":*"));
        }

        // A title that begins with the typed text ranks higher; LIKE's own characters count literally.
        public static string TitlePrefix(string query) =>
            query.Trim().ToLowerInvariant().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";

        // Suggestions while typing, grouped by type: each type ranks its titles by how well the title matches (the typed title, then one that begins with it,
        // then any other), then titles in the library, trending and the most popular; the type with the best match comes first, a title two catalogs know shows once.
        // Each names its first genre where details gave one.
        public static async Task<IReadOnlyList<ExternalWorkShelfItemData>> SuggestExternalWorksAsync(this LogicContext ctx, ExternalWorkSuggestionQueryData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH candidate AS (
                    SELECT
                        scope."Shelf",
                        work."Id",
                        match."Relevance",
                        row_number() OVER (
                            PARTITION BY scope."Shelf"
                            ORDER BY
                                match."Relevance",
                                EXISTS (SELECT 1 FROM "WorkLibraryRelations" AS library WHERE library."WorkId" = work."Id") DESC,
                                work."TrendingRank" NULLS LAST,
                                work."Popularity" DESC NULLS LAST,
                                work."Id"
                        ) AS "Place"
                    FROM
                        "Works" AS work
                        JOIN jsonb_to_recordset(@Shelves::jsonb) AS scope ("Shelf" integer, "Namespace" text, "MediaTypeId" smallint, "MediaSubtypeId" smallint)
                            ON scope."Namespace" = work."CatalogNamespace" AND scope."MediaTypeId" = work."MediaTypeId" AND scope."MediaSubtypeId" = coalesce(work."MediaSubtypeId", 0)
                        CROSS JOIN LATERAL (
                            SELECT
                                CASE
                                    WHEN lower(work."CanonicalTitle") = @Title THEN 0
                                    WHEN lower(work."CanonicalTitle") LIKE @TitlePrefix THEN 1
                                    ELSE 2
                                END AS "Relevance"
                        ) AS match
                    WHERE
                        work."SearchText" @@ to_tsquery('simple', @SearchTerms)
                        AND NOT work."IsAdult"
                        AND work."ImageUrl" IS NOT NULL
                )
                SELECT
                    found."Shelf",
                    found."Namespace",
                    found."Value",
                    found."Title",
                    found."ReleaseYear",
                    found."Overview",
                    found."Creator",
                    found."ImageUrl",
                    found."BackdropUrl",
                    found."Rating",
                    found."WorkId",
                    found."MediaStateTypeId",
                    found."PlexUrl",
                    found."Genre",
                    found."CatalogFormatId"
                FROM
                    (
                        -- A title two catalogs know as one film (its IMDb id) shows once.
                        SELECT DISTINCT ON (coalesce(imdb."Value", work."Id"::text))
                            candidate."Shelf",
                            candidate."Place",
                            candidate."Relevance",
                            known."IsInLibrary",
                            work."CatalogNamespace" AS "Namespace",
                            identity."Value",
                            work."CanonicalTitle" AS "Title",
                            work."ReleaseYear"::integer AS "ReleaseYear",
                            work."Overview",
                            work."Creator",
                            coalesce(known."StoredImageUrl", work."ImageUrl") AS "ImageUrl",
                            work."BackdropUrl",
                            work."Rating",
                            work."Id" AS "WorkId",
                            known."MediaStateTypeId",
                            known."PlexUrl",
                            (
                                SELECT
                                    nullif(btrim(split_part(fact."Value", ',', 1)), '')
                                FROM
                                    "WorkMetadataFacts" AS fact
                                WHERE
                                    fact."WorkId" = work."Id"
                                    AND fact."FactKey" = 'Genres'
                                ORDER BY
                                    fact."IsManual" DESC
                                LIMIT 1
                            ) AS "Genre",
                            work."CatalogFormatId"
                        FROM
                            candidate
                            JOIN "Works" AS work ON work."Id" = candidate."Id"
                            JOIN "WorkExternalIdentities" AS identity ON identity."WorkId" = work."Id" AND identity."Namespace" = work."CatalogNamespace"
                            LEFT JOIN "WorkExternalIdentities" AS imdb ON imdb."WorkId" = work."Id" AND imdb."Namespace" = 'imdb'
                            LEFT JOIN LATERAL (
                                SELECT
                                    visible."WorkId",
                                    state."MediaStateTypeId",
                                    EXISTS (SELECT 1 FROM "WorkLibraryRelations" AS library WHERE library."WorkId" = visible."WorkId") AS "IsInLibrary",
                                    (
                                        SELECT
                                            fact."Value"
                                        FROM
                                            "WorkMetadataFacts" AS fact
                                        WHERE
                                            fact."WorkId" = visible."WorkId"
                                            AND fact."FactKey" = 'Poster'
                                            AND fact."Value" LIKE '/api/v1/covers/%'
                                        ORDER BY
                                            fact."IsManual" DESC
                                        LIMIT 1
                                    ) AS "StoredImageUrl",
                                    (
                                        SELECT
                                            'https://app.plex.tv/desktop/#!/server/' || provider."ExternalId" || '/details?key=%2Flibrary%2Fmetadata%2F' || plex."Value"
                                        FROM
                                            "WorkExternalIdentities" AS plex
                                            JOIN "Providers" AS provider ON provider."Key" = 'plex' AND provider."IsEnabled" AND provider."ExternalId" IS NOT NULL
                                        WHERE
                                            plex."WorkId" = visible."WorkId"
                                            AND plex."Namespace" = 'plex'
                                        LIMIT 1
                                    ) AS "PlexUrl"
                                FROM
                                    "ProfileWorks" AS visible
                                    LEFT JOIN "ProfileWorkStates" AS state ON state."ProfileId" = visible."ProfileId" AND state."WorkId" = visible."WorkId"
                                WHERE
                                    visible."ProfileId" = @ProfileId
                                    AND visible."WorkId" = work."Id"
                            ) AS known ON TRUE
                        WHERE
                            candidate."Place" <= @Limit
                        ORDER BY
                            coalesce(imdb."Value", work."Id"::text),
                            known."IsInLibrary" IS NOT TRUE,
                            candidate."Place"
                    ) AS found
                ORDER BY
                    min(found."Relevance") OVER (PARTITION BY found."Shelf"),
                    found."Shelf",
                    found."Place";
                """;
            sql.Parameters.Add(data);
            return await ctx.ReadSql.ReadListAsync<ExternalWorkShelfItemData>(sql, ct);
        }

        public static async Task<ExternalWorkSyncData?> ReadExternalWorkSyncAsync(this LogicContext ctx, string @namespace, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    sync."Namespace",
                    sync."RequestsPerMinute"::integer AS "RequestsPerMinute",
                    sync."PausesWhileUsed",
                    sync."ListedOn",
                    sync."Cursor",
                    sync."ChangesReadAt"
                FROM
                    "ExternalWorkSyncs" AS sync
                WHERE
                    sync."Namespace" = @Namespace;
                """;
            sql.Parameters.Add(new ExternalWorkSyncProgressData(@namespace, null, null, null));
            return await ctx.ReadSql.ReadOptionalAsync<ExternalWorkSyncData>(sql, ct);
        }

        public static async Task<IReadOnlyList<ExternalWorkSyncWindowData>> ReadExternalWorkSyncWindowsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    slot."Namespace",
                    slot."StartsAt",
                    slot."EndsAt"
                FROM
                    "ExternalWorkSyncWindows" AS slot
                ORDER BY
                    slot."Namespace",
                    slot."StartsAt";
                """;
            return await ctx.ReadSql.ReadListAsync<ExternalWorkSyncWindowData>(sql, ct);
        }

        // The kept catalogs with how many titles they held and still had to read at the worker's last count; before its first count CountedAt is null.
        public static async Task<IReadOnlyList<ExternalWorkSyncSummaryData>> ReadExternalWorkSyncSummariesAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    sync."Namespace",
                    sync."RequestsPerMinute"::integer AS "RequestsPerMinute",
                    sync."PausesWhileUsed",
                    sync."ListedOn",
                    coalesce(total."Entries", 0) AS "Entries",
                    coalesce(total."Pending", 0) AS "Pending",
                    total."CountedAt",
                    sync."Version"
                FROM
                    "ExternalWorkSyncs" AS sync
                    LEFT JOIN "CatalogNamespaceTotals" AS total ON total."Namespace" = sync."Namespace"
                ORDER BY
                    sync."Namespace";
                """;
            return await ctx.ReadSql.ReadListAsync<ExternalWorkSyncSummaryData>(sql, ct);
        }

        // The catalog figures are counted again when the last count is five minutes old or there was none yet.
        public static async Task<bool> AreCatalogTotalsDueAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT NOT EXISTS (
                    SELECT 1 FROM "CatalogNamespaceTotals" AS total WHERE total."CountedAt" > now() - interval '5 minutes'
                );
                """;
            return (bool)(await ctx.ReadSql.ExecuteScalarAsync(sql, ct))!;
        }

        // Counts every catalog in one pass over the Works: its titles, those still to read and those without a tie to the library. A catalog with sync settings
        // or an earlier count keeps its row, with zeros once it holds nothing. Counts wait for each other, so two never write the rows at once.
        public static async Task<int> RefreshCatalogTotalsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = "SELECT pg_advisory_xact_lock(hashtextextended('catalog-totals', 0));";
            await ctx.Sql.ExecuteScalarAsync(sql, ct);

            sql = new SqlStatement();
            sql.Statement =
                """
                WITH library AS MATERIALIZED (
                    SELECT DISTINCT
                        tie."WorkId"
                    FROM
                        "WorkLibraryRelations" AS tie
                ), counted AS (
                    SELECT
                        work."CatalogNamespace" AS "Namespace",
                        count(*) AS "Entries",
                        count(*) FILTER (WHERE work."FetchedAt" IS NULL) AS "Pending",
                        count(*) FILTER (WHERE library."WorkId" IS NULL) AS "CatalogOnly"
                    FROM
                        "Works" AS work
                        LEFT JOIN library ON library."WorkId" = work."Id"
                    WHERE
                        work."CatalogNamespace" IS NOT NULL
                    GROUP BY
                        work."CatalogNamespace"
                ), catalog AS (
                    SELECT sync."Namespace" FROM "ExternalWorkSyncs" AS sync
                    UNION
                    SELECT total."Namespace" FROM "CatalogNamespaceTotals" AS total
                    UNION
                    SELECT counted."Namespace" FROM counted
                )
                INSERT INTO "CatalogNamespaceTotals" ("Namespace", "Entries", "Pending", "CatalogOnly", "CountedAt")
                SELECT
                    catalog."Namespace",
                    coalesce(counted."Entries", 0),
                    coalesce(counted."Pending", 0),
                    coalesce(counted."CatalogOnly", 0),
                    now()
                FROM
                    catalog
                    LEFT JOIN counted ON counted."Namespace" = catalog."Namespace"
                ORDER BY
                    catalog."Namespace"
                ON CONFLICT ("Namespace") DO UPDATE
                SET
                    "Entries" = EXCLUDED."Entries",
                    "Pending" = EXCLUDED."Pending",
                    "CatalogOnly" = EXCLUDED."CatalogOnly",
                    "CountedAt" = EXCLUDED."CountedAt";
                """;
            return await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Progress of a pass; it leaves the Owner's choices and their version alone.
        public static async Task<int> SaveExternalWorkSyncAsync(this LogicContext ctx, ExternalWorkSyncProgressData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "ExternalWorkSyncs" AS sync
                SET
                    "ListedOn" = @ListedOn,
                    "Cursor" = @Cursor,
                    "ChangesReadAt" = @ChangesReadAt,
                    "UpdatedAt" = now()
                WHERE
                    sync."Namespace" = @Namespace;
                """;
            sql.Parameters.Add(data);
            return await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The first time a catalog was read whole; later passes keep the date.
        public static async Task<int> CompleteExternalWorkSyncAsync(this LogicContext ctx, string @namespace, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "ExternalWorkSyncs" AS sync
                SET
                    "CompletedAt" = now(),
                    "UpdatedAt" = now()
                WHERE
                    sync."Namespace" = @Namespace
                    AND sync."CompletedAt" IS NULL;
                """;
            sql.Parameters.Add(new ExternalWorkSyncProgressData(@namespace, null, null, null));
            var changed = await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            // Build planner statistics once, before this transaction exposes a newly completed catalog.
            if (changed > 0) await ctx.ExecuteAsyncForAffectedRows(new SqlStatement { Statement = "ANALYZE \"Works\"" }, ct);
            return changed;
        }

        // The Owner's choices replace the old ones and their windows, if nobody changed them in between.
        public static async Task UpdateExternalWorkSyncSettingsAsync(this LogicContext ctx, ExternalWorkSyncSettingsData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "ExternalWorkSyncs" AS sync
                SET
                    "RequestsPerMinute" = @RequestsPerMinute,
                    "PausesWhileUsed" = @PausesWhileUsed,
                    "Version" = sync."Version" + 1,
                    "UpdatedAt" = now()
                WHERE
                    sync."Namespace" = @Namespace
                    AND sync."Version" = @Version;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new DataValidationException(nameof(data.Version), "invalid_transition");
            }

            sql = new SqlStatement();
            sql.Statement =
                """
                WITH removed AS (
                    DELETE FROM
                        "ExternalWorkSyncWindows" AS slot
                    WHERE
                        slot."Namespace" = @Namespace
                )
                INSERT INTO
                    "ExternalWorkSyncWindows" ("Namespace", "StartsAt", "EndsAt")
                SELECT
                    @Namespace,
                    slot."StartsAt",
                    slot."EndsAt"
                FROM
                    jsonb_to_recordset(@Windows::jsonb) AS slot ("StartsAt" time(0), "EndsAt" time(0));
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // A provider's id list adds the titles not yet known as minimal Works; known ones only take its popularity, their titles stay.
        // A Work another catalog keeps is left as it is.
        public static async Task<int> ListExternalWorksAsync(this LogicContext ctx, ExternalWorkEntriesData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = "SELECT pg_advisory_xact_lock(hashtextextended('catalog-works:' || @Namespace, 0));";
            sql.Parameters.Add(data);
            await ctx.Sql.ExecuteScalarAsync(sql, ct);

            sql = new SqlStatement();
            sql.Statement =
                """
                WITH entry AS (
                    SELECT DISTINCT ON (entry."Value")
                        entry."Value",
                        left(entry."Title", 500) AS "Title",
                        greatest(entry."Popularity", 0) AS "Popularity"
                    FROM
                        jsonb_to_recordset(@Entries::jsonb) AS entry ("Value" text, "Title" text, "Popularity" real)
                    WHERE
                        length(btrim(entry."Title")) > 0
                    ORDER BY
                        entry."Value"
                ), known AS (
                    SELECT
                        entry."Value",
                        entry."Popularity",
                        identity."WorkId"
                    FROM
                        entry
                        JOIN "WorkExternalIdentities" AS identity ON identity."Namespace" = @Namespace AND identity."Value" = entry."Value"
                ), updated AS (
                    UPDATE
                        "Works" AS work
                    SET
                        "Popularity" = known."Popularity",
                        "CatalogNamespace" = @Namespace
                    FROM
                        known
                    WHERE
                        work."Id" = known."WorkId"
                        AND (work."CatalogNamespace" IS NULL OR work."CatalogNamespace" = @Namespace)
                        AND (work."CatalogNamespace" IS NULL OR work."Popularity" IS DISTINCT FROM known."Popularity")
                    RETURNING
                        work."Id"
                ), fresh AS (
                    SELECT
                        entry."Value",
                        entry."Title",
                        entry."Popularity",
                        nextval(pg_get_serial_sequence('"Works"', 'Id')) AS "WorkId"
                    FROM
                        entry
                    WHERE
                        NOT EXISTS (SELECT 1 FROM known WHERE known."Value" = entry."Value")
                ), created AS (
                    INSERT INTO
                        "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "OriginalTitle", "Popularity", "CatalogNamespace")
                    SELECT
                        fresh."WorkId",
                        @MediaTypeId,
                        @MediaSubtypeId::smallint,
                        fresh."Title",
                        fresh."Title",
                        fresh."Popularity",
                        @Namespace
                    FROM
                        fresh
                    RETURNING
                        "Id"
                ), identified AS (
                    INSERT INTO
                        "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                    SELECT
                        fresh."WorkId",
                        @Namespace,
                        fresh."Value"
                    FROM
                        fresh
                )
                SELECT
                    ((SELECT count(*) FROM updated) + (SELECT count(*) FROM created))::integer;
                """;
            sql.Parameters.Add(data);
            return (int)(await ctx.Sql.ExecuteScalarAsync(sql, ct))!;
        }

        // The catalog entries the full sync has not read yet, most popular first.
        public static async Task<IReadOnlyList<string>> ReadUndetailedExternalWorksAsync(this LogicContext ctx, ExternalWorkQueueData queue, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    identity."Value"
                FROM
                    "Works" AS work
                    JOIN "WorkExternalIdentities" AS identity ON identity."WorkId" = work."Id" AND identity."Namespace" = work."CatalogNamespace"
                WHERE
                    work."CatalogNamespace" = @Namespace
                    AND work."FetchedAt" IS NULL
                ORDER BY
                    work."Popularity" DESC NULLS LAST,
                    work."Id"
                LIMIT @Limit;
                """;
            sql.Parameters.Add(queue);
            return [.. (await ctx.ReadSql.ReadListAsync<ExternalWorkValueData>(sql, ct)).Select(row => row.Value)];
        }

        // Entries just read replace what the catalog knew. An entry the provider no longer has takes its Work along while that Work is only a catalog title;
        // a Work with details, a tie to the library, a file record or a relation pointing at it stays and is not read again.
        public static async Task<int> DetailExternalWorksAsync(this LogicContext ctx, ExternalWorkEntriesData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "Works" AS work
                USING
                    "WorkExternalIdentities" AS identity
                WHERE
                    identity."Namespace" = @Namespace
                    AND identity."Value" = ANY(@Gone)
                    AND work."Id" = identity."WorkId"
                    AND work."CatalogNamespace" = @Namespace
                    AND work."DetailedAt" IS NULL
                    AND NOT EXISTS (SELECT 1 FROM "WorkLibraryRelations" AS library WHERE library."WorkId" = work."Id")
                    AND NOT EXISTS (SELECT 1 FROM "MediaAssets" AS asset WHERE asset."WorkId" = work."Id")
                    AND NOT EXISTS (SELECT 1 FROM "WorkRelations" AS relation WHERE relation."RelatedWorkId" = work."Id");
                """;
            sql.Parameters.Add(data);
            var changed = await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Works" AS work
                SET
                    "FetchedAt" = now()
                FROM
                    "WorkExternalIdentities" AS identity
                WHERE
                    identity."Namespace" = @Namespace
                    AND identity."Value" = ANY(@Gone)
                    AND work."Id" = identity."WorkId"
                    AND work."CatalogNamespace" = @Namespace;
                """;
            sql.Parameters.Add(data);
            changed += await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // Title, year and date belong to the details once a Work has them, and to the library's Work; the catalog fields and filter facts are the catalog's.
            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Works" AS work
                SET
                    "CatalogNamespace" = @Namespace,
                    "CanonicalTitle" = CASE WHEN work."DetailedAt" IS NULL AND NOT library."IsInLibrary" THEN left(entry."Title", 500) ELSE work."CanonicalTitle" END,
                    "ReleasedOn" = CASE WHEN work."DetailedAt" IS NULL AND NOT library."IsInLibrary" THEN entry."ReleasedOn" ELSE work."ReleasedOn" END,
                    "ReleaseYear" = CASE
                        WHEN work."DetailedAt" IS NOT NULL OR library."IsInLibrary" THEN work."ReleaseYear"
                        WHEN extract(year FROM entry."ReleasedOn") BETWEEN 1800 AND 2200 THEN extract(year FROM entry."ReleasedOn")::smallint
                    END,
                    "OriginalTitle" = left(entry."OriginalTitle", 500),
                    "Overview" = left(entry."Overview", 4000),
                    "ImageUrl" = CASE WHEN entry."ImageUrl" ~ '^https://' AND length(entry."ImageUrl") <= 500 THEN entry."ImageUrl" END,
                    "BackdropUrl" = CASE WHEN entry."BackdropUrl" ~ '^https://' AND length(entry."BackdropUrl") <= 500 THEN entry."BackdropUrl" END,
                    "Popularity" = coalesce(greatest(entry."Popularity", 0), work."Popularity"),
                    "Rating" = CASE WHEN entry."Rating" BETWEEN 0 AND 10 THEN round(entry."Rating"::numeric, 2) END,
                    "Votes" = CASE WHEN entry."Votes" >= 0 THEN entry."Votes" END,
                    "IsAdult" = entry."IsAdult",
                    "CountryOfOrigin" = CASE WHEN entry."CountryOfOrigin" ~ '^[A-Z]{2}$' THEN entry."CountryOfOrigin" END,
                    "Favourites" = CASE WHEN entry."Favourites" >= 0 THEN entry."Favourites" END,
                    "Season" = CASE WHEN entry."Season" BETWEEN 1 AND 4 AND entry."SeasonYear" BETWEEN 1800 AND 2200 THEN entry."Season" END,
                    "SeasonYear" = CASE WHEN entry."Season" BETWEEN 1 AND 4 AND entry."SeasonYear" BETWEEN 1800 AND 2200 THEN entry."SeasonYear" END,
                    "CatalogFormatId" = entry."FormatId",
                    "ReleaseStatusId" = entry."StatusId",
                    "CatalogSourceId" = entry."SourceId",
                    "Episodes" = CASE WHEN entry."Episodes" > 0 THEN entry."Episodes" END,
                    "Chapters" = CASE WHEN entry."Chapters" > 0 THEN entry."Chapters" END,
                    "Volumes" = CASE WHEN entry."Volumes" > 0 THEN entry."Volumes" END,
                    "DurationMinutes" = CASE WHEN entry."DurationMinutes" > 0 THEN entry."DurationMinutes" END,
                    "GenreIds" = coalesce(entry."GenreIds", '{}'),
                    "TagIds" = coalesce(entry."TagIds", '{}'),
                    "SiteIds" = coalesce(entry."SiteIds", '{}'),
                    "FetchedAt" = now()
                FROM
                    jsonb_to_recordset(@Entries::jsonb) AS entry ("Value" text, "Title" text, "OriginalTitle" text, "ReleasedOn" date, "Overview" text, "ImageUrl" text,
                        "BackdropUrl" text, "Popularity" real, "Rating" double precision, "Votes" integer, "ImdbId" text, "IsAdult" boolean, "CountryOfOrigin" text,
                        "Favourites" integer, "Season" smallint, "SeasonYear" smallint, "FormatId" smallint, "StatusId" smallint, "SourceId" smallint, "Episodes" integer,
                        "Chapters" integer, "Volumes" integer, "DurationMinutes" integer, "GenreIds" smallint[], "TagIds" integer[], "SiteIds" integer[])
                    JOIN "WorkExternalIdentities" AS identity ON identity."Namespace" = @Namespace AND identity."Value" = entry."Value"
                    CROSS JOIN LATERAL (
                        SELECT
                            EXISTS (SELECT 1 FROM "WorkLibraryRelations" AS tie WHERE tie."WorkId" = identity."WorkId") AS "IsInLibrary"
                    ) AS library
                WHERE
                    work."Id" = identity."WorkId"
                    AND (work."CatalogNamespace" IS NULL OR work."CatalogNamespace" = @Namespace)
                    AND length(btrim(entry."Title")) > 0;
                """;
            sql.Parameters.Add(data);
            changed += await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // A Work without details takes the entry's IMDb id while no other Work holds it.
            sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                SELECT
                    work."Id",
                    'imdb',
                    entry."ImdbId"
                FROM
                    jsonb_to_recordset(@Entries::jsonb) AS entry ("Value" text, "ImdbId" text)
                    JOIN "WorkExternalIdentities" AS identity ON identity."Namespace" = @Namespace AND identity."Value" = entry."Value"
                    JOIN "Works" AS work ON work."Id" = identity."WorkId" AND work."CatalogNamespace" = @Namespace AND work."DetailedAt" IS NULL
                WHERE
                    entry."ImdbId" ~ '^tt[0-9]{7,10}$'
                ON CONFLICT DO NOTHING;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            return changed;
        }

        // Entries the provider changed are read again.
        public static async Task<int> MarkChangedExternalWorksAsync(this LogicContext ctx, ExternalWorkValuesData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Works" AS work
                SET
                    "FetchedAt" = NULL
                FROM
                    "WorkExternalIdentities" AS identity
                WHERE
                    identity."Namespace" = @Namespace
                    AND identity."Value" = ANY(@Values)
                    AND work."Id" = identity."WorkId"
                    AND work."CatalogNamespace" = @Namespace
                    AND work."FetchedAt" IS NOT NULL;
                """;
            sql.Parameters.Add(data);
            return await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Opening a Work the profile may see counts once a day; null when the profile may not open it.
        public static Task<WorkDetailStateData?> MarkWorkViewedAsync(this LogicContext ctx, long workId, long profileId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH visible AS (
                    SELECT
                        work."Id",
                        work."MediaTypeId",
                        work."MediaSubtypeId",
                        work."DetailedAt" IS NOT NULL AS "IsDetailed"
                    FROM
                        "ProfileWorks" AS visible
                        JOIN "Works" AS work ON work."Id" = visible."WorkId"
                    WHERE
                        visible."ProfileId" = @ProfileId
                        AND work."Id" = @Id
                ), viewed AS (
                    UPDATE
                        "Works" AS work
                    SET
                        "ViewedAt" = now()
                    FROM
                        visible
                    WHERE
                        work."Id" = visible."Id"
                        AND (work."ViewedAt" < now() - interval '1 day' OR work."ViewedAt" IS NULL)
                )
                SELECT
                    visible."Id",
                    visible."MediaTypeId",
                    visible."MediaSubtypeId",
                    visible."IsDetailed",
                    NULL::text AS "AniListValue"
                FROM
                    visible;
                """;
            sql.Parameters.Add(new WorkIdData(workId));
            sql.Parameters.Add(new ProfileParameters(profileId));
            return ctx.ReadOptionalAsync<WorkDetailStateData>(sql, ct);
        }
    }
}
