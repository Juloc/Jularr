using System.Text.Json;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;

namespace Jularr.Backend.Logic.Acquisition
{
    internal static class StoredFileFormatLogic
    {
        // A small bounded pass. Changed conditions or file/work evidence invalidate matches through version/evidence equality, without rescanning files.
        public static async Task<int> RefreshStoredFileFormatsAsync(this LogicContext ctx, CancellationToken ct)
        {
            var languageCount = await RefreshLanguagesAsync(ctx, ct);
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT evidence."StoredFileId", format."Id" AS "CustomFormatId", format."Version" AS "FormatVersion",
                    format."Name", format."Conditions"::text AS "Conditions", evidence."Evidence"::text AS "Evidence"
                FROM "StoredFileFormatEvidence" AS evidence
                    JOIN "WorkAcquisitionKinds" AS kind ON kind."WorkId" = evidence."WorkId"
                    CROSS JOIN "CustomFormats" AS format
                    LEFT JOIN "StoredFileCustomFormats" AS evaluated ON evaluated."StoredFileId" = evidence."StoredFileId" AND evaluated."CustomFormatId" = format."Id"
                WHERE EXISTS (SELECT 1 FROM "WantedItems" AS wanted WHERE wanted."WorkId" = evidence."WorkId")
                    AND EXISTS (
                        SELECT 1 FROM "AcquisitionProfileMediaKinds" AS applies
                            JOIN "AcquisitionProfiles" AS profile ON profile."Id" = applies."AcquisitionProfileId"
                            CROSS JOIN LATERAL jsonb_array_elements(coalesce(profile."Definition" -> 'FormatScores', '[]'::jsonb)) AS score
                        WHERE applies."AcquisitionMediaKindId" = kind."AcquisitionMediaKindId" AND (score ->> 'FormatId')::bigint = format."Id"
                    )
                    AND (evaluated."FormatVersion" IS DISTINCT FROM format."Version"
                        OR evaluated."Evidence" IS DISTINCT FROM evidence."Evidence")
                ORDER BY evidence."StoredFileId", format."Id"
                LIMIT 100;
                """;
            var pending = await ctx.ReadSql.ReadListAsync<StoredFileFormatEvaluationData>(sql, ct);
            if (pending.Count == 0) return languageCount;
            var matches = pending.Select(row =>
            {
                var format = new CustomFormat(row.CustomFormatId, row.Name, false,
                    JsonSerializer.Deserialize<FormatCondition[]>(row.Conditions, AcquisitionSelectionLogic.DefinitionOptions)!);
                var facts = JsonSerializer.Deserialize<StoredReleaseEvidence>(row.Evidence)!;
                var candidate = Candidate(facts);
                var matches = false;
                var valid = candidate is null || CustomFormatMatcher.TryMatch(format, candidate, new FormatContext(facts.Movie, facts.OriginalLanguage, facts.Year), out matches);
                return new StoredFileFormatMatch(row.StoredFileId, row.CustomFormatId, row.FormatVersion, row.Evidence, matches, valid);
            }).ToArray();
            sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO "StoredFileCustomFormats" ("StoredFileId", "CustomFormatId", "FormatVersion", "Evidence", "Matches", "IsValid")
                SELECT row."StoredFileId", row."CustomFormatId", row."FormatVersion", row."Evidence"::jsonb, row."Matches", row."IsValid"
                FROM jsonb_to_recordset(@Rows::jsonb) AS row("StoredFileId" bigint, "CustomFormatId" bigint, "FormatVersion" bigint, "Evidence" text, "Matches" boolean, "IsValid" boolean)
                    JOIN "StoredFiles" AS file ON file."Id" = row."StoredFileId"
                    JOIN "CustomFormats" AS format ON format."Id" = row."CustomFormatId" AND format."Version" = row."FormatVersion"
                ON CONFLICT ("StoredFileId", "CustomFormatId") DO UPDATE
                SET "FormatVersion" = EXCLUDED."FormatVersion", "Evidence" = EXCLUDED."Evidence", "Matches" = EXCLUDED."Matches", "IsValid" = EXCLUDED."IsValid";
                """;
            sql.Parameters.Add(new StoredFileEvidenceBatchData(JsonSerializer.Serialize(matches)));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            return languageCount + pending.Count;
        }

