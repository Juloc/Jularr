using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Logic.Reading;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Media
{
    // Provider images kept on disk: which ones are still to fetch, and what a fetch changes.
    internal static class WorkCoverLogic
    {
        // One Work's poster and backdrop facts that still name a provider; a failed address waits a day.
        public static Task<IReadOnlyList<WorkCoverTargetData>> ReadPendingCoversAsync(this LogicContext ctx, WorkCoverQueryData query, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    fact."WorkId",
                    CASE fact."FactKey" WHEN 'Poster' THEN 1 ELSE 2 END::smallint AS "CoverKindId",
                    NULL::bigint AS "WorkUnitId",
                    fact."Value" AS "SourceUrl"
                FROM
                    "WorkMetadataFacts" AS fact
                WHERE
                    fact."WorkId" = @WorkId
                    AND fact."FactKey" IN ('Poster', 'Backdrop')
                    AND fact."Value" ~ '^https?://'
                    AND length(fact."Value") <= 500
                    AND fact."Id" = (
                        SELECT
                            effective."Id"
                        FROM
                            "WorkMetadataFacts" AS effective
                        WHERE
                            effective."WorkId" = fact."WorkId"
                            AND effective."FactKey" = fact."FactKey"
                        ORDER BY
                            effective."IsManual" DESC,
                            effective."Id"
                        LIMIT 1
                    )
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkCovers" AS cover
                        WHERE
                            cover."WorkId" = fact."WorkId"
                            AND cover."WorkUnitId" IS NULL
                            AND cover."CoverKindId" = CASE fact."FactKey" WHEN 'Poster' THEN 1 ELSE 2 END
                            AND cover."SourceUrl" = fact."Value"
                            AND (cover."StoredAt" IS NOT NULL OR cover."FailedAt" > now() - interval '1 day')
                    )
                ORDER BY
                    fact."FactKey"
                LIMIT @Limit;
                """;
            sql.Parameters.Add(query);
            return ctx.ReadSql.ReadListAsync<WorkCoverTargetData>(sql, ct);
        }

        // The next poster and backdrop facts that name a provider's address, after the last one looked at. The window is bounded, so a library with many
        // addresses that failed today is walked in short statements; each says whether it is still to fetch (the Work's effective fact, not stored, not failed within a day).
        public static Task<IReadOnlyList<WorkCoverCandidateData>> ReadCoverFactWindowAsync(this LogicContext ctx, WorkCoverWindowData window, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    fact."Id" AS "CandidateId",
                    fact."WorkId",
                    CASE fact."FactKey" WHEN 'Poster' THEN 1 ELSE 2 END::smallint AS "CoverKindId",
                    NULL::bigint AS "WorkUnitId",
                    CASE
                        WHEN length(fact."Value") <= 500
                            AND fact."Id" = (
                                SELECT
                                    effective."Id"
                                FROM
                                    "WorkMetadataFacts" AS effective
                                WHERE
                                    effective."WorkId" = fact."WorkId"
                                    AND effective."FactKey" = fact."FactKey"
                                ORDER BY
                                    effective."IsManual" DESC,
                                    effective."Id"
                                LIMIT 1
                            )
                            AND NOT EXISTS (
                                SELECT
                                    1
                                FROM
                                    "WorkCovers" AS cover
                                WHERE
                                    cover."WorkId" = fact."WorkId"
                                    AND cover."WorkUnitId" IS NULL
                                    AND cover."CoverKindId" = CASE fact."FactKey" WHEN 'Poster' THEN 1 ELSE 2 END
                                    AND cover."SourceUrl" = fact."Value"
                                    AND (cover."StoredAt" IS NOT NULL OR cover."FailedAt" > now() - interval '1 day')
                            )
                        THEN fact."Value"
                    END AS "PendingUrl"
                FROM
                    "WorkMetadataFacts" AS fact
                WHERE
                    fact."FactKey" IN ('Poster', 'Backdrop')
                    AND fact."Value" ~ '^https?://'
                    AND fact."Id" > @After
                ORDER BY
                    fact."Id"
                LIMIT @Window;
                """;
            sql.Parameters.Add(window);
            return ctx.ReadSql.ReadListAsync<WorkCoverCandidateData>(sql, ct);
        }

        // The next season and episode images that name a provider's address, after the last one looked at; as bounded as the facts' window.
        public static Task<IReadOnlyList<WorkCoverCandidateData>> ReadCoverUnitWindowAsync(this LogicContext ctx, WorkCoverWindowData window, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    unit."Id" AS "CandidateId",
                    unit."WorkId",
                    3::smallint AS "CoverKindId",
                    unit."Id" AS "WorkUnitId",
                    CASE
                        WHEN length(unit."ImageUrl") <= 500
                            AND NOT EXISTS (
                                SELECT
                                    1
                                FROM
                                    "WorkCovers" AS cover
                                WHERE
                                    cover."WorkId" = unit."WorkId"
                                    AND cover."WorkUnitId" = unit."Id"
                                    AND cover."CoverKindId" = 3
                                    AND cover."SourceUrl" = unit."ImageUrl"
                                    AND (cover."StoredAt" IS NOT NULL OR cover."FailedAt" > now() - interval '1 day')
                            )
                        THEN unit."ImageUrl"
                    END AS "PendingUrl"
                FROM
                    "WorkUnits" AS unit
                WHERE
                    unit."ImageUrl" ~ '^https?://'
                    AND unit."Id" > @After
                ORDER BY
                    unit."Id"
                LIMIT @Window;
                """;
            sql.Parameters.Add(window);
            return ctx.ReadSql.ReadListAsync<WorkCoverCandidateData>(sql, ct);
        }

        // The stored file becomes what the facts and the unit show; the provider's address stays here to recognise an unchanged one.
        public static async Task SaveWorkCoverAsync(this LogicContext ctx, WorkCoverStoredData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH saved AS (
                    INSERT INTO
                        "WorkCovers" ("WorkId", "WorkUnitId", "CoverKindId", "SourceUrl", "ContentType", "Version", "LocalUrl", "StoredAt", "FailedAt", "FormatId")
                    VALUES
                        (@WorkId, @WorkUnitId, @CoverKindId, @SourceUrl, @ContentType, @Version, @LocalUrl, now(), NULL, @FormatId)
                    ON CONFLICT ("WorkId", "CoverKindId", "WorkUnitId") DO UPDATE
                    SET
                        "SourceUrl" = EXCLUDED."SourceUrl",
                        "ContentType" = EXCLUDED."ContentType",
                        "Version" = EXCLUDED."Version",
                        "LocalUrl" = EXCLUDED."LocalUrl",
                        "StoredAt" = now(),
                        "FailedAt" = NULL,
                        "FormatId" = EXCLUDED."FormatId"
                    RETURNING
                        "Id"
                ), facts AS (
                    UPDATE
                        "WorkMetadataFacts" AS fact
                    SET
                        "Value" = @LocalUrl,
                        "UpdatedAt" = now()
                    WHERE
                        @CoverKindId IN (1, 2)
                        AND fact."WorkId" = @WorkId
                        AND fact."FactKey" = CASE @CoverKindId WHEN 1 THEN 'Poster' ELSE 'Backdrop' END
                        AND fact."Value" = @SourceUrl
                    RETURNING
                        fact."Id"
                )
                UPDATE
                    "WorkUnits" AS unit
                SET
                    "ImageUrl" = @LocalUrl
                WHERE
                    @CoverKindId = 3
                    AND unit."Id" = @WorkUnitId
                    AND unit."WorkId" = @WorkId
                    AND unit."ImageUrl" = @SourceUrl;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The Works of the library whose books carry a cover in their own file: books with a readable EPUB or comic archive and no poster at all, not tried within a week.
        // It starts from the library's book files, never from every book the catalogs know.
        public static Task<IReadOnlyList<ReadingSourceData>> ReadFileCoverTargetsAsync(this LogicContext ctx, WorkCoverQueryData query, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    work."Id" AS "WorkId",
                    work."CanonicalTitle" AS "Title",
                    file."Id" AS "StoredFileId",
                    file."RelativePath",
                    file."SizeBytes",
                    file."ModifiedAt",
                    FALSE AS "IsMissing",
                    root."RelativePath" AS "RootRelativePath",
                    mount."Id" AS "StorageMountId",
                    NULL::bigint AS "DocumentId",
                    FALSE AS "IsCached"
                FROM
                    "Works" AS work
                    JOIN LATERAL (
                        SELECT
                            candidate."Id",
                            candidate."LibraryRootId",
                            candidate."RelativePath",
                            candidate."SizeBytes",
                            candidate."ModifiedAt"
                        FROM
                            "MediaAssets" AS asset
                            JOIN "ReadableStoredFiles" AS candidate ON candidate."MediaAssetId" = asset."Id"
                        WHERE
                            asset."WorkId" = work."Id"
                            AND asset."MediaAssetTypeId" IN (3, 4)
                            AND candidate."MissingSince" IS NULL
                            AND NOT candidate."IsDerived"
                            AND candidate."RelativePath" ~* '\.(epub|cbz)$'
                        ORDER BY
                            candidate."RelativePath",
                            candidate."Id"
                        LIMIT 1
                    ) AS file ON TRUE
                    JOIN "LibraryRoots" AS root ON root."Id" = file."LibraryRootId"
                    JOIN "StorageMounts" AS mount ON mount."Id" = root."StorageMountId"
                WHERE
                    work."Id" IN (
                        SELECT
                            book."WorkId"
                        FROM
                            "MediaAssets" AS book
                        WHERE
                            book."MediaAssetTypeId" IN (3, 4)
                    )
                    AND work."MediaTypeId" = 3
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkMetadataFacts" AS fact
                        WHERE
                            fact."WorkId" = work."Id"
                            AND fact."FactKey" = 'Poster'
                    )
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkCovers" AS cover
                        WHERE
                            cover."WorkId" = work."Id"
                            AND cover."WorkUnitId" IS NULL
                            AND cover."CoverKindId" = 1
                            AND cover."FailedAt" > now() - interval '7 days'
                    )
                ORDER BY
                    work."Id"
                LIMIT @Limit;
                """;
            sql.Parameters.Add(query);
            return ctx.ReadSql.ReadListAsync<ReadingSourceData>(sql, ct);
        }

        // The poster fact of a Work without one, given to the provider that names its kind (an album's MusicBrainz, a manga's, a light novel's AniList, else Open Library), so that provider's
        // next refresh replaces it; the address it carries is the marker that SaveWorkCoverAsync turns into the stored file's. An album whose Cover Art Archive address failed has that fact
        // already: its address is moved to the marker, so the stored file takes its place and the failed address is not asked again.
        public static async Task SavePosterFromFileAsync(this LogicContext ctx, WorkCoverTargetData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH moved AS (
                    UPDATE
                        "WorkMetadataFacts" AS fact
                    SET
                        "Value" = @SourceUrl,
                        "UpdatedAt" = now()
                    WHERE
                        fact."WorkId" = @WorkId
                        AND fact."FactKey" = 'Poster'
                        AND NOT fact."IsManual"
                        AND fact."Value" ~ '^https?://'
                        AND EXISTS (
                            SELECT
                                1
                            FROM
                                "WorkCovers" AS cover
                            WHERE
                                cover."WorkId" = fact."WorkId"
                                AND cover."WorkUnitId" IS NULL
                                AND cover."CoverKindId" = 1
                                AND cover."SourceUrl" = fact."Value"
                                AND cover."StoredAt" IS NULL
                                AND cover."FailedAt" IS NOT NULL
                        )
                    RETURNING
                        fact."Id"
                )
                INSERT INTO
                    "WorkMetadataFacts" ("WorkId", "FactKey", "UiLocaleId", "Value", "ProviderId")
                SELECT
                    work."Id",
                    'Poster',
                    NULL,
                    @SourceUrl,
                    provider."Id"
                FROM
                    "Works" AS work
                    JOIN "Providers" AS provider ON provider."Key" = CASE WHEN work."MediaTypeId" = 6 THEN 'musicbrainz' WHEN work."MediaSubtypeId" IN (2, 3) THEN 'anilist' ELSE 'openlibrary' END
                WHERE
                    work."Id" = @WorkId
                    AND NOT EXISTS (SELECT 1 FROM "WorkMetadataFacts" AS existing WHERE existing."WorkId" = work."Id" AND existing."FactKey" = 'Poster')
                ON CONFLICT DO NOTHING;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The albums of the library whose audio files carry a picture: albums with a readable file and no poster that is kept or still to be fetched. An album whose provider names no poster, or
        // whose named one failed, qualifies; one tried within a week does not. It starts from the library's audio files, never from every album the catalogs know.
        public static Task<IReadOnlyList<ReadingSourceData>> ReadAlbumFileCoverTargetsAsync(this LogicContext ctx, WorkCoverQueryData query, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    work."Id" AS "WorkId",
                    work."CanonicalTitle" AS "Title",
                    file."Id" AS "StoredFileId",
                    file."RelativePath",
                    file."SizeBytes",
                    file."ModifiedAt",
                    FALSE AS "IsMissing",
                    root."RelativePath" AS "RootRelativePath",
                    mount."Id" AS "StorageMountId",
                    NULL::bigint AS "DocumentId",
                    FALSE AS "IsCached"
                FROM
                    "Works" AS work
                    JOIN LATERAL (
                        SELECT
                            candidate."Id",
                            candidate."LibraryRootId",
                            candidate."RelativePath",
                            candidate."SizeBytes",
                            candidate."ModifiedAt"
                        FROM
                            "MediaAssets" AS asset
                            JOIN "StoredFiles" AS candidate ON candidate."MediaAssetId" = asset."Id"
                        WHERE
                            asset."WorkId" = work."Id"
                            AND asset."MediaAssetTypeId" = 2
                            AND candidate."MissingSince" IS NULL
                            AND NOT candidate."IsSubtitle"
                        ORDER BY
                            candidate."RelativePath",
                            candidate."Id"
                        LIMIT 1
                    ) AS file ON TRUE
                    JOIN "LibraryRoots" AS root ON root."Id" = file."LibraryRootId"
                    JOIN "StorageMounts" AS mount ON mount."Id" = root."StorageMountId"
                WHERE
                    work."MediaTypeId" = 6
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkCovers" AS cover
                        WHERE
                            cover."WorkId" = work."Id"
                            AND cover."WorkUnitId" IS NULL
                            AND cover."CoverKindId" = 1
                            AND (cover."StoredAt" IS NOT NULL OR cover."FileTriedAt" > now() - interval '7 days')
                    )
                    AND (
                        NOT EXISTS (
                            SELECT
                                1
                            FROM
                                "WorkMetadataFacts" AS fact
                            WHERE
                                fact."WorkId" = work."Id"
                                AND fact."FactKey" = 'Poster'
                        )
                        OR EXISTS (
                            SELECT
                                1
                            FROM
                                "WorkMetadataFacts" AS fact
                                JOIN "WorkCovers" AS failed ON failed."WorkId" = fact."WorkId" AND failed."WorkUnitId" IS NULL AND failed."CoverKindId" = 1
                                    AND failed."SourceUrl" = fact."Value" AND failed."StoredAt" IS NULL AND failed."FailedAt" IS NOT NULL
                            WHERE
                                fact."WorkId" = work."Id"
                                AND fact."FactKey" = 'Poster'
                                AND NOT fact."IsManual"
                        )
                    )
                ORDER BY
                    work."Id"
                LIMIT @Limit;
                """;
            sql.Parameters.Add(query);
            return ctx.ReadSql.ReadListAsync<ReadingSourceData>(sql, ct);
        }

        // An album the files of which carry no picture is not asked again for a week; the failed provider address it may have stays as it is.
        public static async Task SaveAlbumFileCoverTriedAsync(this LogicContext ctx, WorkCoverTargetData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "WorkCovers" ("WorkId", "WorkUnitId", "CoverKindId", "SourceUrl", "FailedAt", "FileTriedAt")
                VALUES
                    (@WorkId, @WorkUnitId, @CoverKindId, @SourceUrl, now(), now())
                ON CONFLICT ("WorkId", "CoverKindId", "WorkUnitId") DO UPDATE
                SET
                    "FileTriedAt" = now();
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // A failed fetch forgets the older file's address, so it is never shown for the new one.
        public static async Task SaveWorkCoverFailureAsync(this LogicContext ctx, WorkCoverTargetData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "WorkCovers" ("WorkId", "WorkUnitId", "CoverKindId", "SourceUrl", "FailedAt")
                VALUES
                    (@WorkId, @WorkUnitId, @CoverKindId, @SourceUrl, now())
                ON CONFLICT ("WorkId", "CoverKindId", "WorkUnitId") DO UPDATE
                SET
                    "SourceUrl" = EXCLUDED."SourceUrl",
                    "ContentType" = NULL,
                    "Version" = NULL,
                    "LocalUrl" = NULL,
                    "StoredAt" = NULL,
                    "FailedAt" = now(),
                    "FormatId" = NULL;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The provider images Discover shows before anybody scrolls: the posters of the first titles of every kept list, of the catalogs held whole and of every profile's own rows, and the backdrops the banner may take.
        // Titles whose poster is stored with their Work need nothing.
        public static Task<IReadOnlyList<DiscoverImageData>> ReadDiscoverImagesAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH listed AS MATERIALIZED (
                    SELECT
                        shown."WorkId",
                        min(shown."Place") AS "Place"
                    FROM (
                        SELECT item."WorkId", item."Position" AS "Place"
                        FROM "ExternalWorkFeeds" AS feed
                            JOIN "ExternalWorkFeedItems" AS item ON item."FeedId" = feed."Id" AND item."Position" <= 24
                        WHERE feed."Page" = 1 AND feed."SourceValue" IS NULL
                        UNION ALL
                        SELECT trending."Id", trending."TrendingRank"::integer FROM "Works" AS trending WHERE trending."CatalogNamespace" IS NOT NULL AND trending."TrendingRank" <= 24
                        UNION ALL
                        SELECT own."WorkId", own."Place"::integer FROM "ProfileTasteTitles" AS own WHERE own."GenreRank" = 0 AND own."Place" <= 24
                    ) AS shown
                    GROUP BY
                        shown."WorkId"
                )
                SELECT
                    image."Url",
                    image."Width"
                FROM
                    listed
                    JOIN "Works" AS work ON work."Id" = listed."WorkId" AND NOT work."IsAdult"
                    CROSS JOIN LATERAL (VALUES (work."ImageUrl", 500, 24), (work."BackdropUrl", 1280, 8)) AS image ("Url", "Width", "Places")
                WHERE
                    image."Url" LIKE 'https://%'
                    AND length(image."Url") <= 500
                    AND listed."Place" <= image."Places"
                    AND NOT EXISTS (
                        SELECT 1 FROM "WorkCovers" AS cover
                        WHERE cover."WorkId" = work."Id" AND cover."WorkUnitId" IS NULL AND cover."CoverKindId" = CASE image."Width" WHEN 500 THEN 1 ELSE 2 END AND cover."StoredAt" IS NOT NULL
                    )
                ORDER BY
                    listed."Place",
                    work."Id",
                    image."Width"
                LIMIT 2000;
                """;
            return ctx.ReadSql.ReadListAsync<DiscoverImageData>(sql, ct);
        }

        public static Task<CoverCacheSettingsData> ReadCoverCacheSettingsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    settings."KeepDays"::integer AS "KeepDays",
                    settings."MaximumMegabytes",
                    settings."FormatId",
                    settings."Version"
                FROM
                    "CoverCacheSettings" AS settings;
                """;
            return ctx.ReadSql.ReadRequiredAsync<CoverCacheSettingsData>(sql, ct);
        }

        // The Owner's choices replace the old ones, if nobody changed them in between.
        public static async Task UpdateCoverCacheSettingsAsync(this LogicContext ctx, CoverCacheSettingsData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "CoverCacheSettings" AS settings
                SET
                    "KeepDays" = @KeepDays,
                    "MaximumMegabytes" = @MaximumMegabytes,
                    "FormatId" = @FormatId,
                    "Version" = settings."Version" + 1,
                    "UpdatedAt" = now()
                WHERE
                    settings."Version" = @Version;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) != 1)
            {
                throw new DataValidationException(nameof(data.Version), "invalid_transition");
            }
        }

        // Stored covers whose widths are not kept in this format yet, oldest first; one the backfill has not seen is always among them.
        public static async Task<IReadOnlyList<WorkCoverConvertData>> ReadCoversToConvertAsync(this LogicContext ctx, WorkCoverConvertQueryData query, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    cover."WorkId",
                    cover."CoverKindId",
                    cover."WorkUnitId",
                    cover."ContentType",
                    cover."Version"
                FROM
                    "WorkCovers" AS cover
                WHERE
                    cover."StoredAt" IS NOT NULL
                    AND cover."FormatId" IS DISTINCT FROM @FormatId
                ORDER BY
                    cover."Id"
                LIMIT @Limit;
                """;
            sql.Parameters.Add(query);
            return await ctx.ReadSql.ReadListAsync<WorkCoverConvertData>(sql, ct);
        }

        // The widths were made in this format; a cover that was stored again in the meantime keeps what its own store wrote.
        public static async Task SaveWorkCoverFormatAsync(this LogicContext ctx, WorkCoverFormatData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "WorkCovers" AS cover
                SET
                    "FormatId" = @FormatId
                WHERE
                    cover."WorkId" = @WorkId
                    AND cover."CoverKindId" = @CoverKindId
                    AND cover."WorkUnitId" IS NOT DISTINCT FROM @WorkUnitId
                    AND cover."Version" = @Version;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Every stored cover of these Works, to find the files nobody refers to.
        public static async Task<IReadOnlyList<WorkCoverRefData>> ReadStoredCoversAsync(this LogicContext ctx, WorkCoverWorkIdsData works, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    cover."WorkId",
                    cover."CoverKindId",
                    cover."WorkUnitId"
                FROM
                    "WorkCovers" AS cover
                WHERE
                    cover."WorkId" = ANY(@WorkIds)
                    AND cover."StoredAt" IS NOT NULL;
                """;
            sql.Parameters.Add(works);
            return await ctx.ReadSql.ReadListAsync<WorkCoverRefData>(sql, ct);
        }
    }
}
