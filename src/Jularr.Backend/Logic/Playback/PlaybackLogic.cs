using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;

namespace Jularr.Backend.Logic.Playback
{
    internal static class PlaybackLogic
    {
        // FFmpeg's AC-3 and AAC conversions go up to 5.1.
        private const int MaxEncodedChannels = 6;

        // A client that names this container beside "hls" plays fragmented MP4, so an MKV's video can be copied into it, HEVC included.
        public const string FragmentedContainer = "hls-fmp4";

        // Whether a file's video may be copied into fragmented MP4; its keyframes still have to allow it.
        public static bool CanCopyIntoFragments(string container, IReadOnlyList<PlaybackTrackData> tracks, IReadOnlySet<string> containers, IReadOnlySet<string> videoCodecs,
            PlaybackQualityTarget? target, long? bitRate)
        {
            var video = Select(tracks, MediaTrackType.Video);
            if (container != "mkv" || !containers.Contains("hls") || !containers.Contains(FragmentedContainer) || video?.Codec is not { } codec || !videoCodecs.Contains(codec)
                || ExceedsTarget(tracks, bitRate, target))
            {
                return false;
            }

            // Dolby Vision without a usable base layer has wrong colours as plain HEVC.
            return codec == "h264" && video.BitDepth is null or 8
                || codec == "hevc" && video.BitDepth is null or <= 10 && video.DynamicRange != "DV";
        }

        // What a device's quality allows at most; a limit of the instance can only lower it.
        public static PlaybackQualityTarget QualityTarget(PlaybackQuality quality, PlaybackQualityTarget? limit = null)
        {
            var target = quality switch
            {
                PlaybackQuality.High => new PlaybackQualityTarget(1080, 8000, 256),
                PlaybackQuality.Saver => new PlaybackQualityTarget(480, 1500, 128),
                _ => PlaybackQualityTarget.Uncapped
            };
            return limit is null ? target : target.LoweredBy(limit);
        }

        // A picture taller or a file faster than the target allows has to be converted.
        public static bool ExceedsTarget(IReadOnlyList<PlaybackTrackData> tracks, long? bitRate, PlaybackQualityTarget? target) =>
            target is not null && Select(tracks, MediaTrackType.Video) is { } video
                && (target.MaxHeight is { } height && video.Height > height || target.VideoKilobits is { } kilobits && bitRate > kilobits * 1000L);

        public static bool CanPlayDirectly(string container, IReadOnlyList<PlaybackTrackData> tracks, IReadOnlySet<string> containers, IReadOnlySet<string> videoCodecs,
            IReadOnlySet<string> audioCodecs, int? audioStreamIndex = null, PlaybackQualityTarget? target = null, long? bitRate = null)
        {
            // Unanalysed files are tried directly when the container plays; browsers play the file's default audio only.
            var audio = Select(tracks, MediaTrackType.Audio);
            if (!containers.Contains(container) || audioStreamIndex is { } chosen && audio?.StreamIndex != chosen || ExceedsTarget(tracks, bitRate, target))
            {
                return false;
            }

            var video = Select(tracks, MediaTrackType.Video);
            return (video is null || video.Codec is { } videoCodec && videoCodecs.Contains(videoCodec))
                && (audio is null || audio.Codec is { } audioCodec && audioCodecs.Contains(audioCodec));
        }

        // Music is converted for a device that asks for a smaller size when the file is clearly larger; video and unknown sizes play as they are.
        public static int? AudioKilobits(PlaybackQualityTarget target, IReadOnlyList<PlaybackTrackData> tracks, long? bitRate) =>
            target.AudioKilobits is { } kilobits && Select(tracks, MediaTrackType.Video) is null && bitRate > kilobits * 1200L ? kilobits : null;

