using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Service.User.Playback.V1
{
    // The one answer to "may this profile play this asset, and which file": playback starts with it, and what hands the file out for watching
    // without a network asks the same. A title the profile may not open (another profile's, a blocked media type) has no file.
    internal static class PlaybackAccess
    {
        // The played file of the asset, or the asked one of its files (a part of an audiobook); null when there is none for this profile.
        public static async Task<long?> FindPlayedFileAsync(LogicContext context, long mediaAssetId, long profileId, long? storedFileId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."Id" AS "StoredFileId"
                FROM
                    "MediaAssets" AS asset
                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id"
                WHERE
                    asset."Id" = @MediaAssetId
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."WorkId" = asset."WorkId" AND visible."ProfileId" = @ProfileId)
                    AND file."MissingSince" IS NULL
                    AND NOT file."IsSubtitle"
                    AND (@StoredFileId::bigint IS NULL OR file."Id" = @StoredFileId)
                ORDER BY
                    file."PartNumber" NULLS LAST,
                    file."Id"
                LIMIT 1;
                """;
            sql.Parameters.Add(new PlaybackSourceParameters(mediaAssetId, profileId));
            sql.Parameters.Add(new PlaybackFileChoiceData(storedFileId));
            return (await context.ReadSql.ReadOptionalAsync<PlaybackFileChoiceData>(sql, ct))?.StoredFileId;
        }
    }
}
