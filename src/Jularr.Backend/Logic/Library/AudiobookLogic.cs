using System.Text.Json;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;

namespace Jularr.Backend.Logic.Library
{
    // An audiobook is an edition of the book's work; one asset holds all files of one recording, for the work or one volume.
    internal static class AudiobookLogic
    {
        private const int MaximumNarrators = 50;

        // Saves the recording and returns its asset. Saving the same data again changes nothing.
        public static async Task<long> SaveAudiobookAsync(this LogicContext ctx, AudiobookData data, CancellationToken ct)
        {
            if (data.Format is not (EditionFormat.Audiobook or EditionFormat.AudioPlay))
            {
                throw new DataValidationException(nameof(AudiobookData.Format), "unknown_catalog_value");
            }

            if (data.Parts.Count == 0)
            {
                throw new DataValidationException(nameof(AudiobookData.Parts), "required");
            }

            var fileIds = data.Parts.Select(part => part.StoredFileId).Distinct().Order().ToArray();
            if (fileIds.Length != data.Parts.Count || data.Parts.Select(part => part.PartNumber).Distinct().Count() != data.Parts.Count)
            {
                throw new DataValidationException(nameof(AudiobookData.Parts), "duplicate_id");
            }

            if (data.Parts.Any(part => part.PartNumber < 1))
            {
                throw new DataValidationException(nameof(AudiobookData.Parts), "out_of_range");
            }

            var files = await ctx.LockAudiobookFilesAsync(new AudiobookIdsData(fileIds), ct);
            if (files.Count != fileIds.Length)
            {
                throw new DataValidationException(nameof(AudiobookData.Parts), "unknown_reference");
            }

            if (files.Any(file => file.LibraryRootId != files[0].LibraryRootId || file.MediaTypeId != MediaType.Book
                || LibraryFileTypes.GetAssetType(file.RelativePath) != MediaAssetType.Audio))
            {
                throw new DataValidationException(nameof(AudiobookData.Parts), "invalid_file_type");
            }

            var workId = await ctx.LockWorkAsync(new WorkLookupData(data.WorkId, MediaType.Book), ct);
            var editionId = await ctx.SaveAudiobookEditionAsync(new AudiobookEditionData(workId, Text(data.Name, 200), Text(data.LanguageCode, 3), data.Format,
                Text(data.Title, 500), Text(data.Publisher, 300), data.ReleaseYear), ct);
            long? unitId = data.VolumeNumber is { } volume ? await ctx.EnsureWorkUnitAsync(new WorkUnitData(workId, null, WorkUnitType.Volume, volume), ct) : null;

            // The asset the files already have here stays; else one is made as for a single file.
            var earlierIds = files.Where(file => file.MediaAssetId is not null).Select(file => file.MediaAssetId!.Value).Distinct().Order().ToArray();
            var earlier = await ctx.LockEarlierAssetsAsync(new AudiobookIdsData(earlierIds), ct);
            var isProtected = earlier.Any(asset => asset.IsProtected);
            var assetId = earlier.FirstOrDefault(asset => asset.WorkEditionId == editionId && asset.WorkUnitId == unitId)?.Id
                ?? (await ctx.CreateMediaAssetAsync(new MediaAssetCreationData(workId, editionId, unitId, MediaAssetType.Audio, isProtected), ct)).Id;

            var parts = data.Parts.Select(part => new { part.StoredFileId, part.PartNumber, PartTitle = Text(part.PartTitle, 256) });
            await ctx.SaveAudiobookPartsAsync(new AudiobookPartsData(assetId, JsonSerializer.Serialize(parts)), isProtected, earlierIds, fileIds, ct);

            var narrators = data.Narrators.Select(narrator => (Name: Text(narrator.Name, 300), Credit: Text(narrator.Credit, 300)))
                .Where(narrator => narrator.Name is not null)
                .Take(MaximumNarrators)
                .Select((narrator, index) => new { Position = index + 1, narrator.Name, narrator.Credit });
            await ctx.SaveNarratorsAsync(new AudiobookNarratorsData(workId, editionId, JsonSerializer.Serialize(narrators)), ct);
            await ctx.FollowAudiobookAsync(earlier, workId, editionId, unitId, ct);
            return assetId;
        }

