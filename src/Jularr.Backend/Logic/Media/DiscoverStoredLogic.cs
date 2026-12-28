using System.Text.Json;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Service.User.Library.V1;

namespace Jularr.Backend.Logic.Media
{
    // A filtered, sorted and paged read over what Discover holds: the kept lists and the catalogs held whole. One statement; no provider.
    internal static class DiscoverStoredLogic
    {
        // A title with a file that can be played or read now.
        private const string Present =
            """
                SELECT 1 FROM "MediaAssets" AS asset
                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                WHERE asset."WorkId" = work."Id"
            """;

        private const string PresentIds =
            """
                SELECT asset."WorkId" FROM "MediaAssets" AS asset
                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
            """;

        private const string OpenRequest = """SELECT 1 FROM "AcquisitionRequests" AS request WHERE request."WorkId" = work."Id" AND request."AcquisitionRequestStatusTypeId" BETWEEN 1 AND 5""";
        private const string MyRequestIds =
            """SELECT request."WorkId" FROM "AcquisitionRequests" AS request WHERE request."RequestedByProfileId" = @ProfileId AND request."AcquisitionRequestStatusTypeId" BETWEEN 1 AND 5""";

        public static async Task<PageResult<DiscoverStoredItemV1>> ReadStoredDiscoverAsync(this LogicContext ctx, IReadOnlyList<DiscoverScopeV1> scopes, ReadDiscoverStoredDataV1 data, long profileId,
            DateOnly today, CancellationToken ct)
        {
            var page = new PageRequest(data.Page, ReadDiscoverStoredDataV1.PageSize);
            var terms = data.Query is null ? null : ExternalWorkLogic.SearchTerms(data.Query);
            if (scopes.Count == 0 || data.Query is not null && terms is null) return new PageResult<DiscoverStoredItemV1>([], page);

            var whole = await ctx.ReadWholeExternalWorkCatalogsAsync(ct);
            var shelves = scopes.SelectMany((scope, index) => Scope(scope, index, data.DiscoverFeedTypeId, whole)).ToArray();

            // The start page's own list walks one short index or the kept lists whatever its scopes are; any other order, filter or search is planned for its values.
            var isStart = data is { DiscoverFeedTypeId: DiscoverFeedType.Trending, DiscoverSortId: null, Page: 1, Query: null, ReleaseYearFrom: null, ReleaseYearTo: null, ProgressStateId: null, MinimumRating: null,
                GenreIds.Length: 0, ExcludedGenreIds.Length: 0, AudioLanguages.Length: 0, SubtitleLanguages.Length: 0, DiscoverAvailabilityTypeIds.Length: 0 };
            var sql = new SqlStatement { DisableJit = true, KeepsPlan = isStart, Page = page };
            sql.Statement = WorkCardProjection.Page(Candidates(data), """EXISTS (SELECT 1 FROM "WatchlistEntries" AS entry WHERE entry."WorkId" = work."Id" AND entry."ProfileId" = @ProfileId)""",
                data.IncludeDetails,
                """
                coalesce((
                    SELECT fact."Value" FROM "WorkMetadataFacts" AS fact
                    WHERE fact."WorkId" = work."Id" AND fact."FactKey" = 'Backdrop' AND fact."Value" LIKE '/api/v1/covers/%'
                    ORDER BY fact."IsManual" DESC LIMIT 1
                ), work."BackdropUrl") AS "BackdropUrl",
                work."GenreIds"
                """);
            sql.Parameters.Add(new DiscoverStoredQueryData(JsonSerializer.Serialize(shelves), data.GenreIds, data.ExcludedGenreIds, data.ReleaseYearFrom, data.ReleaseYearTo, terms,
                data.ProgressStateId, ExternalWorkLogic.TopVotes, today.AddDays(-ExternalWorkLogic.NewWithinDays), today, data.WorkIds));
            sql.Parameters.Add(new WorkFactFilterData([], [], data.AudioLanguages, data.SubtitleLanguages, data.MinimumRating));
            sql.Parameters.Add(new ProfileParameters(profileId));
            sql.Parameters.Add(LanguageCodes.Aliases);
            return await ctx.ReadSql.ReadPageAsync<DiscoverStoredItemV1>(sql, ct);
        }