        public static PlaybackConversion? PlanConversion(IReadOnlyList<PlaybackTrackData> tracks, IReadOnlySet<string> containers, IReadOnlySet<string> videoCodecs,
            IReadOnlySet<string> audioCodecs, int? audioStreamIndex = null, int? audioKilobits = null, PlaybackQualityTarget? target = null, long? bitRate = null,
            int maxAudioChannels = 2, bool synced = false, bool fragmented = false)
        {
            // HLS delivers H.264 and AAC; matching streams within the target are copied, a chosen audio track replaces the default.
            // For a device that takes more than two channels, surround sound stays: AC-3 and E-AC-3 are copied, the rest becomes AC-3 or AAC.
            // Fragmented MP4 (only after CanCopyIntoFragments) copies the video as it is and converts MP3.
            var video = Select(tracks, MediaTrackType.Video);
            var audio = audioStreamIndex is { } chosen ? tracks.FirstOrDefault(track => track.StreamIndex == chosen) : Select(tracks, MediaTrackType.Audio);
            if (tracks.Count == 0 || !containers.Contains("hls") || video is not null && !videoCodecs.Contains("h264") || audio is not null && !audioCodecs.Contains("aac"))
            {
                return null;
            }

            var copyVideo = video is null || fragmented || video.Codec == "h264" && !ExceedsTarget(tracks, bitRate, target);
            var channels = audio?.Channels ?? 0;
            var surround = audioKilobits is null && maxAudioChannels > 2 && channels > 2;
            var toAc3 = surround && audioCodecs.Contains("ac3");
            var copyAudio = !synced && (audio is null || audioKilobits is null && audio.Codec is { } codec && audioCodecs.Contains(codec) && !(fragmented && codec == "mp3") && codec switch
            {
                "ac3" or "eac3" => surround && channels <= maxAudioChannels,
                "aac" or "mp3" => !surround || !toAc3 && channels <= Math.Min(maxAudioChannels, MaxEncodedChannels),
                _ => false
            });
            var mode = copyVideo && copyAudio ? PlaybackModeType.Remux : PlaybackModeType.Transcode;
            return new PlaybackConversion(mode, video?.StreamIndex, audio?.StreamIndex, copyVideo, copyAudio)
            {
                AudioKilobits = copyAudio ? null : audioKilobits ?? (!surround ? 192 : toAc3 ? 640 : 448),
                AudioEncoder = !copyAudio && toAc3 ? "ac3" : "aac",
                AudioChannels = !copyAudio && surround ? Math.Min(Math.Min(channels, maxAudioChannels), MaxEncodedChannels) : 2,
                MaxHeight = copyVideo ? null : target?.MaxHeight,
                VideoKilobits = copyVideo ? null : target?.VideoKilobits
            };
        }

        // The picture height a conversion delivers; unknown when the file's own is unknown and no cap applies. Copied video keeps its own.
        public static int? ConversionHeight(IReadOnlyList<PlaybackTrackData> tracks, PlaybackConversion conversion)
        {
            var height = Select(tracks, MediaTrackType.Video)?.Height;
            return height is { } own && conversion.MaxHeight is { } cap ? Math.Min(own, cap) : height ?? conversion.MaxHeight;
        }

        // What a conversion takes of the server's budget: re-encoded video by its picture height, everything else nothing.
        public static int ConversionWeight(IReadOnlyList<PlaybackTrackData> tracks, PlaybackConversion conversion) =>
            conversion.CopyVideo || Select(tracks, MediaTrackType.Video) is null ? 0 : TranscodeAdmissionLogic.Weight(ConversionHeight(tracks, conversion));