        // What the library saves of a grouped recording: the scan and an import name its edition alike.
        public static AudiobookData DataOf(Audiobook book, long workId, decimal? volumeNumber)
        {
            var narrators = book.FirstPartNarrators.Select(narrator => narrator.Name).ToArray();
            return new AudiobookData(workId, volumeNumber, book.IsAudioPlay ? EditionFormat.AudioPlay : EditionFormat.Audiobook, book.LanguageCode,
                book.IsAudioPlay ? book.Publisher : narrators.Length == 0 ? null : string.Join(", ", narrators), null, book.Publisher,
                book.Year is >= 1400 ? book.Year : null,
                [.. book.Narrators.Select(narrator => new AudiobookNarratorData(narrator.Name, narrator.Credit))],
                [.. book.Parts.Select(part => new AudiobookPartData(part.StoredFileId, part.PartNumber, part.PartTitle))]);
        }

        private static string? Text(string? value, int length) => string.IsNullOrWhiteSpace(value) ? null : TextLimit.Cut(value.Trim(), length);

        private static Task<IReadOnlyList<StoredFileLockData>> LockAudiobookFilesAsync(this LogicContext ctx, AudiobookIdsData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."Id",
                    file."LibraryRootId",
                    file."RelativePath",
                    file."MediaAssetId",
                    root."MediaTypeId",
                    root."MediaSubtypeId"
                FROM
                    "StoredFiles" AS file
                    JOIN "LibraryRoots" AS root ON root."Id" = file."LibraryRootId"
                WHERE
                    file."Id" = ANY(@Ids)
                ORDER BY
                    file."Id"
                FOR UPDATE OF file;
                """;
            sql.Parameters.Add(data);
            return ctx.Sql.ReadListAsync<StoredFileLockData>(sql, ct);
        }

        // An edition is found again by name, language and format; what the files say now replaces the old, what they leave out stays.
        private static async Task<long> SaveAudiobookEditionAsync(this LogicContext ctx, AudiobookEditionData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "WorkEditions" AS edition ("WorkId", "Name", "LanguageCode", "EditionFormatId", "Title", "Publisher", "ReleaseYear")
                VALUES
                    (@WorkId, @Name, @LanguageCode, @EditionFormatId, @Title, @Publisher, @ReleaseYear)
                ON CONFLICT ("WorkId", "Name", "LanguageCode", "EditionFormatId") DO UPDATE
                SET
                    "Title" = COALESCE(EXCLUDED."Title", edition."Title"),
                    "Publisher" = COALESCE(EXCLUDED."Publisher", edition."Publisher"),
                    "ReleaseYear" = COALESCE(EXCLUDED."ReleaseYear", edition."ReleaseYear")
                RETURNING
                    "Id";
                """;
            sql.Parameters.Add(data);
            return (await ctx.ReadRequiredAsync<WorkIdData>(sql, ct)).Id;
        }

        private static Task<IReadOnlyList<AudiobookEarlierAssetData>> LockEarlierAssetsAsync(this LogicContext ctx, AudiobookIdsData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    asset."Id",
                    version."WorkEditionId",
                    asset."WorkUnitId",
                    asset."IsProtected"
                FROM
                    "MediaAssets" AS asset
                    JOIN "WorkVersions" AS version ON version."Id" = asset."WorkVersionId"
                WHERE
                    asset."Id" = ANY(@Ids)
                ORDER BY
                    asset."Id"
                FOR UPDATE OF asset;
                """;
            sql.Parameters.Add(data);
            return ctx.Sql.ReadListAsync<AudiobookEarlierAssetData>(sql, ct);
        }

        // The files move to the asset with their part, subtitles and playback sessions; assets left without files go.
        private static async Task SaveAudiobookPartsAsync(this LogicContext ctx, AudiobookPartsData data, bool isProtected, long[] earlierIds, long[] fileIds, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH part AS (
                    SELECT
                        item."StoredFileId",
                        item."PartNumber",
                        item."PartTitle",
                        file."LibraryRootId",
                        regexp_replace(file."RelativePath", '\.[^./]*$', '.') AS "Stem"
                    FROM
                        jsonb_to_recordset(@Parts::jsonb) AS item ("StoredFileId" bigint, "PartNumber" integer, "PartTitle" text)
                        JOIN "StoredFiles" AS file ON file."Id" = item."StoredFileId"
                ), subtitles AS (
                    UPDATE
                        "StoredFiles" AS file
                    SET
                        "MediaAssetId" = @MediaAssetId
                    FROM
                        part
                    WHERE
                        file."LibraryRootId" = part."LibraryRootId"
                        AND file."IsSubtitle"
                        AND left(file."RelativePath", length(part."Stem")) = part."Stem"
                )
                UPDATE
                    "StoredFiles" AS file
                SET
                    "MediaAssetId" = @MediaAssetId,
                    "PartNumber" = part."PartNumber",
                    "PartTitle" = part."PartTitle",
                    "TagsCheckedAt" = COALESCE(file."TagsCheckedAt", now())
                FROM
                    part
                WHERE
                    file."Id" = part."StoredFileId";
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "PlaybackSessions"
                SET
                    "MediaAssetId" = @MediaAssetId
                WHERE
                    "StoredFileId" = ANY(@Ids)
                    AND "MediaAssetId" <> @MediaAssetId;
                """;
            sql.Parameters.Add(new AudiobookIdsData(fileIds));
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "MediaAssets" AS asset
                WHERE
                    asset."Id" = ANY(@Ids)
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "StoredFiles" AS file
                        WHERE
                            file."MediaAssetId" = asset."Id"
                    );
                """;
            sql.Parameters.Add(new AudiobookIdsData(earlierIds));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            if (isProtected)
            {
                sql = new SqlStatement();
                sql.Statement =
                    """
                    UPDATE
                        "MediaAssets"
                    SET
                        "IsProtected" = TRUE
                    WHERE
                        "Id" = @MediaAssetId
                        AND NOT "IsProtected";
                    """;
                sql.Parameters.Add(data);
                await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            }
        }

        // The narrators replace the edition's. A person this work already credits by the same name is that person; rows keep their place.
        private static async Task SaveNarratorsAsync(this LogicContext ctx, AudiobookNarratorsData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    COALESCE(array_agg(DISTINCT credit."PersonId"), '{}') AS "Ids"
                FROM
                    "WorkPeople" AS credit
                WHERE
                    credit."WorkEditionId" = @WorkEditionId
                    AND credit."PersonRoleId" = 11;
                """;
            sql.Parameters.Add(data);
            var before = await ctx.ReadRequiredAsync<AudiobookIdsData>(sql, ct);

