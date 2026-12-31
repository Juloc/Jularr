using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;

namespace Jularr.Backend.Logic.Media
{
    internal static class WorkMetadataLogic
    {
        // Narō's ncodes: web novels, never a published edition.
        public const string WebNovelNamespace = "syosetu";

        // A Work matched to the wrong provider entry takes the chosen one: its provider identities, titles, facts and units without files go,
        // its files, requests and manual edits stay; the following metadata import fills it again.
        // The catalogs a title of this type can be matched to by hand.
        public static bool CanRematch(MediaType mediaType, string catalog) => mediaType switch
        {
            MediaType.Movie => catalog == "tmdb_movie",
            MediaType.Series => catalog is "tvdb" or "tmdb_tv",
            MediaType.Book => catalog is "openlibrary" or "anilist",
            MediaType.Music => catalog == "musicbrainz",
            MediaType.Game => catalog == "igdb",
            _ => false
        };

        public static async Task RematchWorkAsync(this LogicContext ctx, WorkRematchData data, MediaType mediaType, CancellationToken ct)
        {
            if (!CanRematch(mediaType, data.Namespace))
            {
                throw new DataValidationException(nameof(data.Namespace), "unknown_catalog_value");
            }

            // Another Work with that entry is a different title, not a correction.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    identity."WorkId" AS "Id"
                FROM
                    "WorkExternalIdentities" AS identity
                WHERE
                    identity."Namespace" = @Namespace
                    AND identity."Value" = @Value
                    AND identity."WorkId" <> @Id;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ReadOptionalAsync<WorkIdData>(sql, ct) is not null)
            {
                throw new DataValidationException("ExternalId", "in_use");
            }

            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Works" AS work
                SET
                    "CanonicalTitle" = @CanonicalTitle,
                    "ReleaseYear" = @ReleaseYear,
                    "ReleasedOn" = NULL,
                    "Version" = work."Version" + 1,
                    "UpdatedAt" = now()
                WHERE
                    work."Id" = @Id
                    AND work."Version" = @Version;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new DataValidationException(nameof(data.Version), "outdated_version");
            }

            // Provider facts of the old match go; links to media servers and manual entries stay.
            sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "WorkExternalIdentities" AS identity
                WHERE
                    identity."WorkId" = @Id
                    AND NOT identity."IsManual"
                    AND identity."Namespace" IN ('tmdb_movie', 'tmdb_tv', 'tvdb', 'imdb', 'openlibrary', 'isbn', 'anilist', 'musicbrainz', 'igdb');

                DELETE FROM
                    "WorkTitles" AS title
                WHERE
                    title."WorkId" = @Id
                    AND NOT title."IsManual";

                DELETE FROM
                    "WorkMetadataFacts" AS fact
                WHERE
                    fact."WorkId" = @Id
                    AND NOT fact."IsManual";

                -- A song with files stays, but the old album's recording and length do not.
                UPDATE
                    "WorkUnits"
                SET
                    "RecordingId" = NULL,
                    "DurationMs" = NULL
                WHERE
                    "WorkId" = @Id;

                DELETE FROM
                    "MusicAlbums"
                WHERE
                    "WorkId" = @Id;

                INSERT INTO
                    "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                VALUES
                    (@Id, @Namespace, @Value);
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // A unit (an episode, a season, a volume) of @Id that the new entry (@Units) does not have, though it has units of that kind, and that holds no file. A kind the
        // entry says nothing about stays as it is.
        private const string NotInEntry =
            """
            unit."WorkId" = @Id
            AND unit."WorkUnitTypeId" IN (1, 2, 3)
            AND EXISTS (
                SELECT 1 FROM jsonb_to_recordset(@Units::jsonb) AS item ("Episode" integer, "Volume" integer)
                WHERE CASE WHEN unit."WorkUnitTypeId" = 3 THEN item."Volume" IS NOT NULL ELSE item."Episode" IS NOT NULL END
            )
            AND NOT EXISTS (
                SELECT 1 FROM jsonb_to_recordset(@Units::jsonb) AS item ("Season" integer, "Episode" integer, "Volume" integer)
                WHERE CASE unit."WorkUnitTypeId"
                    WHEN 1 THEN item."Season" = unit."Number"
                    WHEN 3 THEN item."Volume" = unit."Number"
                    ELSE item."Episode" = unit."Number" AND item."Season" = (SELECT season."Number" FROM "WorkUnits" AS season WHERE season."Id" = unit."ParentWorkUnitId")
                END
            )
            AND NOT EXISTS (
                SELECT 1 FROM "MediaAssetUnitCoverage" AS coverage
                LEFT JOIN "WorkUnits" AS child ON child."Id" = coverage."WorkUnitId"
                WHERE coverage."WorkUnitId" = unit."Id" OR child."ParentWorkUnitId" = unit."Id"
            )
            """;

