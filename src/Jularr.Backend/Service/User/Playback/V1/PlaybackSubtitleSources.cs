using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Logic.Storage;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Logic.Storage;

namespace Jularr.Backend.Service.User.Playback.V1
{
    // The subtitle a profile may read: a subtitle file of the asset or a text stream of its played file.
    internal static class PlaybackSubtitleSources
    {
        // The cache name of a translation of this subtitle: the file as it was probed, the stream and the target language.
        public static string CacheKey(PlaybackSubtitleSourceData source, int? streamIndex, string language) => ConversionKey(source, streamIndex) + "-" + language;

        // The cache name of a conversion of this subtitle: the file as it was probed and the stream.
        public static string ConversionKey(PlaybackSubtitleSourceData source, int? streamIndex) =>
            source.StoredFileId.ToString(global::System.Globalization.CultureInfo.InvariantCulture) + "-" + (streamIndex is { } stream ? PlaybackTracks.StreamKey(stream) : "file") + "-"
            + source.ModifiedAt.Ticks.ToString(global::System.Globalization.CultureInfo.InvariantCulture);

        // The subtitle as WebVTT, or as ASS from a track that is ASS or SSA and asked for as it is. Ends the caller's read before the storage and FFmpeg.
        public static async Task<(string Text, long? UntilMs)> ReadAsync(LogicContext context, StorageAccess storage, PlaybackSubtitles subtitles, long mediaAssetId, long profileId, string key,
            bool styled, long? positionMs, CancellationToken ct)
        {
            var (source, streamIndex) = await FindAsync(sql => context.ReadSql.ReadOptionalAsync<PlaybackSubtitleSourceData>(sql, ct), mediaAssetId, profileId, key);
            if (styled && !(streamIndex is not null ? PlaybackTracks.IsStyled(source.Codec) : PlaybackTracks.IsStyledFile(source.RelativePath)))
            {
                throw new KeyNotFoundException("The subtitle was not found.");
            }

            var mount = await context.ReadStorageMountAsync(source.StorageMountId, ct);
            var media = streamIndex is null ? null : await ReadMediaAsync(context, subtitles, source, ct);
            await context.EndReadAsync(ct);
            var files = storage.Open(mount);
            var path = StoragePath.Combine(source.RootRelativePath, source.RelativePath);
            return await subtitles.ReadAsync(files, path, media, streamIndex, ConversionKey(source, streamIndex), styled, positionMs, ct);
        }

        // Every subtitle the file holds, as the cache would keep it.
        public static async Task<SubtitleMedia> ReadMediaAsync(LogicContext context, PlaybackSubtitles subtitles, PlaybackSubtitleSourceData source, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    track."StreamIndex",
                    track."MediaTrackTypeId",
                    track."Codec"
                FROM
                    "MediaTracks" AS track
                WHERE
                    track."StoredFileId" = @StoredFileId
                    AND track."MediaTrackTypeId" IN (1, 3)
                ORDER BY
                    track."StreamIndex";
                """;
            sql.Parameters.Add(new PlaybackSubtitleFileData(source.StoredFileId));
            var tracks = await context.ReadSql.ReadListAsync<PlaybackSubtitleStreamData>(sql, ct);
            var file = source.StoredFileId.ToString(global::System.Globalization.CultureInfo.InvariantCulture) + "-"
                + source.ModifiedAt.Ticks.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
            var outputs = tracks.Where(x => x.MediaTrackTypeId == MediaTrackType.Subtitle).SelectMany(x => subtitles.Outputs(x.StreamIndex, x.Codec, ConversionKey(source, x.StreamIndex)));
            return new SubtitleMedia(file, [.. outputs], tracks.Any(x => x.MediaTrackTypeId == MediaTrackType.Video));
        }

        public static async Task<(PlaybackSubtitleSourceData Source, int? StreamIndex)> FindAsync(Func<SqlStatement, Task<PlaybackSubtitleSourceData?>> read, long mediaAssetId, long profileId, string key,
            Func<string?, bool>? accepts = null)
        {
            // A subtitle file of the asset, or a stream of its played file whose codec the caller takes (text ones by default).
            var (streamIndex, fileId) = PlaybackTracks.ParseKey(key);
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."Id" AS "StoredFileId",
                    file."RelativePath",
                    file."ModifiedAt",
                    root."RelativePath" AS "RootRelativePath",
                    mount."Id" AS "StorageMountId",
                    track."Codec",
                    track."Language",
                    coalesce(track."IsForced", FALSE) AS "IsForced"
                FROM
                    "MediaAssets" AS asset
                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id"
                    JOIN "LibraryRoots" AS root ON root."Id" = file."LibraryRootId"
                    JOIN "StorageMounts" AS mount ON mount."Id" = root."StorageMountId"
                    LEFT JOIN "MediaTracks" AS track ON track."StoredFileId" = file."Id" AND track."StreamIndex" = @StreamIndex AND track."MediaTrackTypeId" = 3
                WHERE
                    asset."Id" = @MediaAssetId
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."WorkId" = asset."WorkId" AND visible."ProfileId" = @ProfileId)
                    AND file."MissingSince" IS NULL
                    AND (file."Id" = @StoredFileId AND file."RelativePath" ~* '\.(srt|vtt|ass|ssa)$'
                        OR @StoredFileId::bigint IS NULL AND track."StreamIndex" IS NOT NULL AND file."Id" = (
                            SELECT
                                media."Id"
                            FROM
                                "StoredFiles" AS media
                            WHERE
                                media."MediaAssetId" = asset."Id"
                                AND media."MissingSince" IS NULL
                                AND NOT media."IsSubtitle"
                            ORDER BY
                                media."PartNumber" NULLS LAST,
                                media."Id"
                            LIMIT 1
                        ));
                """;
            sql.Parameters.Add(new PlaybackSubtitleLookupData(mediaAssetId, profileId, streamIndex, fileId));
            var source = await read(sql) ?? throw new KeyNotFoundException("The subtitle was not found.");
            if (streamIndex is not null && !(accepts ?? PlaybackTracks.IsText)(source.Codec))
            {
                throw new KeyNotFoundException("The subtitle was not found.");
            }

            return (source, streamIndex);
        }
    }
}
