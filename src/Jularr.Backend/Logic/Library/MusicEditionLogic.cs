using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Library
{
    // The edition an album follows and what keeps its songs.
    internal static class MusicEditionLogic
    {
        // A song is kept for its files, likes, playlist entries, queue places, plays and listening state; the alias names a WorkUnits row.
        public static string HoldsSomething(string unit) =>
            "(" + string.Join(" OR ", new[] { "MediaAssetUnitCoverage", "MusicLikes", "MusicPlaylistSongs", "PlayQueueItems", "MusicPlays", "MediaProgress" }
                .Select(table => $"""EXISTS (SELECT 1 FROM "{table}" AS held WHERE held."WorkUnitId" = {unit}."Id")""")) + ")";

        // The stored edition of the album MusicBrainz names; none for an album not here yet or read before editions were kept.
        public static Task<MusicReleaseData?> ReadMusicReleaseAsync(this LogicContext ctx, MusicAlbumLookupData lookup, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    music."ReleaseId"
                FROM
                    "WorkExternalIdentities" AS identity
                    JOIN "MusicAlbums" AS music ON music."WorkId" = identity."WorkId"
                WHERE
                    identity."Namespace" = 'musicbrainz'
                    AND identity."Value" = ANY(@ExternalIds)
                    AND music."ReleaseId" IS NOT NULL
                LIMIT 1;
                """;
            sql.Parameters.Add(lookup);
            return ctx.ReadSql.ReadOptionalAsync<MusicReleaseData>(sql, ct);
        }
    }
}
