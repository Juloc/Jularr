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