        // The sync a viewer used last on a file; one row per profile and file.
        public static async Task SaveAudioSyncAsync(this LogicContext ctx, PlaybackAudioSyncData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "PlaybackAudioSync" ("ProfileId", "StoredFileId", "AudioOffsetMs", "AudioTempo")
                VALUES
                    (@ProfileId, @StoredFileId, @AudioOffsetMs, @AudioTempo)
                ON CONFLICT ("ProfileId", "StoredFileId") DO UPDATE
                SET
                    "AudioOffsetMs" = EXCLUDED."AudioOffsetMs",
                    "AudioTempo" = EXCLUDED."AudioTempo",
                    "UpdatedAt" = now();
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The timing a viewer set for one subtitle track of one file; one row per profile, file and track.
        public static async Task SaveSubtitleSyncAsync(this LogicContext ctx, PlaybackSubtitleSyncData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "PlaybackSubtitleSync" ("ProfileId", "StoredFileId", "TrackKey", "OffsetMs", "Tempo")
                VALUES
                    (@ProfileId, @StoredFileId, @TrackKey, @OffsetMs, @Tempo)
                ON CONFLICT ("ProfileId", "StoredFileId", "TrackKey") DO UPDATE
                SET
                    "OffsetMs" = EXCLUDED."OffsetMs",
                    "Tempo" = EXCLUDED."Tempo",
                    "UpdatedAt" = now();
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        public static async Task DeleteSubtitleSyncAsync(this LogicContext ctx, PlaybackSubtitleSyncData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "PlaybackSubtitleSync"
                WHERE
                    "ProfileId" = @ProfileId
                    AND "StoredFileId" = @StoredFileId
                    AND "TrackKey" = @TrackKey;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The subtitles chosen for the whole work of an asset the profile may open; false when it may not.
        public static async Task<bool> SaveSubtitleChoiceAsync(this LogicContext ctx, PlaybackSourceParameters asset, PlaybackSubtitleChoiceData choice, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "PlaybackSubtitleChoice" ("ProfileId", "WorkId", "IsShown", "Language", "IsForced", "IsStyled", "HasSecond", "SecondLanguage", "SecondIsForced", "SecondIsStyled")
                SELECT
                    @ProfileId,
                    asset."WorkId",
                    @IsShown,
                    @Language,
                    @IsForced,
                    @IsStyled,
                    @HasSecond,
                    @SecondLanguage,
                    @SecondIsForced,
                    @SecondIsStyled
                FROM
                    "MediaAssets" AS asset
                WHERE
                    asset."Id" = @MediaAssetId
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."WorkId" = asset."WorkId" AND visible."ProfileId" = @ProfileId)
                ON CONFLICT ("ProfileId", "WorkId") DO UPDATE
                SET
                    "IsShown" = EXCLUDED."IsShown",
                    "Language" = EXCLUDED."Language",
                    "IsForced" = EXCLUDED."IsForced",
                    "IsStyled" = EXCLUDED."IsStyled",
                    "HasSecond" = EXCLUDED."HasSecond",
                    "SecondLanguage" = EXCLUDED."SecondLanguage",
                    "SecondIsForced" = EXCLUDED."SecondIsForced",
                    "SecondIsStyled" = EXCLUDED."SecondIsStyled",
                    "UpdatedAt" = now();
                """;
            sql.Parameters.Add(asset);
            sql.Parameters.Add(choice);
            return await ctx.ExecuteAsyncForAffectedRows(sql, ct) > 0;
        }

        public static async Task<Guid> CreatePlaybackSessionAsync(this LogicContext ctx, PlaybackSessionCreationData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "PlaybackSessions" ("PublicId", "ProfileId", "MediaAssetId", "StoredFileId", "PlaybackModeTypeId", "PositionMs", "OwnerSessionId", "OwnerSessionRevision")
                SELECT
                    @PublicId,
                    @ProfileId,
                    @MediaAssetId,
                    @StoredFileId,
                    @PlaybackModeTypeId,
                    @PositionMs,
                    owner."Id",
                    @OwnerRevision
                FROM
                    "AccountSessions" AS owner
                WHERE
                    owner."PublicId" = @OwnerPublicId
                    AND owner."RotationRevision" = @OwnerRevision
                    AND owner."ActiveProfileId" = @ProfileId
                    AND owner."RevokedAt" IS NULL
                RETURNING
                    "PublicId";
                """;
            sql.Parameters.Add(data);
            return (await ctx.ReadRequiredAsync<PlaybackSessionIdData>(sql, ct)).PublicId;
        }

        public static async Task<bool> UpdatePlaybackAsync(this LogicContext ctx, PlaybackUpdateData data, CancellationToken ct)
        {
            // Only the owning profile's open session moves.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "PlaybackSessions" AS session
                SET
                    "PositionMs" = @PositionMs,
                    "StartedAt" = CASE WHEN @IsStarted THEN now() ELSE session."StartedAt" END,
                    "LastSeenAt" = now(),
                    -- Heard is what the place moved on in about the time since the last report; a jump counts nothing.
                    "HeardMs" = session."HeardMs" + CASE
                        WHEN @PositionMs - session."PositionMs" BETWEEN 1 AND least(extract(epoch FROM now() - session."LastSeenAt") * 1000 + 5000, 60000)
                        THEN @PositionMs - session."PositionMs"
                        ELSE 0
                    END,
                    "EndedAt" = CASE WHEN @IsEnded THEN now() END
                WHERE
                    session."PublicId" = @PlaybackSessionId
                    AND session."ProfileId" = @ProfileId
                    AND session."EndedAt" IS NULL
                    AND EXISTS (
                        SELECT
                            1
                        FROM
                            "MediaAssets" AS asset
                        WHERE
                            asset."Id" = session."MediaAssetId"
                            AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."WorkId" = asset."WorkId" AND visible."ProfileId" = session."ProfileId")
                    )
                RETURNING
                    session."MediaAssetId" AS "Id",
                    session."StoredFileId",
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "MediaAssets" AS asset
                            JOIN "Works" AS work ON work."Id" = asset."WorkId" AND work."MediaTypeId" = 6
                        WHERE
                            asset."Id" = session."MediaAssetId"
                    ) AS "IsSong",
                    old."PositionMs" <> new."PositionMs" AS "IsMoved";
                """;
            sql.Parameters.Add(data);
            var session = await ctx.ReadOptionalAsync<PlaybackMovedSessionData>(sql, ct) ?? throw new KeyNotFoundException("The playback session is not active.");

            // An audiobook keeps one place over all its parts, apart from the reading progress of the same book.
            var parts = await ctx.Sql.ReadListAsync<AudiobookPlaceRowData>(AudiobookPlaceLogic.PartsStatement(new PlaybackSourceParameters(session.Id, data.ProfileId)), ct);
            if (parts.Count > 0)
            {
                await ctx.SaveListeningPlaceAsync(session.StoredFileId, data, parts, ct);
                return session.IsMoved;
            }

            // A song has no place to resume: it counts as a play, and only its completion is kept.
            if (session.IsSong)
            {
                await ctx.CountPlayAsync(data, ct);
                if (!data.IsCompleted)
                {
                    return session.IsMoved;
                }
            }

            await ctx.WriteMediaProgressAsync(new MediaProgressData(session.Id, data.ProfileId, data.PositionMs, data.DurationMs, data.IsCompleted), ct);

            return session.IsMoved;
        }

        // Progress watched earlier counts only when it is newer than the server's; whether it was taken.
        public static async Task<bool> SaveLateMediaProgressAsync(this LogicContext ctx, MediaProgressData data, CancellationToken ct)
        {
            if (await ctx.WriteMediaProgressAsync(data, ct) is not { } saved)
            {
                return false;
            }

            if (data.IsCompleted)
            {
                // AniList is told of what was completed since it was last checked; this was completed before that.
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    UPDATE
                        "AniListEntries" AS entry
                    SET
                        "PushCheckedAt" = @WatchedAt
                    FROM
                        "AniListEntryUnits" AS covered
                        JOIN "MediaAssets" AS asset ON asset."WorkId" = covered."WorkId" AND asset."WorkUnitId" IS NOT DISTINCT FROM covered."WorkUnitId"
                    WHERE
                        asset."Id" = @Id
                        AND covered."ProfileId" = @ProfileId
                        AND entry."ProfileId" = covered."ProfileId"
                        AND entry."MediaId" = covered."MediaId"
                        AND entry."PushCheckedAt" > @WatchedAt;
                    """;
                sql.Parameters.Add(new MediaProgressData(data.Id, data.ProfileId, data.PositionMs, data.DurationMs, data.IsCompleted, saved.UpdatedAt));
                await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            }