        // Before a new match is stored: a unit without a file forgets what the old entry said of it, so nothing of the old one stays where the new one is silent. Only for
        // an entry that brings units, so an unknown list blanks nothing.
        public static Task<int> ClearUnitDetailsAsync(this LogicContext ctx, long workId, string units, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "WorkUnits" AS unit
                SET
                    "Title" = NULL,
                    "Overview" = NULL,
                    "ImageUrl" = NULL,
                    "ReleasedOn" = NULL,
                    "RuntimeMinutes" = NULL
                WHERE
                    unit."WorkId" = @Id
                    AND unit."WorkUnitTypeId" IN (1, 2, 3)
                    AND jsonb_array_length(@Units::jsonb) > 0
                    AND NOT EXISTS (
                        SELECT 1 FROM "MediaAssetUnitCoverage" AS coverage WHERE coverage."WorkUnitId" = unit."Id"
                    );
                """;
            sql.Parameters.Add(new MusicUnitRowsData(workId, units));
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static Task<int> DeleteUnitsNotInEntryAsync(this LogicContext ctx, long workId, string units, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                DELETE FROM
                    "WorkUnits" AS unit
                WHERE
                    {NotInEntry};
                """;
            sql.Parameters.Add(new MusicUnitRowsData(workId, units));
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // What a new match would delete, by kind, counted as it would be deleted: episodes and volumes by NotInEntry, songs as MoveToEditionAsync removes them. Seasons
        // go with their episodes and are not counted.
        public static async Task<IReadOnlyList<RematchLossV1>> ReadRematchLossAsync(this LogicContext ctx, long workId, string units, IReadOnlyList<MusicSongData> songs, CancellationToken ct)
        {
            if (songs.Count > 0)
            {
                var held = await ctx.ReadMusicUnitsAsync(new WorkIdData(workId), ct);
                var mapped = MusicEditionLogic.MapEdition(held, songs);
                var removed = held.Count(unit => !mapped.ContainsKey(unit.Id) && !unit.IsHeld);
                return removed == 0 ? [] : [new RematchLossV1(WorkUnitType.Track, removed)];
            }

            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    unit."WorkUnitTypeId",
                    count(*)::integer AS "Count"
                FROM
                    "WorkUnits" AS unit
                WHERE
                    {NotInEntry}
                    AND unit."WorkUnitTypeId" <> 1
                GROUP BY
                    unit."WorkUnitTypeId"
                ORDER BY
                    unit."WorkUnitTypeId";
                """;
            sql.Parameters.Add(new MusicUnitRowsData(workId, units));
            return await ctx.ReadSql.ReadListAsync<RematchLossV1>(sql, ct);
        }

        public static async Task SaveWorkRuntimeAsync(this LogicContext ctx, WorkRuntimeData data, CancellationToken ct)
        {
            // A provider that knows no length keeps the stored one.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Works"
                SET
                    "RuntimeMinutes" = COALESCE(@RuntimeMinutes, "RuntimeMinutes")
                WHERE
                    "Id" = @Id;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The metadata fill asked a catalog for this Work now, whatever the answer; it asks again a day later at the earliest.
        public static async Task MarkWorkMetadataTriedAsync(this LogicContext ctx, long workId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Works"
                SET
                    "MetadataTriedAt" = now()
                WHERE
                    "Id" = @Id;
                """;
            sql.Parameters.Add(new WorkIdData(workId));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task SaveWorkRatingAsync(this LogicContext ctx, WorkRatingData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Works"
                SET
                    "Rating" = COALESCE(@Rating, "Rating"),
                    "Votes" = CASE WHEN @Rating::numeric IS NULL THEN "Votes" ELSE @Votes END
                WHERE
                    "Id" = @Id;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // TMDB sometimes links a series to an old or duplicate TheTVDB entry and an import then stored that id. When the folder's own id
        // (Sonarr, nfo) names the same series by its TMDB id (and its IMDb id, if both are known), the Work takes the folder's id instead;
        // an id a person set stays, and an id another Work holds is never taken.
        public static Task<int> ReplaceStaleTvdbIdAsync(this LogicContext ctx, WorkTvdbCorrectionData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "WorkExternalIdentities" AS stale
                SET
                    "Value" = @TvdbId,
                    "UpdatedAt" = now()
                WHERE
                    stale."Namespace" = 'tvdb'
                    AND stale."Value" <> @TvdbId
                    AND NOT stale."IsManual"
                    AND EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkExternalIdentities" AS series
                            JOIN "Works" AS work ON work."Id" = series."WorkId"
                        WHERE
                            series."WorkId" = stale."WorkId"
                            AND series."Namespace" = 'tmdb_tv'
                            AND series."Value" = @TmdbTvId
                            AND work."MediaTypeId" = 2
                    )
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkExternalIdentities" AS imdb
                        WHERE
                            imdb."WorkId" = stale."WorkId"
                            AND imdb."Namespace" = 'imdb'
                            AND @ImdbId::text IS NOT NULL
                            AND imdb."Value" <> @ImdbId
                    )
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkExternalIdentities" AS other
                        WHERE
                            other."Namespace" = 'tvdb'
                            AND other."Value" = @TvdbId
                    );
                """;
            sql.Parameters.Add(data);
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // A film or series whose provider ids lie on several Works of the same type: a catalog title nothing ties to the library (a twin a list or search made
        // before the library Work held the id) goes into the Work that is in the library, or else into the one holding the provider's own id; its list places,
        // relations and catalog fields move along. Two Works of the library stay apart and need a person; a Work that never was a catalog title counts as one.
        public static async Task<long> MergeCatalogTwinsAsync(this LogicContext ctx, WorkMetadataData data, IReadOnlyList<long> workIds, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    work."Id",
                    work."CatalogNamespace" IS NULL OR EXISTS (SELECT 1 FROM "WorkLibraryRelations" AS library WHERE library."WorkId" = work."Id") AS "IsInLibrary",
                    EXISTS (SELECT 1 FROM "WorkExternalIdentities" AS own WHERE own."WorkId" = work."Id" AND own."Namespace" = @Namespace AND own."Value" = @Value) AS "HoldsValue"
                FROM
                    "Works" AS work
                WHERE
                    work."Id" = ANY(@WorkIds)
                ORDER BY
                    work."Id";
                """;
            sql.Parameters.Add(data);
            sql.Parameters.Add(new WorkIdsData([.. workIds]));
            var candidates = await ctx.ReadSql.ReadListAsync<WorkTwinData>(sql, ct);
            if (candidates.Count(candidate => candidate.IsInLibrary) > 1)
            {
                throw new DataValidationException(nameof(data.ExternalIdentities), "in_use");
            }

            var kept = candidates.OrderByDescending(candidate => candidate.IsInLibrary).ThenByDescending(candidate => candidate.HoldsValue).ThenBy(candidate => candidate.Id).First();
            var merge = new AnimePlaceholderMergeData(kept.Id, [.. candidates.Where(candidate => candidate.Id != kept.Id).Select(candidate => candidate.Id)]);

            // The kept Work takes the catalog fields it lacks; the identities follow with the import.
            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "Works" AS work
                SET
                    "CatalogNamespace" = coalesce(work."CatalogNamespace", twin."CatalogNamespace"),
                    "OriginalTitle" = coalesce(work."OriginalTitle", twin."OriginalTitle"),
                    "Overview" = coalesce(work."Overview", twin."Overview"),
                    "ImageUrl" = coalesce(work."ImageUrl", twin."ImageUrl"),
                    "BackdropUrl" = coalesce(work."BackdropUrl", twin."BackdropUrl"),
                    "Popularity" = coalesce(work."Popularity", twin."Popularity"),
                    "Rating" = coalesce(work."Rating", twin."Rating"),
                    "Votes" = coalesce(work."Votes", twin."Votes"),
                    "TrendingRank" = coalesce(work."TrendingRank", twin."TrendingRank")
                FROM
                    (
                        SELECT
                            other."CatalogNamespace",
                            other."OriginalTitle",
                            other."Overview",
                            other."ImageUrl",
                            other."BackdropUrl",
                            other."Popularity",
                            other."Rating",
                            other."Votes",
                            other."TrendingRank"
                        FROM
                            "Works" AS other
                        WHERE
                            other."Id" = ANY(@PlaceholderWorkIds)
                        ORDER BY
                            other."TrendingRank" NULLS LAST,
                            other."Id"
                        LIMIT 1
                    ) AS twin
                WHERE
                    work."Id" = @SeriesWorkId;
                """;
            sql.Parameters.Add(merge);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            await ctx.MergeWorksIntoAsync(merge, ct);
            return kept.Id;
        }

        public static async Task<long> SaveWorkMetadataAsync(this LogicContext ctx, WorkMetadataData data, CancellationToken ct)
        {
            // Video provider IDs must agree on one canonical Work before any metadata is written.
            var sql = new SqlStatement();
            long? workId;
            if (data.MediaTypeId is MediaType.Movie or MediaType.Series)
            {
                sql.Statement =
                    """
                    WITH requested AS (
                        SELECT @Namespace::text AS "Namespace", @Value::text AS "Value"
                        UNION
                        SELECT item."Namespace", item."Value"
                        FROM jsonb_to_recordset(@ExternalIdentities::jsonb) AS item ("Namespace" text, "Value" text)
                    )
                    SELECT
                        work."Id",
                        work."MediaTypeId"
                    FROM
                        requested
                        JOIN "WorkExternalIdentities" AS identity ON identity."Namespace" = requested."Namespace" AND identity."Value" = requested."Value"
                        JOIN "Works" AS work ON work."Id" = identity."WorkId"
                    FOR UPDATE OF work;
                    """;
                sql.Parameters.Add(data);
                var matches = (await ctx.Sql.ReadListAsync<WorkIdentityCandidateData>(sql, ct)).DistinctBy(candidate => candidate.Id).ToArray();
                if (matches.Any(candidate => candidate.MediaTypeId != data.MediaTypeId))
                {
                    throw new DataValidationException(nameof(data.ExternalIdentities), "in_use");
                }

                workId = matches.Length > 1 ? await ctx.MergeCatalogTwinsAsync(data, [.. matches.Select(candidate => candidate.Id)], ct) : matches.SingleOrDefault()?.Id;
                if (workId is { } known)
                {
                    // An unchanged shared IMDb ID cannot silently replace a different stored TMDB or TVDB ID.
                    sql = new SqlStatement();
                    sql.Statement =
                        """
                        WITH requested AS (
                            SELECT @Namespace::text AS "Namespace", @Value::text AS "Value"
                            UNION
                            SELECT item."Namespace", item."Value"
                            FROM jsonb_to_recordset(@ExternalIdentities::jsonb) AS item ("Namespace" text, "Value" text)
                        )
                        SELECT EXISTS (
                            SELECT 1
                            FROM requested
                            JOIN "WorkExternalIdentities" AS identity ON identity."Namespace" = requested."Namespace"
                            WHERE identity."WorkId" = @Id AND identity."Value" <> requested."Value"
                        );
                        """;
                    sql.Parameters.Add(data);
                    sql.Parameters.Add(new WorkIdData(known));
                    if ((bool)(await ctx.ReadSql.ExecuteScalarAsync(sql, ct))!)
                    {
                        throw new DataValidationException(nameof(data.ExternalIdentities), "in_use");
                    }
                }
            }
            else
            {
                // Other catalog types retain their existing provider-specific matching.
                sql.Statement =
                    """
                    SELECT
                        work."Id"
                    FROM
                        "WorkExternalIdentities" AS identity
                        JOIN "Works" AS work ON work."Id" = identity."WorkId"
                    WHERE
                        identity."Namespace" = @Namespace
                        AND identity."Value" = @Value
                        AND work."MediaTypeId" = @MediaTypeId
                    FOR UPDATE OF work;
                    """;
                sql.Parameters.Add(data);
                workId = (await ctx.ReadOptionalAsync<WorkIdData>(sql, ct))?.Id;
            }

            // A Book of the same subtype, title and year from another provider is the same Work; anything less clear becomes a new one.
            // A Narō web novel and a published edition stay apart in both directions, whatever their titles.
            if (workId is null && data.MediaTypeId == MediaType.Book && data.Namespace != WebNovelNamespace)
            {
                sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        work."Id"
                    FROM
                        "Works" AS work
                    WHERE
                        work."MediaTypeId" = 3
                        AND work."MediaSubtypeId" IS NOT DISTINCT FROM @MediaSubtypeId
                        AND (@ReleaseYear::integer IS NULL OR work."ReleaseYear" IS NULL OR abs(work."ReleaseYear" - @ReleaseYear) <= 1)
                        AND NOT EXISTS (
                            SELECT
                                1
                            FROM
                                "WorkExternalIdentities" AS identity
                            WHERE
                                identity."WorkId" = work."Id"
                                AND identity."Namespace" IN (@Namespace, 'syosetu')
                        )
                        AND EXISTS (
                            SELECT
                                1
                            FROM
                                "WorkTitles" AS title
                            WHERE
                                title."WorkId" = work."Id"
                                AND btrim(regexp_replace(lower(title."Title"), '[^[:alnum:]]+', ' ', 'g'))
                                    IN (btrim(regexp_replace(lower(@CanonicalTitle), '[^[:alnum:]]+', ' ', 'g')), btrim(regexp_replace(lower(@OriginalTitle), '[^[:alnum:]]+', ' ', 'g')))
                        )
                    LIMIT 2
                    FOR UPDATE OF work;
                    """;
                sql.Parameters.Add(data);
                var same = await ctx.Sql.ReadListAsync<WorkIdData>(sql, ct);
                workId = same.Count == 1 ? same[0].Id : null;
            }

