using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Library
{
    internal static class MusicFileFactsLogic
    {
        // The audio files of a library not read since they last changed, a hundred at a time.
        public static Task<IReadOnlyList<MusicFileCandidateData>> ReadUncheckedAudioFilesAsync(this LogicContext ctx, StoredFileCursorData cursor, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."Id",
                    file."RelativePath",
                    file."SizeBytes",
                    file."ModifiedAt",
                    file."QualityKey",
                    file."ReleaseName"
                FROM
                    "StoredFiles" AS file
                WHERE
                    file."LibraryRootId" = @LibraryRootId
                    AND file."Id" > @AfterId
                    AND file."AudioCheckedAt" IS NULL
                    AND file."MissingSince" IS NULL
                    AND NOT file."IsSubtitle"
                    AND file."RelativePath" ~* '\.(mp3|flac|m4a|m4b|ogg|opus|aac|wav|wv)$'
                ORDER BY
                    file."Id"
                LIMIT 100;
                """;
            sql.Parameters.Add(cursor);
            return ctx.ReadSql.ReadListAsync<MusicFileCandidateData>(sql, ct);
        }

        // A file changed meanwhile is read again; a quality a person set stays.
        public static async Task SaveMusicFileFactsAsync(this LogicContext ctx, MusicFileFactsData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "StoredFiles" AS file
                SET
                    "AudioCodec" = @AudioCodec,
                    "AudioBitDepth" = @AudioBitDepth,
                    "AudioSampleRate" = @AudioSampleRate,
                    "AudioBitRate" = @AudioBitRate,
                    "AudioCheckedAt" = now(),
                    "IsQualityChosen" = file."IsQualityChosen" OR @IsQualityChosen,
                    "QualityKey" = CASE
                        WHEN file."IsQualityChosen" OR @IsQualityChosen THEN file."QualityKey"
                        ELSE @QualityKey
                    END
                WHERE
                    file."Id" = @Id
                    AND file."SizeBytes" = @SizeBytes
                    AND file."ModifiedAt" = @ModifiedAt;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