        // The genres of the kept lists of these scopes; a catalog held whole offers the genres its scope is filtered by.
        public static async Task<Genre[]> ReadStoredDiscoverGenresAsync(this LogicContext ctx, IReadOnlyList<DiscoverScopeV1> scopes, CancellationToken ct)
        {
            var whole = await ctx.ReadWholeExternalWorkCatalogsAsync(ct);
            var shelves = scopes.SelectMany((scope, index) => Scope(scope, index, null, whole)).ToArray();
            var genres = new SortedSet<Genre>(shelves.Where(shelf => !shelf.IsKept)
                .SelectMany(shelf => DiscoverFilterScopes.Options(scopes[shelf.Shelf], new([]), new([]))?.GenreIds ?? []));
            if (shelves.Any(shelf => shelf.IsKept))
            {
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT DISTINCT
                        genre."Id" AS "Genre"
                    FROM
                        jsonb_to_recordset(@Shelves::jsonb) AS shelf ("FeedNamespace" text, "MediaTypeId" smallint, "MediaSubtypeId" smallint, "IsKept" boolean)
                        JOIN "ExternalWorkFeeds" AS feed ON feed."Namespace" = shelf."FeedNamespace" AND feed."MediaTypeId" = shelf."MediaTypeId"
                            AND coalesce(feed."MediaSubtypeId", 0) = shelf."MediaSubtypeId" AND feed."SourceValue" IS NULL
                        JOIN "ExternalWorkFeedItems" AS item ON item."FeedId" = feed."Id"
                        JOIN "Works" AS work ON work."Id" = item."WorkId"
                        CROSS JOIN LATERAL unnest(work."GenreIds") AS genre ("Id")
                    WHERE
                        shelf."IsKept";
                    """;
                sql.Parameters.Add(new DiscoverStoredQueryData(JsonSerializer.Serialize(shelves), [], [], null, null, null, null, 0, default, default));
                genres.UnionWith((await ctx.ReadSql.ReadListAsync<DiscoverStoredGenreData>(sql, ct)).Select(row => row.Genre));
            }

            return [.. genres];
        }

        // A whole catalog holds everything of its scope, except AniList's trending order, which only its kept lists know. Anime's catalog has films beside its series.
        private static IEnumerable<DiscoverStoredScopeData> Scope(DiscoverScopeV1 scope, int index, DiscoverFeedType? list, IReadOnlySet<string> whole)
        {
            var feedNamespace = DiscoverScopes.Namespace(scope);
            var isKept = !whole.Contains(feedNamespace) || list == DiscoverFeedType.Trending && DiscoverScopes.IsAniList(scope.MediaSubtypeId);
            DiscoverFeedType[] feeds = list switch
            {
                DiscoverFeedType.Trending => [scope.MediaTypeId is MediaType.Music or MediaType.Game ? DiscoverFeedType.Popular : DiscoverFeedType.Trending],
                DiscoverFeedType.Top => [DiscoverFeedType.Top, DiscoverFeedType.Top100],
                DiscoverFeedType.New => [DiscoverFeedType.New],
                _ => []
            };
            var found = new DiscoverStoredScopeData(index, ExternalFeedLogic.CatalogOf(feedNamespace), feedNamespace, (short)scope.MediaTypeId, (short)(scope.MediaSubtypeId ?? 0), isKept,
                [.. feeds.Select(feed => (short)feed)]);
            yield return found;
            if (!isKept && scope.MediaSubtypeId == MediaSubtype.Anime) yield return found with { MediaTypeId = (short)MediaType.Movie };
        }

        // The ids of the page in their order: every scope gives its best as far as the page reaches, from its catalog's index or its kept lists; then one merged order.
        private static string Candidates(ReadDiscoverStoredDataV1 data)
        {
            var sort = data.DiscoverSortId ?? (data.DiscoverFeedTypeId == DiscoverFeedType.Top ? DiscoverSort.Score : null);
            var reversed = data.DiscoverSortId is not null && data.IsReversed;
            var column = sort switch
            {
                DiscoverSort.Popularity => "Popularity",
                DiscoverSort.Score => "Rating",
                DiscoverSort.Released => "ReleasedOn",
                DiscoverSort.Title => "CanonicalTitle",
                null => null,
                _ => throw new DataValidationException(nameof(ReadDiscoverStoredDataV1.DiscoverSortId), "unknown_catalog_value")
            };
            // the direction a column's index reads: the greatest first, a title from A; reversed is the same index read backwards, without the titles that have no value
            var direction = column is null ? "" : column == "CanonicalTitle" ? (reversed ? "DESC" : "ASC") : reversed ? "ASC NULLS FIRST" : "DESC NULLS LAST";
            var known = column is not null && reversed && column != "CanonicalTitle" ? $"AND work.\"{column}\" IS NOT NULL" : "";

            var wholeList = data.DiscoverFeedTypeId switch
            {
                DiscoverFeedType.Trending => """AND work."TrendingRank" IS NOT NULL""",
                DiscoverFeedType.Top => """AND work."Votes" >= @TopVotes""",
                DiscoverFeedType.New => """AND work."ReleasedOn" BETWEEN @NewSince AND @Day""",
                _ => ""
            };
            var wholeOrder = column is not null ? $"work.\"{column}\" {direction}, work.\"Id\""
                : data.DiscoverFeedTypeId == DiscoverFeedType.Trending ? """work."TrendingRank", work."Id" """ : """work."Popularity" DESC NULLS LAST, work."Id" """;
            var keptOrder = column is not null ? $"work.\"{column}\" {direction}, work.\"Id\"" : """listed."Position", work."Id" """;
            var mergedOrder = column is null ? """ranked."Place", ranked."Shelf" """ : $"ranked.\"{column}\" {direction}, ranked.\"Id\"";

            var filters = Filters(data);
            var progress = data.ProgressStateId is null ? "" : WorkCardProjection.ProgressJoin;
            // Named titles need no list: they are read wherever they come from, in the profile's types.
            if (data.WorkIds.Length > 0 && data.DiscoverFeedTypeId is null)
            {
                return $$"""
                    SELECT
                        work."Id"
                    FROM
                        "Works" AS work
                        {{progress}}
                    WHERE
                        EXISTS (
                            SELECT 1 FROM jsonb_to_recordset(@Shelves::jsonb) AS shelf ("MediaTypeId" smallint, "MediaSubtypeId" smallint)
                            WHERE coalesce(work."MediaSubtypeId", 0) = shelf."MediaSubtypeId" AND (work."MediaTypeId" = shelf."MediaTypeId" OR shelf."MediaSubtypeId" <> 0))
                        {{known}}
                        {{filters}}
                    ORDER BY
                        {{wholeOrder}}
                    LIMIT @PageSize
                    OFFSET @Offset
                    """;
            }

            const string Picked = """work."Id", work."Popularity", work."Rating", work."ReleasedOn", work."CanonicalTitle" """;
            return $$"""
                SELECT
                    ranked."Id"
                FROM
                    (
                        -- A title two scopes list stands once.
                        SELECT
                            part.*,
                            row_number() OVER (PARTITION BY part."Id" ORDER BY part."Place", part."Shelf") AS "Copy"
                        FROM
                            (
                                SELECT shelf."Shelf", picked.*
                                FROM
                                    jsonb_to_recordset(@Shelves::jsonb) AS shelf ("Shelf" integer, "Namespace" text, "MediaTypeId" smallint, "MediaSubtypeId" smallint, "IsKept" boolean)
                                    CROSS JOIN LATERAL (
                                        SELECT {{Picked}}, row_number() OVER (ORDER BY {{wholeOrder}}) AS "Place"
                                        FROM "Works" AS work
                                            {{progress}}
                                        WHERE work."CatalogNamespace" = shelf."Namespace" AND work."MediaTypeId" = shelf."MediaTypeId" AND coalesce(work."MediaSubtypeId", 0) = shelf."MediaSubtypeId"
                                            AND work."ImageUrl" IS NOT NULL
                                            {{wholeList}}
                                            {{known}}
                                            {{filters}}
                                        ORDER BY {{wholeOrder}}
                                        LIMIT @Offset + @PageSize
                                    ) AS picked
                                WHERE NOT shelf."IsKept"
                                UNION ALL
                                SELECT shelf."Shelf", picked.*
                                FROM
                                    jsonb_to_recordset(@Shelves::jsonb) AS shelf ("Shelf" integer, "FeedNamespace" text, "MediaTypeId" smallint, "MediaSubtypeId" smallint, "IsKept" boolean, "Feeds" smallint[])
                                    CROSS JOIN LATERAL (
                                        SELECT {{Picked}}, row_number() OVER (ORDER BY {{keptOrder}}) AS "Place"
                                        FROM
                                            (
                                                -- A title's best place over the pages and languages the list is kept in.
                                                SELECT item."WorkId", min((feed."Page" - 1) * 1000 + item."Position") AS "Position"
                                                FROM "ExternalWorkFeeds" AS feed
                                                    JOIN "ExternalWorkFeedItems" AS item ON item."FeedId" = feed."Id"
                                                WHERE feed."Namespace" = shelf."FeedNamespace" AND feed."MediaTypeId" = shelf."MediaTypeId" AND coalesce(feed."MediaSubtypeId", 0) = shelf."MediaSubtypeId"
                                                    AND feed."SourceValue" IS NULL AND (cardinality(shelf."Feeds") = 0 OR feed."DiscoverFeedTypeId" = ANY(shelf."Feeds"))
                                                GROUP BY item."WorkId"
                                            ) AS listed
                                            JOIN "Works" AS work ON work."Id" = listed."WorkId"
                                            {{progress}}
                                        WHERE TRUE
                                            {{known}}
                                            {{filters}}
                                        ORDER BY {{keptOrder}}
                                        LIMIT @Offset + @PageSize
                                    ) AS picked
                                WHERE shelf."IsKept"
                            ) AS part
                    ) AS ranked
                WHERE
                    ranked."Copy" = 1
                ORDER BY
                    {{mergedOrder}}
                LIMIT @PageSize
                OFFSET @Offset
                """;
        }

        // The conditions of what is set, over the candidate "work".
        private static string Filters(ReadDiscoverStoredDataV1 data)
        {
            var conditions = new List<string>
            {
                """AND NOT work."IsAdult" """,
                // the profile sees the title and has not hidden its category
                """
                AND EXISTS (
                    SELECT 1 FROM (SELECT scoped."IsHidden" FROM "ProfileWorks" AS scoped WHERE scoped."ProfileId" = @ProfileId AND scoped."WorkId" = work."Id" OFFSET 0) AS visible
                    WHERE NOT visible."IsHidden")
                """
            };
            if (data.GenreIds.Length > 0) conditions.Add("""AND work."GenreIds" && @GenreIds::smallint[]""");
            if (data.ExcludedGenreIds.Length > 0) conditions.Add("""AND NOT work."GenreIds" && @ExcludedGenreIds::smallint[]""");
            if (data.ReleaseYearFrom is not null) conditions.Add("""AND work."ReleaseYear" >= @ReleaseYearFrom""");
            if (data.ReleaseYearTo is not null) conditions.Add("""AND work."ReleaseYear" <= @ReleaseYearTo""");
            if (data.Query is not null) conditions.Add("""AND work."SearchText" @@ to_tsquery('simple', @SearchTerms)""");

            if (data.WorkIds.Length > 0) conditions.Add("""AND work."Id" = ANY(@WorkIds)""");

            var wanted = data.DiscoverAvailabilityTypeIds.Distinct().ToArray();
            if (wanted.Length > 0)
            {
                conditions.Add("AND (" + string.Join(" OR ", wanted.Select(type => type switch
                {
                    DiscoverAvailabilityType.Available => $"EXISTS ({Present})",
                    DiscoverAvailabilityType.MyRequests => $"EXISTS ({OpenRequest} AND request.\"RequestedByProfileId\" = @ProfileId)",
                    DiscoverAvailabilityType.Requestable => $"NOT EXISTS ({Present}) AND NOT EXISTS ({OpenRequest})",
                    _ => throw new DataValidationException(nameof(ReadDiscoverStoredDataV1.DiscoverAvailabilityTypeIds), "unknown_catalog_value")
                })) + ")");
            }

            // Only the library's titles have languages and progress; their ids are read first, so a catalog is never walked for them.
            var ofLibrary = data.AudioLanguages.Length > 0 || data.SubtitleLanguages.Length > 0 || data.ProgressStateId is not null
                || wanted.Length > 0 && !wanted.Contains(DiscoverAvailabilityType.Requestable);
            if (ofLibrary)
            {
                var ids = data.AudioLanguages.Length == 0 && data.SubtitleLanguages.Length == 0 && data.ProgressStateId is null && wanted.Contains(DiscoverAvailabilityType.MyRequests)
                    ? PresentIds + " UNION " + MyRequestIds
                    : PresentIds;
                conditions.Add($"AND work.\"Id\" = ANY(ARRAY({ids}))");
            }

            conditions.Add(WorkCardFilters.Where([], [], data.AudioLanguages, data.SubtitleLanguages, data.MinimumRating));
            if (data.ProgressStateId is not null) conditions.Add("""AND workProgress."ProgressStateId" = @ProgressStateId""");
            return string.Join('\n', conditions);
        }
    }
}