            return true;
        }

        // The one writer of a video's progress, for a playback session and for what was watched without a network. Null when a late report
        // changes nothing: it is not newer than the stored one (30 seconds are the time a report may travel) or says the same.
        private static Task<MediaProgressSavedData?> WriteMediaProgressAsync(this LogicContext ctx, MediaProgressData data, CancellationToken ct)
        {
            // Completion stays; a finished item restarts at zero. A late report was watched as long before now as the device says passed.
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "DurationMs", "IsCompleted", "CompletedAt", "UpdatedAt")
                SELECT
                    @ProfileId,
                    asset."WorkId",
                    asset."WorkUnitId",
                    1,
                    CASE WHEN @IsCompleted THEN 0 ELSE @PositionMs END,
                    @DurationMs,
                    @IsCompleted,
                    CASE WHEN @IsCompleted THEN seen."At" END,
                    seen."At"
                FROM
                    "MediaAssets" AS asset
                    CROSS JOIN (SELECT now() - greatest(@SentAt::timestamptz - @WatchedAt::timestamptz, interval '0') AS "At") AS seen
                WHERE
                    asset."Id" = @Id
                ON CONFLICT ("ProfileId", "WorkId", "WorkUnitId") DO UPDATE
                SET
                    "PositionMs" = EXCLUDED."PositionMs",
                    "DurationMs" = COALESCE(EXCLUDED."DurationMs", "MediaProgress"."DurationMs"),
                    "IsCompleted" = "MediaProgress"."IsCompleted" OR EXCLUDED."IsCompleted",
                    "CompletedAt" = COALESCE("MediaProgress"."CompletedAt", EXCLUDED."CompletedAt"),
                    "UpdatedAt" = EXCLUDED."UpdatedAt"
                WHERE
                    @WatchedAt::timestamptz IS NULL
                    OR "MediaProgress"."UpdatedAt" < EXCLUDED."UpdatedAt" - interval '30 seconds'
                    AND ("MediaProgress"."PositionMs", "MediaProgress"."DurationMs", "MediaProgress"."IsCompleted")
                        IS DISTINCT FROM (EXCLUDED."PositionMs", COALESCE(EXCLUDED."DurationMs", "MediaProgress"."DurationMs"), "MediaProgress"."IsCompleted" OR EXCLUDED."IsCompleted")
                RETURNING
                    "UpdatedAt";
                """;
            sql.Parameters.Add(data);
            return ctx.ReadOptionalAsync<MediaProgressSavedData>(sql, ct);
        }

        // Once per session, when half of the song or four minutes were heard. The source is the queue's that holds the song, else its album.
        private static async Task CountPlayAsync(this LogicContext ctx, PlaybackUpdateData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH counted AS (
                    UPDATE
                        "PlaybackSessions" AS session
                    SET
                        "IsPlayCounted" = TRUE
                    FROM
                        "MediaAssets" AS asset
                        JOIN "WorkUnits" AS unit ON unit."Id" = asset."WorkUnitId" AND unit."WorkUnitTypeId" = 5,
                        "StoredFiles" AS file
                    WHERE
                        session."PublicId" = @PlaybackSessionId
                        AND asset."Id" = session."MediaAssetId"
                        AND file."Id" = session."StoredFileId"
                        AND NOT session."IsPlayCounted"
                        -- An unknown length leaves the four minutes.
                        AND session."HeardMs" >= least(240000, coalesce(file."DurationMs", unit."DurationMs", @DurationMs) / 2)
                    RETURNING
                        unit."WorkId",
                        unit."Id" AS "WorkUnitId"
                )
                INSERT INTO
                    "MusicPlays" ("ProfileId", "WorkId", "WorkUnitId", "SourceId")
                SELECT
                    @ProfileId,
                    counted."WorkId",
                    counted."WorkUnitId",
                    coalesce((
                        SELECT
                            item."SourceId"
                        FROM
                            "PlayQueueItems" AS item
                            JOIN "PlayQueues" AS queue ON queue."ProfileId" = item."ProfileId"
                        WHERE
                            item."ProfileId" = @ProfileId
                            AND item."WorkUnitId" = counted."WorkUnitId"
                        ORDER BY
                            item."Id" IS NOT DISTINCT FROM queue."CurrentItemId" DESC,
                            item."SortOrder"
                        LIMIT 1
                    ), 1)
                FROM
                    counted;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        private static PlaybackTrackData? Select(IReadOnlyList<PlaybackTrackData> tracks, MediaTrackType type) =>
            tracks.FirstOrDefault(track => track.MediaTrackTypeId == type && track.IsDefault) ?? tracks.FirstOrDefault(track => track.MediaTrackTypeId == type);
    }
}