            sql = new SqlStatement();
            sql.Statement =
                """
                WITH incoming AS (
                    SELECT
                        item."Position",
                        item."Name",
                        item."Credit"
                    FROM
                        jsonb_to_recordset(@Narrators::jsonb) AS item ("Position" smallint, "Name" text, "Credit" text)
                ), known AS (
                    SELECT DISTINCT ON (person."Name")
                        person."Name",
                        person."Id" AS "PersonId"
                    FROM
                        "WorkPeople" AS credit
                        JOIN "People" AS person ON person."Id" = credit."PersonId"
                    WHERE
                        credit."WorkId" = @WorkId
                        AND person."Name" IN (SELECT incoming."Name" FROM incoming)
                    ORDER BY
                        person."Name",
                        person."Id"
                ), fresh AS (
                    SELECT
                        names."Name",
                        nextval(pg_get_serial_sequence('"People"', 'Id')) AS "PersonId"
                    FROM (
                        SELECT DISTINCT
                            incoming."Name"
                        FROM
                            incoming
                        WHERE
                            NOT EXISTS (SELECT 1 FROM known WHERE known."Name" = incoming."Name")
                    ) AS names
                ), inserted AS (
                    INSERT INTO
                        "People" ("Id", "Name")
                    SELECT
                        fresh."PersonId",
                        fresh."Name"
                    FROM
                        fresh
                )
                INSERT INTO
                    "WorkPeople" ("WorkId", "WorkEditionId", "PersonId", "PersonRoleId", "Position", "Credit")
                SELECT
                    @WorkId,
                    @WorkEditionId,
                    named."PersonId",
                    11,
                    incoming."Position",
                    incoming."Credit"
                FROM
                    incoming
                    JOIN (SELECT * FROM known UNION ALL SELECT * FROM fresh) AS named ON named."Name" = incoming."Name"
                ON CONFLICT ("WorkId", "WorkUnitId", "WorkEditionId", "PersonRoleId", "Position") DO UPDATE
                SET
                    "PersonId" = EXCLUDED."PersonId",
                    "Credit" = EXCLUDED."Credit";

                DELETE FROM
                    "WorkPeople"
                WHERE
                    "WorkEditionId" = @WorkEditionId
                    AND "PersonRoleId" = 11
                    AND "Position" > jsonb_array_length(@Narrators::jsonb);
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            await ctx.DeleteUncreditedPeopleAsync(before, ct);
        }

        // People nobody credits any more and no catalog knows go.
        internal static async Task DeleteUncreditedPeopleAsync(this LogicContext ctx, AudiobookIdsData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "People" AS person
                WHERE
                    person."Id" = ANY(@Ids)
                    AND NOT EXISTS (SELECT 1 FROM "PersonExternalIdentities" AS identity WHERE identity."PersonId" = person."Id")
                    AND NOT EXISTS (SELECT 1 FROM "WorkPeople" AS credit WHERE credit."PersonId" = person."Id");
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