        private static async Task<int> RefreshLanguagesAsync(LogicContext ctx, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT evidence."StoredFileId", evidence."LanguageEvidence"::text AS "Evidence"
                FROM "StoredFileFormatEvidence" AS evidence
                    JOIN "StoredFiles" AS file ON file."Id" = evidence."StoredFileId"
                WHERE evidence."MediaTypeId" IN (1, 2, 3)
                    AND file."ReleaseLanguageEvidence" IS DISTINCT FROM evidence."LanguageEvidence"
                    AND EXISTS (SELECT 1 FROM "WantedItems" AS wanted WHERE wanted."WorkId" = evidence."WorkId")
                ORDER BY evidence."StoredFileId"
                LIMIT 100;
                """;
            var pending = await ctx.ReadSql.ReadListAsync<StoredFileLanguageEvidenceData>(sql, ct);
            if (pending.Count == 0) return 0;
            var rows = pending.Select(row =>
            {
                var facts = JsonSerializer.Deserialize<StoredReleaseEvidence>(row.Evidence)!;
                return new { row.StoredFileId, row.Evidence, Languages = (facts.MediaTypeId is MediaType.Movie or MediaType.Series ? AudioLanguages(facts) : ReleaseWords.ReadLanguages(facts.ReleaseName, ""))
                    .Select(language => language.ToLowerInvariant()).ToArray() };
            }).ToArray();
            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE "StoredFiles" AS file
                SET "ReleaseLanguages" = row."Languages", "ReleaseLanguageEvidence" = row."Evidence"::jsonb
                FROM jsonb_to_recordset(@Rows::jsonb) AS row("StoredFileId" bigint, "Evidence" text, "Languages" varchar[])
                    JOIN "StoredFileFormatEvidence" AS evidence ON evidence."StoredFileId" = row."StoredFileId" AND evidence."LanguageEvidence" = row."Evidence"::jsonb
                WHERE file."Id" = row."StoredFileId";
                """;
            sql.Parameters.Add(new StoredFileEvidenceBatchData(JsonSerializer.Serialize(rows)));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            return pending.Count;
        }

        // The languages of a stored file: the audio of a film or series, which is what its release name states and the sound tracks read from it, and the languages of a book's name.
        // A video name without a language only stands for the original language of the work while the tracks do not tell; none when the work has none.
        public static IReadOnlyList<string> AudioLanguages(StoredReleaseEvidence facts, ReleaseCandidate? candidate = null)
        {
            if (facts.MediaTypeId is MediaType.Movie or MediaType.Series)
            {
                var (named, assumed) = ReleaseParser.TryParse(facts.ReleaseName, out var parsed) ? VideoReleaseJudge.Languages(parsed, facts.OriginalLanguage) : ([], true);
                var codes = (facts.Audio ?? []).Select(LanguageCodes.ToTwoLetter).ToArray();
                var heard = codes.OfType<string>().Select(code => code.ToUpperInvariant());

                // A track of no known language could be any: then what the name leaves open stays as it is.
                return codes.Length == 0 || assumed && codes.Contains(null) ? named : assumed ? [.. heard.Distinct()] : [.. named.Union(heard)];
            }

            return (candidate ?? Candidate(facts))?.Languages ?? [];
        }

        public static ReleaseCandidate? Candidate(StoredReleaseEvidence facts)
        {
            var release = facts.MediaTypeId == MediaType.Book ? BookReleaseJudge.Parse(facts.ReleaseName)
                : ReleaseParser.TryParse(facts.ReleaseName, out var parsed) ? parsed : null;
            return release is not null ? new ReleaseCandidate(release, facts.SizeBytes)
                {
                    IndexerFlags = facts.IndexerFlags,
                    Languages = facts.MediaTypeId == MediaType.Book ? ReleaseWords.ReadLanguages(facts.ReleaseName, "") : null
                } : null;
        }
    }
}