            // A provider's classification names the subtype of a new title only: a Work created now, or a catalog title that gets its first details.
            // A refresh never changes the subtype of a Work, and a person's choice always stays.
            sql = new SqlStatement();
            sql.Statement = workId is null
                ? """
                  INSERT INTO
                      "Works" ("MediaTypeId", "MediaSubtypeId", "CanonicalTitle", "ReleaseYear", "ReleasedOn", "OriginalLanguage", "DetailedAt")
                  VALUES
                      (@MediaTypeId, COALESCE(@MediaSubtypeId, @ClassifiedSubtypeId), @CanonicalTitle, @ReleaseYear, @ReleasedOn, @OriginalLanguage, now())
                  RETURNING
                      "Id";
                  """
                : """
                  UPDATE
                      "Works" AS work
                  SET
                      "ReleaseYear" = COALESCE(work."ReleaseYear", @ReleaseYear),
                      "ReleasedOn" = COALESCE(@ReleasedOn, work."ReleasedOn"),
                      "OriginalLanguage" = COALESCE(@OriginalLanguage, work."OriginalLanguage"),
                      "MediaSubtypeId" = CASE
                          WHEN work."IsMediaSubtypeManual" THEN work."MediaSubtypeId"
                          WHEN @MediaSubtypeId::smallint IS NOT NULL THEN @MediaSubtypeId
                          WHEN work."MediaSubtypeId" IS NULL AND work."DetailedAt" IS NULL
                              AND NOT EXISTS (SELECT 1 FROM "WorkLibraryRelations" AS library WHERE library."WorkId" = work."Id") THEN @ClassifiedSubtypeId
                          ELSE work."MediaSubtypeId"
                      END,
                      "DetailedAt" = now(),
                      "UpdatedAt" = now()
                  WHERE
                      work."Id" = @Id
                  RETURNING
                      work."Id";
                  """;
            sql.Parameters.Add(data);
            if (workId is { } existing)
            {
                sql.Parameters.Add(new WorkIdData(existing));
            }

