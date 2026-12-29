using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Playback;

namespace Jularr.Backend.Service.User.Playback.V1
{
    // The audio and subtitle tracks of the played file, shared by the player's track list and the offline manifest.
    internal static class PlaybackTrackSources
    {
        public static Task<IReadOnlyList<PlaybackTrackRowData>> ReadRowsAsync(LogicContext context, long mediaAssetId, long profileId, CancellationToken ct)
        {
            // The played file's audio and subtitle streams, then subtitle files beside it.
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH media AS (
                    SELECT
                        file."Id"
                    FROM
                        "MediaAssets" AS asset
                        JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id"
                    WHERE
                        asset."Id" = @MediaAssetId
                        AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."WorkId" = asset."WorkId" AND visible."ProfileId" = @ProfileId)
                        AND file."MissingSince" IS NULL
                        AND NOT file."IsSubtitle"
                    ORDER BY
                        file."PartNumber" NULLS LAST,
                        file."Id"
                    LIMIT 1
                )
                SELECT
                    track."StreamIndex",
                    NULL::bigint AS "StoredFileId",
                    NULL::varchar AS "RelativePath",
                    track."MediaTrackTypeId",
                    track."Codec",
                    track."Language",
                    track."Title",
                    track."Channels",
                    track."IsDefault",
                    track."IsForced",
                    sync."OffsetMs",
                    sync."Tempo"
                FROM
                    media
                    JOIN "MediaTracks" AS track ON track."StoredFileId" = media."Id"
                    LEFT JOIN "PlaybackSubtitleSync" AS sync ON sync."ProfileId" = @ProfileId AND sync."StoredFileId" = media."Id"
                        AND track."MediaTrackTypeId" = 3 AND sync."TrackKey" = 's' || track."StreamIndex"
                WHERE
                    track."MediaTrackTypeId" IN (2, 3)
                UNION ALL
                SELECT
                    NULL,
                    sidecar."Id",
                    sidecar."RelativePath",
                    3,
                    NULL,
                    NULL,
                    NULL,
                    NULL,
                    FALSE,
                    FALSE,
                    sync."OffsetMs",
                    sync."Tempo"
                FROM
                    media
                    JOIN "StoredFiles" AS sidecar ON sidecar."MediaAssetId" = @MediaAssetId
                    LEFT JOIN "PlaybackSubtitleSync" AS sync ON sync."ProfileId" = @ProfileId AND sync."StoredFileId" = sidecar."Id"
                        AND sync."TrackKey" = 'f' || sidecar."Id"
                WHERE
                    sidecar."MissingSince" IS NULL
                    AND sidecar."IsSubtitle"
                ORDER BY
                    4,
                    1 NULLS LAST,
                    2;
                """;
            sql.Parameters.Add(new PlaybackSourceParameters(mediaAssetId, profileId));
            return context.ReadSql.ReadListAsync<PlaybackTrackRowData>(sql, ct);
        }

        // One row as the player knows it; without FFmpeg only what needs no conversion is supported.
        public static PlaybackTrackV1 Describe(PlaybackTrackRowData row, bool canConvert)
        {
            if (row.StoredFileId is { } fileId)
            {
                var (language, isForced) = PlaybackTracks.Describe(row.RelativePath!);
                // An ASS file is drawn by the player as it is, so it needs no conversion.
                var supported = PlaybackTracks.IsTextFile(row.RelativePath!) && (canConvert || row.RelativePath!.EndsWith(".srt", StringComparison.OrdinalIgnoreCase)
                    || row.RelativePath!.EndsWith(".vtt", StringComparison.OrdinalIgnoreCase) || PlaybackTracks.IsStyledFile(row.RelativePath!));
                return new PlaybackTrackV1(PlaybackTracks.FileKey(fileId), MediaTrackType.Subtitle, language, PlaybackTracks.IsForTheHardOfHearing(row.RelativePath!) ? "SDH" : null, null, false, isForced, supported, false, supported && PlaybackTracks.IsStyledFile(row.RelativePath!), LanguageCodes.ToTwoLetter(language))
                { OffsetMs = row.OffsetMs ?? 0, Tempo = row.Tempo ?? 1m };
            }

            // Another audio track and embedded text subtitles need FFmpeg.
            var playable = row.MediaTrackTypeId == MediaTrackType.Audio ? row.IsDefault || canConvert : PlaybackTracks.IsText(row.Codec) && canConvert;
            return new PlaybackTrackV1(PlaybackTracks.StreamKey(row.StreamIndex!.Value), row.MediaTrackTypeId, row.Language, row.Title, row.Channels, row.IsDefault, row.IsForced, playable, false,
                row.MediaTrackTypeId == MediaTrackType.Subtitle && playable && PlaybackTracks.IsStyled(row.Codec), LanguageCodes.ToTwoLetter(row.Language))
            { OffsetMs = row.OffsetMs ?? 0, Tempo = row.Tempo ?? 1m, IsPicture = row.MediaTrackTypeId == MediaTrackType.Subtitle && PlaybackTracks.IsPicture(row.Codec) };
        }
    }
}
