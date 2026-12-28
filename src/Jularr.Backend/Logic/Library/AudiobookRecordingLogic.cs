using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Library
{
    // The recordings as an admin sees and corrects them: whole, never part by part.
    internal static class AudiobookRecordingLogic
    {
        public static Task<IReadOnlyList<AudiobookRecording>> ReadWorkRecordingsAsync(this LogicContext ctx, long workId, CancellationToken ct) =>
            ctx.ReadRecordingsAsync("""asset."WorkId" = @WorkId""", new AudiobookRecordingQueryData(workId: workId), ct);

        public static async Task<AudiobookRecording?> ReadRecordingAsync(this LogicContext ctx, long mediaAssetId, CancellationToken ct) =>
            (await ctx.ReadRecordingsAsync("""asset."Id" = @MediaAssetId""", new AudiobookRecordingQueryData(mediaAssetId: mediaAssetId), ct)).SingleOrDefault();

        // Puts all files of the recording where the admin says and marks it, so that no scan takes that back. Returns the asset it now is.
        public static async Task<long> CorrectAudiobookAsync(this LogicContext ctx, AudiobookRecording recording, long workId, decimal? volumeNumber, EditionFormat format,
            string? languageCode, IReadOnlyList<AudiobookNarratorData> narrators, CancellationToken ct)
        {
            var asset = recording.Asset;
            // The name tells two recordings apart; it only changes with what it is made of.
            var isSameVoice = asset.EditionFormatId == format && recording.Narrators.SequenceEqual(narrators);
            var name = isSameVoice ? asset.EditionName
                : format == EditionFormat.AudioPlay ? asset.Publisher
                : narrators.Count == 0 ? null : string.Join(", ", narrators.Select(narrator => narrator.Name));
            var parts = Numbered(recording.Files).Select(part => new AudiobookPartData(part.File.StoredFileId, part.Number, part.File.PartTitle)).ToArray();
            var assetId = await ctx.SaveAudiobookAsync(new AudiobookData(workId, volumeNumber, format, languageCode, name, asset.EditionTitle, asset.Publisher, asset.ReleaseYear,
                narrators, parts), ct);

            var sql = new SqlStatement();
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
            sql.Parameters.Add(new AudiobookRecordingQueryData(mediaAssetId: assetId));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            return assetId;
        }

        // Each file with a part number of its own: files that are here keep theirs first; a second one of a number, or one without a number, gets a free one behind the highest.
        public static IReadOnlyList<(AudiobookFileRowData File, int Number)> Numbered(IReadOnlyList<AudiobookFileRowData> files)
        {
            var taken = new HashSet<int>();
            var next = files.Max(file => file.PartNumber) ?? 0;
            return [.. files.OrderBy(file => file.IsMissing).ThenBy(file => file.PartNumber is null)
                .Select(file => (File: file, Number: file.PartNumber is { } own && taken.Add(own) ? own : ++next))
                .ToArray()
                .OrderBy(part => part.Number)];
        }

        // A scan saves a recording a person set as it is set, not as the tags say; its files and their order still come from the scan.
        public static async Task<AudiobookData> KeepHandSetAsync(this LogicContext ctx, AudiobookData fromFiles, long handSetFileId, CancellationToken ct)
        {
            var recording = (await ctx.ReadRecordingsAsync("""asset."Id" = (SELECT held."MediaAssetId" FROM "StoredFiles" AS held WHERE held."Id" = @StoredFileId)""",
                new AudiobookRecordingQueryData(storedFileId: handSetFileId), ct)).SingleOrDefault();
            return recording?.Asset is { EditionFormatId: { } format } asset
                ? fromFiles with
                {
                    WorkId = asset.WorkId,
                    VolumeNumber = asset.VolumeNumber,
                    Format = format,
                    LanguageCode = asset.LanguageCode,
                    Name = asset.EditionName,
                    Title = asset.EditionTitle,
                    Publisher = asset.Publisher,
                    ReleaseYear = asset.ReleaseYear,
                    Narrators = recording.Narrators
                }
                : fromFiles;
        }

        private static async Task<IReadOnlyList<AudiobookRecording>> ReadRecordingsAsync(this LogicContext ctx, string filter, AudiobookRecordingQueryData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    asset."Id" AS "MediaAssetId",
                    asset."WorkId",
                    version."WorkEditionId",
                    edition."EditionFormatId",
                    edition."LanguageCode",
                    edition."Name" AS "EditionName",
                    edition."Title" AS "EditionTitle",
                    edition."Publisher",
                    edition."ReleaseYear"::integer AS "ReleaseYear",
                    unit."Number" AS "VolumeNumber",
                    file."Id" AS "StoredFileId",
                    file."PartNumber",
                    file."PartTitle",
                    file."DurationMs",
                    file."SizeBytes",
                    file."QualityKey",
                    file."MissingSince" IS NOT NULL AS "IsMissing"
                FROM
                    "MediaAssets" AS asset
                    JOIN "Works" AS work ON work."Id" = asset."WorkId" AND work."MediaTypeId" = 3
                    JOIN "WorkVersions" AS version ON version."Id" = asset."WorkVersionId"
                    JOIN "WorkEditions" AS edition ON edition."Id" = version."WorkEditionId"
                    LEFT JOIN "WorkUnits" AS unit ON unit."Id" = asset."WorkUnitId"
                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND NOT file."IsSubtitle"
                WHERE
                    asset."MediaAssetTypeId" = 2
                    AND {filter}
                ORDER BY
                    unit."Number" NULLS FIRST,
                    edition."LanguageCode",
                    edition."Name",
                    asset."Id",
                    file."PartNumber" NULLS LAST,
                    file."Id"
                LIMIT 5000;
                """;
            sql.Parameters.Add(data);
            var rows = await ctx.ReadSql.ReadListAsync<AudiobookFileRowData>(sql, ct);

            sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    credit."WorkEditionId",
                    person."Name",
                    credit."Credit"
                FROM
                    "WorkPeople" AS credit
                    JOIN "People" AS person ON person."Id" = credit."PersonId"
                WHERE
                    credit."WorkEditionId" = ANY(@Ids)
                    AND credit."PersonRoleId" = 11
                ORDER BY
                    credit."WorkEditionId",
                    credit."Position"
                LIMIT 5000;
                """;
            sql.Parameters.Add(new AudiobookIdsData([.. rows.Select(row => row.WorkEditionId).Distinct()]));
            var narrators = (await ctx.ReadSql.ReadListAsync<AudiobookNarratorRowData>(sql, ct)).ToLookup(narrator => narrator.WorkEditionId);

            return [.. rows.GroupBy(row => row.MediaAssetId).Select(files => new AudiobookRecording(files.First(),
                [.. narrators[files.First().WorkEditionId].Select(narrator => new AudiobookNarratorData(narrator.Name, narrator.Credit))], [.. files]))];
        }
    }
}