            workId = (await ctx.ReadRequiredAsync<WorkIdData>(sql, ct)).Id;

            // Provider titles are replaced; manual titles are never touched. A series' titles and facts come from TheTVDB alone, so TMDB's earlier ones go with them.
            sql = new SqlStatement();
            sql.Statement =
                """
                WITH provider AS (
                    SELECT
                        "Id"
                    FROM
                        "Providers"
                    WHERE
                        "Key" = @ProviderKey
                ), removed AS (
                    DELETE FROM
                        "WorkTitles" AS title
                    USING
                        "Providers" AS replaced
                    WHERE
                        title."WorkId" = @Id
                        AND title."ProviderId" = replaced."Id"
                        AND (replaced."Key" = @ProviderKey OR @MediaTypeId = 2 AND replaced."Key" = 'tmdb')
                        AND NOT title."IsManual"
                        AND (NOT @KeepsEditions OR title."UiLocaleId" IS NULL)
                )
                INSERT INTO
                    "WorkTitles" ("WorkId", "Title", "ProviderId", "IsManual")
                SELECT DISTINCT
                    @Id,
                    candidate."Title",
                    provider."Id",
                    FALSE
                FROM
                    provider
                    CROSS JOIN (VALUES (@CanonicalTitle), (@OriginalTitle)) AS candidate ("Title")
                WHERE
                    candidate."Title" IS NOT NULL;
                """;
            sql.Parameters.Add(data);
            sql.Parameters.Add(new WorkIdData(workId.Value));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // Each enabled language takes its translated title: the one of its region, else of its language.
            sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "WorkTitles" ("WorkId", "UiLocaleId", "Title", "ProviderId", "IsManual")
                SELECT DISTINCT ON (locale."Id")
                    @Id,
                    locale."Id",
                    btrim(item."Title"),
                    provider."Id",
                    FALSE
                FROM
                    jsonb_to_recordset(@Translations::jsonb) AS item ("Language" text, "Region" text, "Title" text, "Overview" text)
                    JOIN "UiLocales" AS locale ON locale."IsEnabled" AND lower(split_part(locale."Locale", '-', 1)) = lower(item."Language")
                    CROSS JOIN "Providers" AS provider
                WHERE
                    provider."Key" = @ProviderKey
                    AND length(btrim(item."Title")) BETWEEN 1 AND 500
                ORDER BY
                    locale."Id",
                    lower(locale."Locale") = lower(item."Language" || '-' || COALESCE(item."Region", '')) DESC;
                """;
            sql.Parameters.Add(data);
            sql.Parameters.Add(new WorkIdData(workId.Value));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // Provider facts are replaced; manual facts stay, a fact another provider gives stays with it.
            sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "WorkMetadataFacts" AS fact
                USING
                    "Providers" AS provider
                WHERE
                    fact."WorkId" = @Id
                    AND fact."ProviderId" = provider."Id"
                    AND (provider."Key" = @ProviderKey OR @MediaTypeId = 2 AND provider."Key" = 'tmdb')
                    AND NOT fact."IsManual"
                    -- MusicBrainz often has no genre votes for an album: the genres known before stay then.
                    AND (@MediaTypeId <> 6 OR fact."FactKey" <> 'Genres' OR EXISTS (SELECT 1 FROM jsonb_to_recordset(@Facts::jsonb) AS item ("Key" text) WHERE item."Key" = 'Genres'));
                """;
            sql.Parameters.Add(data);
            sql.Parameters.Add(new WorkIdData(workId.Value));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "WorkMetadataFacts" ("WorkId", "FactKey", "UiLocaleId", "Value", "ProviderId")
                SELECT
                    @Id,
                    item."Key",
                    CASE WHEN item."Localized" THEN settings."UiLocaleId" END,
                    -- An image already kept locally from this very address stays the local one.
                    COALESCE((
                        SELECT
                            cover."LocalUrl"
                        FROM
                            "WorkCovers" AS cover
                        WHERE
                            cover."WorkId" = @Id
                            AND cover."WorkUnitId" IS NULL
                            AND cover."CoverKindId" = CASE item."Key" WHEN 'Poster' THEN 1 WHEN 'Backdrop' THEN 2 END
                            AND cover."SourceUrl" = item."Value"
                            AND cover."LocalUrl" IS NOT NULL
                    ), item."Value"),
                    provider."Id"
                FROM
                    jsonb_to_recordset(@Facts::jsonb) AS item ("Key" text, "Value" text, "Localized" boolean)
                    CROSS JOIN "Providers" AS provider
                    CROSS JOIN "InstanceSettings" AS settings
                WHERE
                    provider."Key" = @ProviderKey
                    AND length(btrim(item."Value")) > 0
                ON CONFLICT DO NOTHING;
                """;
            sql.Parameters.Add(data);
            sql.Parameters.Add(new WorkIdData(workId.Value));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // And its translated summary; the instance language keeps the provider's own.
            sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "WorkMetadataFacts" ("WorkId", "FactKey", "UiLocaleId", "Value", "ProviderId")
                SELECT DISTINCT ON (locale."Id")
                    @Id,
                    'Overview',
                    locale."Id",
                    left(btrim(item."Overview"), 4000),
                    provider."Id"
                FROM
                    jsonb_to_recordset(@Translations::jsonb) AS item ("Language" text, "Region" text, "Title" text, "Overview" text)
                    JOIN "UiLocales" AS locale ON locale."IsEnabled" AND lower(split_part(locale."Locale", '-', 1)) = lower(item."Language")
                    CROSS JOIN "Providers" AS provider
                WHERE
                    provider."Key" = @ProviderKey
                    AND length(btrim(item."Overview")) > 0
                ORDER BY
                    locale."Id",
                    lower(locale."Locale") = lower(item."Language" || '-' || COALESCE(item."Region", '')) DESC
                ON CONFLICT DO NOTHING;
                """;
            sql.Parameters.Add(data);
            sql.Parameters.Add(new WorkIdData(workId.Value));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // The provider's own id and its mappings refresh unless corrected by hand; a mapping owned by another Work is left alone.
            sql = new SqlStatement();
            sql.Statement =
                """
                WITH item AS (
                    SELECT
                        "Namespace",
                        "Value"
                    FROM
                        jsonb_to_recordset(@ExternalIdentities::jsonb) AS item ("Namespace" text, "Value" text)
                    UNION
                    SELECT
                        @Namespace,
                        @Value
                ), updated AS (
                    UPDATE
                        "WorkExternalIdentities" AS identity
                    SET
                        "Value" = item."Value",
                        "UpdatedAt" = now()
                    FROM
                        item
                    WHERE
                        identity."WorkId" = @Id
                        AND identity."Namespace" = item."Namespace"
                        AND NOT identity."IsManual"
                        AND NOT EXISTS (
                            SELECT
                                1
                            FROM
                                "WorkExternalIdentities" AS other
                            WHERE
                                other."Namespace" = item."Namespace"
                                AND other."Value" = item."Value"
                                AND other."WorkId" <> @Id
                        )
                    RETURNING
                        identity."Namespace"
                )
                INSERT INTO
                    "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                SELECT
                    @Id,
                    item."Namespace",
                    item."Value"
                FROM
                    item
                WHERE
                    item."Namespace" NOT IN (SELECT "Namespace" FROM updated)
                ON CONFLICT DO NOTHING;
                """;
            sql.Parameters.Add(data);
            sql.Parameters.Add(new WorkIdData(workId.Value));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // Seasons first, then their episodes, or volumes and tracks; existing units keep their identity.
            sql = new SqlStatement();
            sql.Statement =
                """
                WITH item AS (
                    SELECT
                        *
                    FROM
                        jsonb_to_recordset(@Units::jsonb) AS item ("Season" integer, "Episode" integer, "Volume" integer, "Track" integer, "Title" text, "ReleasedOn" date,
                            "Overview" text, "ImageUrl" text, "RuntimeMinutes" integer, "Disc" integer,
                            "DurationMs" bigint, "RecordingId" text)
                ), monitoring AS (
                    SELECT
                        COALESCE(bool_and(wanted."MonitorsNewUnits"), TRUE) AS "MonitorsNewUnits"
                    FROM
                        "WantedItems" AS wanted
                    WHERE
                        wanted."WorkId" = @Id
                ), leaves AS (
                    INSERT INTO
                        "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "Title", "ReleasedOn", "IsMonitored", "DiscNumber", "DurationMs", "RecordingId")
                    SELECT
                        @Id,
                        NULL,
                        CASE WHEN item."Volume" IS NOT NULL THEN 3 ELSE 5 END,
                        COALESCE(item."Volume", item."Track"),
                        NULLIF(btrim(item."Title"), ''),
                        item."ReleasedOn",
                        monitoring."MonitorsNewUnits",
                        item."Disc",
                        item."DurationMs",
                        item."RecordingId"
                    FROM
                        item
                        CROSS JOIN monitoring
                    WHERE
                        item."Volume" IS NOT NULL
                        OR item."Track" IS NOT NULL
                    ON CONFLICT ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number") DO UPDATE
                    SET
                        "Title" = COALESCE(EXCLUDED."Title", "WorkUnits"."Title"),
                        "ReleasedOn" = COALESCE(EXCLUDED."ReleasedOn", "WorkUnits"."ReleasedOn"),
                        "DiscNumber" = COALESCE(EXCLUDED."DiscNumber", "WorkUnits"."DiscNumber"),
                        "DurationMs" = COALESCE(EXCLUDED."DurationMs", "WorkUnits"."DurationMs"),
                        "RecordingId" = COALESCE(EXCLUDED."RecordingId", "WorkUnits"."RecordingId")
                ), seasons AS (
                    INSERT INTO
                        "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "Title", "ReleasedOn", "ImageUrl")
                    SELECT
                        @Id,
                        NULL,
                        1,
                        item."Season",
                        NULLIF(btrim(item."Title"), ''),
                        item."ReleasedOn",
                        item."ImageUrl"
                    FROM
                        item
                    WHERE
                        item."Season" IS NOT NULL
                        AND item."Episode" IS NULL
                    ON CONFLICT ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number") DO UPDATE
                    SET
                        "Title" = COALESCE(EXCLUDED."Title", "WorkUnits"."Title"),
                        "ReleasedOn" = EXCLUDED."ReleasedOn",
                        "ImageUrl" = COALESCE((
                        SELECT
                            cover."LocalUrl"
                        FROM
                            "WorkCovers" AS cover
                        WHERE
                            cover."WorkUnitId" = "WorkUnits"."Id"
                            AND cover."SourceUrl" = EXCLUDED."ImageUrl"
                            AND cover."LocalUrl" IS NOT NULL
                    ), EXCLUDED."ImageUrl", "WorkUnits"."ImageUrl")
                    RETURNING
                        "Id",
                        "Number"
                )
                INSERT INTO
                    "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "Title", "ReleasedOn", "IsMonitored", "Overview", "ImageUrl", "RuntimeMinutes")
                SELECT
                    @Id,
                    seasons."Id",
                    2,
                    item."Episode",
                    NULLIF(btrim(item."Title"), ''),
                    item."ReleasedOn",
                    item."Season" > 0 AND monitoring."MonitorsNewUnits"
                        -- A later episode of a season someone asked for belongs to it.
                        OR EXISTS (
                            SELECT
                                1
                            FROM
                                "AcquisitionRequestUnits" AS part
                                JOIN "AcquisitionRequests" AS asked ON asked."Id" = part."AcquisitionRequestId"
                            WHERE
                                part."WorkUnitId" = seasons."Id"
                                AND asked."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 6
                        ),
                    NULLIF(btrim(item."Overview"), ''),
                    item."ImageUrl",
                    item."RuntimeMinutes"
                FROM
                    item
                    JOIN seasons ON seasons."Number" = item."Season"
                    CROSS JOIN monitoring
                WHERE
                    item."Episode" IS NOT NULL
                ON CONFLICT ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number") DO UPDATE
                SET
                    "Title" = COALESCE(EXCLUDED."Title", "WorkUnits"."Title"),
                    "ReleasedOn" = EXCLUDED."ReleasedOn",
                    "Overview" = COALESCE(EXCLUDED."Overview", "WorkUnits"."Overview"),
                    "ImageUrl" = COALESCE((
                        SELECT
                            cover."LocalUrl"
                        FROM
                            "WorkCovers" AS cover
                        WHERE
                            cover."WorkUnitId" = "WorkUnits"."Id"
                            AND cover."SourceUrl" = EXCLUDED."ImageUrl"
                            AND cover."LocalUrl" IS NOT NULL
                    ), EXCLUDED."ImageUrl", "WorkUnits"."ImageUrl"),
                    "RuntimeMinutes" = COALESCE(EXCLUDED."RuntimeMinutes", "WorkUnits"."RuntimeMinutes");
                """;
            sql.Parameters.Add(data);
            sql.Parameters.Add(new WorkIdData(workId.Value));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // An album's tracks follow its edition; tracks holding files, likes, playlist entries or plays stay.
            sql = new SqlStatement();
            sql.Statement =
                $"""
                DELETE FROM
                    "WorkUnits" AS track
                WHERE
                    track."WorkId" = @Id
                    AND track."WorkUnitTypeId" = 5
                    AND EXISTS (
                        SELECT
                            1
                        FROM
                            jsonb_to_recordset(@Units::jsonb) AS item ("Track" integer)
                        WHERE
                            item."Track" IS NOT NULL
                    )
                    AND track."Number" > (
                        SELECT
                            max(item."Track")
                        FROM
                            jsonb_to_recordset(@Units::jsonb) AS item ("Track" integer)
                    )
                    AND NOT {MusicEditionLogic.HoldsSomething("track")};
                """;
            sql.Parameters.Add(data);
            sql.Parameters.Add(new WorkIdData(workId.Value));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            return workId.Value;
        }

        // Writing the row also says the album's facts were read once.
        public static Task<int> SaveMusicAlbumAsync(this LogicContext ctx, MusicAlbumFactsData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "MusicAlbums" ("WorkId", "AlbumKindId", "SecondaryKindIds", "ReleaseId")
                VALUES
                    (@Id, @AlbumKindId, COALESCE(@SecondaryKindIds, '{}'::smallint[]), @ReleaseId)
                ON CONFLICT ("WorkId") DO UPDATE
                SET
                    "AlbumKindId" = COALESCE(EXCLUDED."AlbumKindId", "MusicAlbums"."AlbumKindId"),
                    "SecondaryKindIds" = COALESCE(@SecondaryKindIds, "MusicAlbums"."SecondaryKindIds"),
                    "ReleaseId" = COALESCE(EXCLUDED."ReleaseId", "MusicAlbums"."ReleaseId");
                """;
            sql.Parameters.Add(data);
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task TouchWorkIdentityAsync(this LogicContext ctx, WorkIdentityData data, CancellationToken ct)
        {
            // A provider entry that is gone waits for the next refresh like any other.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "WorkExternalIdentities" AS identity
                SET
                    "UpdatedAt" = now()
                WHERE
                    identity."WorkId" = @WorkId
                    AND identity."Namespace" = @Namespace;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
