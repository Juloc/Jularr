using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Playback;

namespace Jularr.Backend.Logic.Library
{
    // The edition an album follows and what keeps its songs.
    internal static class MusicEditionLogic
    {
        // A song is kept for its files, likes, playlist entries, queue places, plays and listening state; the alias names a WorkUnits row.
        public static string HoldsSomething(string unit) =>
            "(" + string.Join(" OR ", new[] { "MediaAssetUnitCoverage", "MusicLikes", "MusicPlaylistSongs", "PlayQueueItems", "MusicPlays", "MediaProgress" }
                .Select(table => $"""EXISTS (SELECT 1 FROM "{table}" AS held WHERE held."WorkUnitId" = {unit}."Id")""")) + ")";

        // Songs beyond the edition, kept for what hangs on them, are numbered from here so that a later read of the edition never takes their number.
        public const int LeftOverNumber = 1000;

        public static Task<MusicAlbumHeadData?> ReadMusicAlbumHeadAsync(this LogicContext ctx, WorkIdData work, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    work."CanonicalTitle" AS "Title",
                    work."ReleaseYear"::integer AS "Year",
                    {MusicQueueLogic.Artists("work.\"Id\"")} AS "Artists",
                    identity."Value" AS "ReleaseGroupId",
                    music."ReleaseId"
                FROM
                    "Works" AS work
                    LEFT JOIN "WorkExternalIdentities" AS identity ON identity."WorkId" = work."Id" AND identity."Namespace" = 'musicbrainz'
                    LEFT JOIN "MusicAlbums" AS music ON music."WorkId" = work."Id"
                WHERE
                    work."Id" = @Id
                    AND work."MediaTypeId" = 6
                LIMIT 1;
                """;
            sql.Parameters.Add(work);
            return ctx.ReadSql.ReadOptionalAsync<MusicAlbumHeadData>(sql, ct);
        }

        public static Task<IReadOnlyList<MusicUnitData>> ReadMusicUnitsAsync(this LogicContext ctx, WorkIdData work, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    unit."Id",
                    unit."Number"::integer AS "Number",
                    unit."DiscNumber"::integer AS "Disc",
                    unit."Title",
                    unit."RecordingId",
                    unit."DurationMs",
                    {HoldsSomething("unit")} AS "IsHeld"
                FROM
                    "WorkUnits" AS unit
                WHERE
                    unit."WorkId" = @Id
                    AND unit."WorkUnitTypeId" = 5
                    AND unit."Number" = trunc(unit."Number")
                ORDER BY
                    unit."Number";
                """;
            sql.Parameters.Add(work);
            return ctx.ReadSql.ReadListAsync<MusicUnitData>(sql, ct);
        }

        // The audio files of the album that are here.
        public static Task<IReadOnlyList<MusicAlbumFileData>> ReadMusicAlbumFilesAsync(this LogicContext ctx, WorkIdData work, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."Id",
                    file."LibraryRootId",
                    file."RelativePath",
                    file."SizeBytes",
                    file."DurationMs",
                    file."QualityKey",
                    file."BitRate",
                    asset."WorkUnitId"
                FROM
                    "MediaAssets" AS asset
                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id"
                WHERE
                    asset."WorkId" = @Id
                    AND asset."MediaAssetTypeId" = 2
                    AND NOT file."IsSubtitle"
                    AND file."MissingSince" IS NULL
                ORDER BY
                    file."RelativePath",
                    file."Id";
                """;
            sql.Parameters.Add(work);
            return ctx.ReadSql.ReadListAsync<MusicAlbumFileData>(sql, ct);
        }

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
