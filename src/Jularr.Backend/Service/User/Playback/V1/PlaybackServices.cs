using System.Globalization;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Operation;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Operation;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Logic.Storage;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Nas;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Nas;
using Jularr.Integrations.Logic.Storage;
using Microsoft.Extensions.Options;
using OperationKind = Jularr.Backend.Data.Enums.Operation.OperationType;

namespace Jularr.Backend.Service.User.Playback.V1
{
    [ServiceEndpoint("GET", "/api/v1/playback/assets/{mediaAssetId:long}")]
    public sealed class ReadPlaybackItemV1 : UserService<MediaAssetParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlaybackItemV1>()];
        protected override ModuleRequirement GetInstanceModules(MediaAssetParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MediaAssetParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            // Canonical identity and this profile's resume point.
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                SELECT
                    asset."Id" AS "MediaAssetId",
                    work."Id" AS "WorkId",
                    visible."Title" AS "CanonicalTitle",
                    asset."MediaAssetTypeId",
                    unit."WorkUnitTypeId",
                    unit."Number" AS "UnitNumber",
                    parent."Number" AS "ParentUnitNumber",
                    unit."Title" AS "UnitTitle",
                    -- A song starts at its beginning.
                    CASE WHEN work."MediaTypeId" <> 6 THEN progress."PositionMs" END AS "ResumePositionMs",
                    (
                        SELECT
                            other."Id"
                        FROM
                            "MediaAssets" AS other
                            JOIN "WorkUnits" AS otherUnit ON otherUnit."Id" = other."WorkUnitId"
                            LEFT JOIN "WorkUnits" AS otherParent ON otherParent."Id" = otherUnit."ParentWorkUnitId"
                        WHERE
                            other."WorkId" = asset."WorkId"
                            AND other."MediaAssetTypeId" = asset."MediaAssetTypeId"
                            AND (coalesce(otherParent."Number", 0), otherUnit."Number") < (coalesce(parent."Number", 0), unit."Number")
                            AND EXISTS (
                                SELECT
                                    1
                                FROM
                                    "StoredFiles" AS file
                                WHERE
                                    file."MediaAssetId" = other."Id"
                                    AND file."MissingSince" IS NULL
                                    AND NOT file."IsSubtitle"
                            )
                        ORDER BY
                            coalesce(otherParent."Number", 0) DESC,
                            otherUnit."Number" DESC,
                            {{PreferredAssetOrder.Key("other")}}[1:3] DESC,
                            other."WorkVersionId" = asset."WorkVersionId" DESC,
                            {{PreferredAssetOrder.Key("other")}} DESC,
                            other."Id"
                        LIMIT 1
                    ) AS "PreviousMediaAssetId",
                    {{PlaybackNextAsset.Sql}} AS "NextMediaAssetId",
                    NULL::bigint AS "DurationMs"
                FROM
                    "MediaAssets" AS asset
                    -- This Work alone: joined directly, the view reads the catalog up to it.
                    JOIN LATERAL (SELECT visible."Title" FROM "ProfileWorks" AS visible WHERE visible."WorkId" = asset."WorkId" AND visible."ProfileId" = @ProfileId OFFSET 0) AS visible ON TRUE
                    JOIN "Works" AS work ON work."Id" = asset."WorkId"
                    LEFT JOIN "WorkUnits" AS unit ON unit."Id" = asset."WorkUnitId"
                    LEFT JOIN "WorkUnits" AS parent ON parent."Id" = unit."ParentWorkUnitId"
                    LEFT JOIN "MediaProgress" AS progress ON progress."ProfileId" = @ProfileId
                        AND progress."WorkId" = asset."WorkId"
                        AND progress."WorkUnitId" IS NOT DISTINCT FROM asset."WorkUnitId"
                WHERE
                    asset."Id" = @MediaAssetId;
                """;
            var lookup = new PlaybackSourceParameters(Parameters.MediaAssetId, Auth.ProfileId!.Value);
            sql.Parameters.Add(lookup);
            sql.Parameters.Add(LanguageCodes.Aliases);
            var item = await Context.ReadSql.ReadRequiredAsync<PlaybackItemV1>(sql, CancellationToken);
            var parts = await Context.ReadSql.ReadListAsync<AudiobookPlaceRowData>(AudiobookPlaceLogic.PartsStatement(lookup), CancellationToken);
            if (parts.Count == 0)
            {
                return item;
            }

            var timeline = AudiobookPlaceLogic.Timeline(parts);
            var (index, position) = timeline.Resume(parts[0].PositionMs, parts[0].IsCompleted);
            return new PlaybackItemV1(item.MediaAssetId, item.WorkId, item.CanonicalTitle, item.MediaAssetTypeId, item.WorkUnitTypeId, item.UnitNumber, item.ParentUnitNumber, item.UnitTitle,
                parts[0].PositionMs is null ? null : timeline.Offset(index) + position, item.PreviousMediaAssetId, item.NextMediaAssetId, timeline.TotalMs);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/playback/assets/{mediaAssetId:long}/tracks")]
    public sealed class ReadPlaybackTracksV1 : UserService<MediaAssetParametersV1>
    {
        private readonly PlaybackSubtitles _subtitles;

        internal ReadPlaybackTracksV1(PlaybackSubtitles subtitles)
        {
            _subtitles = subtitles;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<PlaybackTrackV1>>()];
        protected override ModuleRequirement GetInstanceModules(MediaAssetParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MediaAssetParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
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
            sql.Parameters.Add(new PlaybackSourceParameters(Parameters.MediaAssetId, Auth.ProfileId!.Value));
            var rows = await Context.ReadSql.ReadListAsync<PlaybackTrackRowData>(sql, CancellationToken);
            var described = rows.Select(row =>
            {
                if (row.StoredFileId is { } fileId)
                {
                    var (language, isForced) = PlaybackTracks.Describe(row.RelativePath!);
                    // An ASS file is drawn by the player as it is, so it needs no conversion.
                    var supported = PlaybackTracks.IsTextFile(row.RelativePath!) && (_subtitles.CanConvert || row.RelativePath!.EndsWith(".srt", StringComparison.OrdinalIgnoreCase)
                        || row.RelativePath!.EndsWith(".vtt", StringComparison.OrdinalIgnoreCase) || PlaybackTracks.IsStyledFile(row.RelativePath!));
                    return new PlaybackTrackV1(PlaybackTracks.FileKey(fileId), MediaTrackType.Subtitle, language, null, null, false, isForced, supported, false, supported && PlaybackTracks.IsStyledFile(row.RelativePath!), LanguageCodes.ToTwoLetter(language))
                    { OffsetMs = row.OffsetMs ?? 0, Tempo = row.Tempo ?? 1m };
                }

                // Another audio track and embedded text subtitles need FFmpeg.
                var playable = row.MediaTrackTypeId == MediaTrackType.Audio ? row.IsDefault || _subtitles.CanConvert : PlaybackTracks.IsText(row.Codec) && _subtitles.CanConvert;
                return new PlaybackTrackV1(PlaybackTracks.StreamKey(row.StreamIndex!.Value), row.MediaTrackTypeId, row.Language, row.Title, row.Channels, row.IsDefault, row.IsForced, playable, false,
                    row.MediaTrackTypeId == MediaTrackType.Subtitle && playable && PlaybackTracks.IsStyled(row.Codec), LanguageCodes.ToTwoLetter(row.Language))
                { OffsetMs = row.OffsetMs ?? 0, Tempo = row.Tempo ?? 1m, IsPicture = row.MediaTrackTypeId == MediaTrackType.Subtitle && PlaybackTracks.IsPicture(row.Codec) };
            }).ToList();

            // The profile's preferences pick one audio and at most one subtitle track among the playable ones.
            sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    preference."AudioLanguage",
                    preference."SubtitleLanguage",
                    coalesce(preference."SubtitleModeTypeId", 4)::smallint AS "SubtitleModeTypeId",
                    CASE
                        WHEN lower(split_part(locale."Locale", '-', 1)) ~ '^[a-z]{2}$' THEN lower(split_part(locale."Locale", '-', 1))
                        ELSE 'en'
                    END AS "ProfileLanguage"
                FROM
                    "Profiles" AS profile
                    JOIN "UiLocales" AS locale ON locale."Id" = profile."UiLocaleId"
                    LEFT JOIN "ProfilePlaybackPreferences" AS preference ON preference."ProfileId" = profile."Id"
                WHERE
                    profile."Id" = @ProfileId;
                """;
            sql.Parameters.Add(new ProfileParameters(Auth.ProfileId!.Value));
            var preference = await Context.ReadSql.ReadRequiredAsync<PlaybackChoiceData>(sql, CancellationToken);
            var choices = described.Where(track => track.IsSupported)
                .Select(track => new PlaybackChoiceTrack(track.Key, track.MediaTrackTypeId, track.Language, track.IsDefault, track.IsForced, track.IsStyled)).ToList();
            var audio = PlaybackTracks.ChooseAudio(choices, preference.AudioLanguage);
            var subtitle = PlaybackTracks.ChooseSubtitle(choices, preference, audio);

            // What the viewer chose for this work before goes ahead of the preference; a choice this file has no track for is left to the preference.
            sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    choice."IsShown",
                    choice."Language",
                    choice."IsForced",
                    choice."IsStyled",
                    choice."HasSecond",
                    choice."SecondLanguage",
                    choice."SecondIsForced",
                    choice."SecondIsStyled"
                FROM
                    "PlaybackSubtitleChoice" AS choice
                    JOIN "MediaAssets" AS asset ON asset."WorkId" = choice."WorkId"
                WHERE
                    asset."Id" = @MediaAssetId
                    AND choice."ProfileId" = @ProfileId;
                """;
            sql.Parameters.Add(new PlaybackSourceParameters(Parameters.MediaAssetId, Auth.ProfileId!.Value));
            // A remembered choice may also be a picture track, after the text ones.
            var choosable = described.Where(track => track.IsSupported || track.IsPicture && _subtitles.CanConvert).OrderBy(track => !track.IsSupported)
                .Select(track => new PlaybackChoiceTrack(track.Key, track.MediaTrackTypeId, track.Language, track.IsDefault, track.IsForced, track.IsStyled)).ToList();
            PlaybackChoiceTrack? second = null;
            if (await Context.ReadSql.ReadOptionalAsync<PlaybackSubtitleChoiceData>(sql, CancellationToken) is { } chosen)
            {
                subtitle = !chosen.IsShown ? null : PlaybackTracks.ChooseRemembered(choosable, chosen.Language, chosen.IsForced, chosen.IsStyled) ?? subtitle;
                second = chosen.IsShown && chosen.HasSecond ? PlaybackTracks.ChooseRemembered(choosable, chosen.SecondLanguage, chosen.SecondIsForced, chosen.SecondIsStyled, subtitle?.Key) : null;
            }

            return new BaseDataList<PlaybackTrackV1>([.. described.Select(track => new PlaybackTrackV1(track.Key, track.MediaTrackTypeId, track.Language, track.Title, track.Channels,
                track.IsDefault, track.IsForced, track.IsSupported, track.Key == audio?.Key || track.Key == subtitle?.Key, track.IsStyled, track.LanguageCode)
            { OffsetMs = track.OffsetMs, Tempo = track.Tempo, IsSecond = track.Key == second?.Key, IsPicture = track.IsPicture })]);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/playback/assets/{mediaAssetId:long}/subtitles/{key}")]
    public sealed class ReadPlaybackSubtitleV1 : UserService<PlaybackSubtitleParametersV1>
    {
        private readonly StorageAccess _storage;
        private readonly PlaybackSubtitles _subtitles;
        private readonly SubtitleTranslations _translations;

        internal ReadPlaybackSubtitleV1(StorageAccess storage, PlaybackSubtitles subtitles, SubtitleTranslations translations)
        {
            _storage = storage;
            _subtitles = subtitles;
            _translations = translations;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlaybackSubtitleV1>()];
        protected override ModuleRequirement GetInstanceModules(PlaybackSubtitleParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlaybackSubtitleParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            if (SubtitleTranslationLogic.TryParseKey(Parameters.Key, out var language, out var sourceKey))
            {
                // A translated subtitle exists once its translation is done; the source track must be one this profile may read.
                var (translatedSource, sourceStream) = await PlaybackSubtitleSources.FindAsync(sql => Context.ReadSql.ReadOptionalAsync<PlaybackSubtitleSourceData>(sql, CancellationToken), Parameters.MediaAssetId, Auth.ProfileId!.Value, sourceKey);
                var translated = _translations.Path(PlaybackSubtitleSources.CacheKey(translatedSource, sourceStream, language));
                return File.Exists(translated) ? new PlaybackSubtitleV1(await File.ReadAllTextAsync(translated, CancellationToken)) : throw new KeyNotFoundException("The subtitle was not found.");
            }

            var (text, untilMs) = await PlaybackSubtitleSources.ReadAsync(Context, _storage, _subtitles, Parameters.MediaAssetId, Auth.ProfileId!.Value, Parameters.Key, Parameters.Styled,
                Parameters.PositionMs, CancellationToken);
            return new PlaybackSubtitleV1(text, Parameters.Styled, untilMs);
        }
    }

    [ServiceEndpoint("POST", "/api/v1/playback/assets/{mediaAssetId:long}/sessions")]
    public sealed class StartPlaybackV1 : UserService<MediaAssetParametersV1, StartPlaybackDataV1>
    {
        private readonly StorageAccess _storage;
        private readonly WakeOnLanClient _wake;
        private readonly PlaybackTranscodes _transcodes;
        private readonly TranscodeHardware _hardware;
        private readonly MediaOptions _options;
        private readonly WorkSignals _signals;
        private readonly SubtitlePreparations _preparations;

        // The next episode is prepared once the started video has had the storage to itself for a while.
        private static readonly TimeSpan NextEpisodeDelay = TimeSpan.FromMinutes(2);

        internal StartPlaybackV1(StorageAccess storage, WakeOnLanClient wake, PlaybackTranscodes transcodes, TranscodeHardware hardware, IOptions<MediaOptions> options,
            WorkSignals signals, SubtitlePreparations preparations)
        {
            _signals = signals;
            _preparations = preparations;
            _storage = storage;
            _wake = wake;
            _transcodes = transcodes;
            _hardware = hardware;
            _options = options.Value;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlaybackPlanV1>()];
        protected override ModuleRequirement GetInstanceModules(MediaAssetParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MediaAssetParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnExecute()
        {
            // Stored source, streams and resume point.
            var lookup = new PlaybackSourceParameters(Parameters.MediaAssetId, Auth.ProfileId!.Value, Auth.SessionPublicId);
            var (source, tracks, preference, limits, parts, partIndex) = await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                // An audiobook opens the asked part, else the one the account is in.
                var parts = await ctx.ReadSql.ReadListAsync<AudiobookPlaceRowData>(AudiobookPlaceLogic.PartsStatement(lookup), ct);
                var partIndex = -1;
                if (parts.Count > 0)
                {
                    partIndex = Data.PartNumber is { } number
                        ? parts.Select((part, index) => part.PartNumber ?? index + 1).ToList().IndexOf(number)
                        : AudiobookPlaceLogic.Timeline(parts).Resume(parts[0].PositionMs, parts[0].IsCompleted).Index;
                }

                var sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        file."Id" AS "StoredFileId",
                        file."RelativePath",
                        root."RelativePath" AS "RootRelativePath",
                        root."Id" AS "LibraryRootId",
                        mount."Id" AS "StorageMountId",
                        mount."WakeMacAddress",
                        mount."WakeBroadcastAddress",
                        mount."WakeOnDemand",
                        file."DurationMs",
                        -- A song starts at its beginning unless the player asks for a place.
                        CASE WHEN EXISTS (SELECT 1 FROM "Works" AS music WHERE music."Id" = asset."WorkId" AND music."MediaTypeId" = 6) THEN @PositionMs ELSE progress."PositionMs" END AS "ResumePositionMs",
                        file."BitRate",
                        COALESCE((
                            SELECT
                                session."PlaybackQuality"
                            FROM
                                "AccountSessions" AS session
                            WHERE
                                session."PublicId" = @SessionPublicId
                        ), 1) AS "PlaybackQuality",
                        sync."AudioOffsetMs",
                        sync."AudioTempo"
                    FROM
                        "MediaAssets" AS asset
                        JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id"
                        JOIN "LibraryRoots" AS root ON root."Id" = file."LibraryRootId"
                        JOIN "StorageMounts" AS mount ON mount."Id" = root."StorageMountId"
                        LEFT JOIN "MediaProgress" AS progress ON progress."ProfileId" = @ProfileId
                            AND progress."WorkId" = asset."WorkId"
                            AND progress."WorkUnitId" IS NOT DISTINCT FROM asset."WorkUnitId"
                        LEFT JOIN "PlaybackAudioSync" AS sync ON sync."ProfileId" = @ProfileId AND sync."StoredFileId" = file."Id"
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
                sql.Parameters.Add(lookup);
                sql.Parameters.Add(new PlaybackStartPlaceData(Data.PositionMs));
                sql.Parameters.Add(new PlaybackFileChoiceData(partIndex < 0 ? null : parts[partIndex].StoredFileId));
                var source = await ctx.ReadSql.ReadOptionalAsync<PlaybackSourceData>(sql, ct) ?? throw new KeyNotFoundException("No playable file is available.");
                if (Data.PartNumber is not null && partIndex < 0)
                {
                    throw new DataValidationException(nameof(Data.PartNumber), "unknown_reference");
                }

                sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        track."StreamIndex",
                        track."MediaTrackTypeId",
                        track."Codec",
                        track."IsDefault",
                        track."Language",
                        track."Height",
                        track."Channels",
                        track."BitDepth",
                        track."DynamicRange"
                    FROM
                        "MediaTracks" AS track
                    WHERE
                        track."StoredFileId" = @Id
                        -- Existing scans may still contain an embedded album cover as a video stream.
                        AND (track."MediaTrackTypeId" <> 1 OR NOT EXISTS (
                            SELECT 1 FROM "StoredFiles" AS audioFile
                            JOIN "MediaAssets" AS audioAsset ON audioAsset."Id" = audioFile."MediaAssetId"
                            WHERE audioFile."Id" = track."StoredFileId" AND audioAsset."MediaAssetTypeId" = 2
                        ))
                    ORDER BY
                        track."StreamIndex";
                    """;
                sql.Parameters.Add(new StoredFileIdData(source.StoredFileId));
                var fileTracks = await ctx.ReadSql.ReadListAsync<PlaybackTrackData>(sql, ct);

                // The profile's language choices.
                sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        preference."AudioLanguage",
                        preference."SubtitleLanguage",
                        coalesce(preference."SubtitleModeTypeId", 4)::smallint AS "SubtitleModeTypeId",
                        CASE
                            WHEN lower(split_part(locale."Locale", '-', 1)) ~ '^[a-z]{2}$' THEN lower(split_part(locale."Locale", '-', 1))
                            ELSE 'en'
                        END AS "ProfileLanguage"
                    FROM
                        "Profiles" AS profile
                        JOIN "UiLocales" AS locale ON locale."Id" = profile."UiLocaleId"
                        LEFT JOIN "ProfilePlaybackPreferences" AS preference ON preference."ProfileId" = profile."Id"
                    WHERE
                        profile."Id" = @ProfileId;
                    """;
                sql.Parameters.Add(new ProfileParameters(lookup.ProfileId));
                var choices = await ctx.ReadSql.ReadRequiredAsync<PlaybackChoiceData>(sql, ct);

                // What the server may convert and the account's priority.
                sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        settings."TranscodeAccelerationTypeId",
                        settings."MaxTranscodes"::integer AS "MaxTranscodes",
                        settings."LadderHeights",
                        benchmark."BestTranscodeAccelerationTypeId",
                        account."TranscodingPriority",
                        settings."BufferSeconds"::integer AS "BufferSeconds",
                        settings."ReconnectSeconds"::integer AS "ReconnectSeconds"
                    FROM
                        "TranscodeSettings" AS settings
                        LEFT JOIN "TranscodeBenchmarks" AS benchmark ON benchmark."Id" = 1
                        JOIN "Accounts" AS account ON account."Id" = @Id
                    WHERE
                        settings."Id" = 1;
                    """;
                sql.Parameters.Add(new TranscodeAccountData(Auth.AccountId!.Value));
                return (source, fileTracks, choices, await ctx.ReadSql.ReadRequiredAsync<TranscodeLimitsData>(sql, ct), parts, partIndex);
            }, CancellationToken);

            // Delivery follows the client's actual capabilities and the chosen audio track.
            if (Data.AudioStreamIndex is { } wantedStream && !tracks.Any(track => track.StreamIndex == wantedStream && track.MediaTrackTypeId == MediaTrackType.Audio))
            {
                throw new DataValidationException(nameof(Data.AudioStreamIndex), "unknown_reference");
            }

            var containers = Data.Containers.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var videoCodecs = Data.VideoCodecs.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var audioCodecs = Data.AudioCodecs.ToHashSet(StringComparer.OrdinalIgnoreCase);

            // Another audio track than the file's default needs a conversion; without a request the profile's language decides among the playable ones.
            var canConvert = _transcodes.IsAvailable && source.DurationMs is not null && containers.Contains("hls");
            var audioStreamIndex = Data.AudioStreamIndex;
            if (audioStreamIndex is null)
            {
                var playable = tracks.Where(track => track.MediaTrackTypeId == MediaTrackType.Audio && (track.IsDefault || canConvert))
                    .Select(track => new PlaybackChoiceTrack(PlaybackTracks.StreamKey(track.StreamIndex), track.MediaTrackTypeId, track.Language, track.IsDefault, false)).ToList();
                audioStreamIndex = PlaybackTracks.ChooseAudio(playable, preference.AudioLanguage) is { } preferred ? PlaybackTracks.ParseKey(preferred.Key).StreamIndex : null;
            }

            // The request's sync, else the remembered one; a remembered one never turns a file this device could play into an error.
            var requested = Data.AudioOffsetMs is not null || Data.AudioTempo is not null;
            var audioOffsetMs = requested ? Data.AudioOffsetMs ?? 0 : canConvert ? source.AudioOffsetMs ?? 0 : 0;
            var audioTempo = requested ? Data.AudioTempo ?? 1m : canConvert ? source.AudioTempo ?? 1m : 1m;
            var synced = audioOffsetMs != 0 || audioTempo != 1m;

            // The device's quality, or this playback's own, caps what is converted.
            var quality = Data.Quality ?? source.PlaybackQuality;
            var target = PlaybackLogic.QualityTarget(quality);
            var direct = PlaybackLogic.CanPlayDirectly(LibraryFileTypes.GetStream(source.RelativePath).Container, tracks, containers, videoCodecs, audioCodecs, audioStreamIndex, target, source.BitRate);

            // A device asking for smaller music converts it when it can; otherwise the original plays.
            var kilobits = _transcodes.IsAvailable && source.DurationMs is not null ? PlaybackLogic.AudioKilobits(target, tracks, source.BitRate) : null;
            var maxAudioChannels = Data.MaxAudioChannels ?? 2;
            var smaller = kilobits is null ? null : PlaybackLogic.PlanConversion(tracks, containers, videoCodecs, audioCodecs, audioStreamIndex, kilobits, target, source.BitRate, maxAudioChannels, synced);
            direct &= smaller is null && !synced;
            var conversion = direct ? null : smaller ?? PlaybackLogic.PlanConversion(tracks, containers, videoCodecs, audioCodecs, audioStreamIndex, null, target, source.BitRate, maxAudioChannels, synced);
            if (!direct && (conversion is null || source.DurationMs is null || !_transcodes.IsAvailable))
            {
                throw new ServiceUnavailableException("playback_conversion_unavailable");
            }

            // Sleeping storage wakes only when the Owner allowed it; storage that refuses Jularr is awake already.
            var path = StoragePath.Combine(source.RootRelativePath, source.RelativePath);
            StorageFiles files;
            var isFileMissing = false;
            try
            {
                var mount = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadStorageMountAsync(source.StorageMountId, ct), CancellationToken);
                files = _storage.Open(mount);
                if (await files.GetAsync(path, CancellationToken) is not { IsDirectory: false })
                {
                    // With the library folder there, the storage answers and only the file is gone.
                    if (await files.GetAsync(source.RootRelativePath, CancellationToken) is not { IsDirectory: true })
                    {
                        throw new NasMountException("storage_unavailable");
                    }

                    isFileMissing = true;
                }
            }
            catch (NasMountException exception) when (exception.Code != NasMountException.AccessDenied && source is { WakeOnDemand: true, WakeMacAddress: { } macAddress })
            {
                await _wake.SendAsync(macAddress, source.WakeBroadcastAddress, CancellationToken);
                throw new ServiceUnavailableException("storage_waking");
            }

            if (isFileMissing)
            {
                // A scan removes the stale entry without anybody asking for it.
                if (await Context.ExecuteBatchAsync((ctx, ct) => ctx.QueueMissingFileScanAsync(new OperationCreationData(OperationKind.LibraryScan, source.LibraryRootId, null), ct), CancellationToken) > 0)
                {
                    _signals.Scans.Notify();
                }

                throw new ServiceMissingException("playback_file_missing");
            }

            // A client that takes fragmented MP4 gets an MKV's video copied, when the file's keyframes allow a playlist; else the plan stays as it is.
            KeyframeSegments? segments = null;
            if (conversion is not null && PlaybackLogic.CanCopyIntoFragments(LibraryFileTypes.GetStream(source.RelativePath).Container, tracks, containers, videoCodecs, target, source.BitRate))
            {
                segments = await ReadSegmentsAsync(files, path, TimeSpan.FromMilliseconds(source.DurationMs!.Value), CancellationToken);
                if (segments is not null)
                {
                    conversion = PlaybackLogic.PlanConversion(tracks, containers, videoCodecs, audioCodecs, audioStreamIndex, null, target, source.BitRate, maxAudioChannels, synced, true);
                }
            }

            // The server's budget holds the conversion before the session exists: the wanted one, else a lighter one the Owner's ladder offers, else the server is busy.
            var resume = source.ResumePositionMs ?? 0;
            var timeline = partIndex < 0 ? null : AudiobookPlaceLogic.Timeline(parts);
            if (timeline is not null)
            {
                // Relative to the part that plays; another part than the account's starts at its beginning.
                var (index, position) = timeline.Resume(parts[0].PositionMs, parts[0].IsCompleted);
                resume = index == partIndex ? position : 0;
            }

            var sessionId = Guid.NewGuid();
            var reduced = false;
            if (conversion is { } wanted)
            {
                var candidates = TranscodeLogic.Candidates(wanted, tracks, containers, videoCodecs, audioCodecs, audioStreamIndex, quality, source.BitRate, limits.LadderHeights, maxAudioChannels, synced);
                var detected = limits.TranscodeAccelerationTypeId == TranscodeAcceleration.Software || candidates.All(candidate => candidate.Weight == 0) ? [] : await _hardware.GetAsync(CancellationToken);
                var encoding = TranscodeLogic.ResolveEncoding(limits.TranscodeAccelerationTypeId, limits.BestTranscodeAccelerationTypeId, detected, _options.HardwareAccelerationArguments, _options.VideoEncoderArguments);
                var isHevc = tracks.Any(track => track.StreamIndex == wanted.VideoStreamIndex && track.Codec == "hevc");
                var chosen = _transcodes.Admit([.. candidates.Select(candidate => candidate.Weight)], limits.TranscodingPriority, limits.MaxTranscodes ?? _options.MaxTranscodes, index =>
                {
                    var (plan, weight, _) = candidates[index];
                    return new PlaybackTranscodeSource(sessionId, lookup.ProfileId, _storage.Input(files, path), plan.VideoStreamIndex, plan.AudioStreamIndex, plan.CopyVideo, plan.CopyAudio,
                        source.DurationMs!.Value, plan.AudioKilobits, plan.MaxHeight, plan.VideoKilobits)
                    { AudioEncoder = plan.AudioEncoder, AudioChannels = plan.AudioChannels, Weight = weight, HasPriority = limits.TranscodingPriority, Encoding = encoding, AudioOffsetMs = audioOffsetMs, AudioTempo = audioTempo, AheadSeconds = limits.BufferSeconds,
                        Segments = segments, IsHevc = isHevc, ResumeMs = resume };
                });
                conversion = candidates[chosen].Plan;
                reduced = candidates[chosen].IsReduced;
            }

            var mode = conversion?.PlaybackModeTypeId ?? PlaybackModeType.DirectPlay;
            try
            {
                await Context.ExecuteBatchAsync(async (ctx, ct) =>
                {
                    var created = await ctx.CreatePlaybackSessionAsync(new PlaybackSessionCreationData(sessionId, lookup.ProfileId, Parameters.MediaAssetId, source.StoredFileId, mode, resume,
                        Auth.SessionPublicId!.Value, Auth.SessionRevision!.Value), ct);
                    // A sync the viewer chose is remembered with the playback that uses it.
                    if (requested && synced)
                    {
                        await ctx.SaveAudioSyncAsync(new PlaybackAudioSyncData(lookup.ProfileId, source.StoredFileId, audioOffsetMs, audioTempo), ct);
                    }

                    return created;
                }, CancellationToken);
            }
            catch
            {
                // Without a session nothing plays, so its conversion gives the room back.
                _transcodes.Stop(sessionId);
                throw;
            }

            _preparations.Ask(new(SubtitlePreparationKind.NextEpisode, Parameters.MediaAssetId, lookup.ProfileId), NextEpisodeDelay);

            // Conversions stream on-demand HLS segments.
            var url = "/api/v1/playback/sessions/" + sessionId.ToString("D");
            return new PlaybackPlanV1(sessionId, mode, url + (conversion is null ? "/stream" : "/playlist.m3u8"), resume, source.DurationMs, audioStreamIndex, quality, reduced)
            {
                BufferSeconds = limits.BufferSeconds,
                ReconnectSeconds = limits.ReconnectSeconds,
                AudioOffsetMs = audioOffsetMs,
                AudioTempo = audioTempo,
                PartNumber = timeline is null ? null : parts[partIndex].PartNumber ?? partIndex + 1,
                PartCount = timeline is null ? null : parts.Count,
                PartOffsetMs = timeline?.Offset(partIndex),
                TotalDurationMs = timeline?.TotalMs
            };
        }

        // The segments along the video's keyframes; null when the file has no usable index or reading it takes too long. It is never a reason to fail the playback.
        private static async Task<KeyframeSegments?> ReadSegmentsAsync(StorageFiles files, string path, TimeSpan duration, CancellationToken ct)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(5));
            var token = limit.Token;
            try
            {
                // A read a sleeping disk holds cannot be cancelled: it is left behind and closes its stream when it returns.
                var reading = Task.Run(async () =>
                {
                    await using var stream = await files.OpenReadAsync(path, token);
                    return await MkvKeyframes.ReadAsync(stream, token);
                }, token);
                return await reading.WaitAsync(token) is { } keyframes ? KeyframeSegments.Build(keyframes, duration) : null;
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                return null;
            }
        }
    }

    // Back to the file's own sync: forgets what this profile remembered for the asset's files. Nothing remembered is fine.
    [ServiceEndpoint("DELETE", "/api/v1/playback/assets/{mediaAssetId:long}/audio-sync")]
    public sealed class ResetPlaybackAudioSyncV1 : UserService<MediaAssetParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(MediaAssetParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MediaAssetParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnDelete()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "PlaybackAudioSync" AS sync
                USING
                    "StoredFiles" AS file
                WHERE
                    file."Id" = sync."StoredFileId"
                    AND file."MediaAssetId" = @MediaAssetId
                    AND sync."ProfileId" = @ProfileId;
                """;
            sql.Parameters.Add(new PlaybackSourceParameters(Parameters.MediaAssetId, Auth.ProfileId!.Value));
            await Context.ExecuteAsyncForAffectedRows(sql, CancellationToken);
            return new UpdateResult(true);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/playback/sessions/{playbackSessionId:guid}/stream")]
    public sealed class ReadPlaybackStreamV1 : UserService<PlaybackSessionParametersV1>
    {
        private readonly StorageAccess _storage;

        internal ReadPlaybackStreamV1(StorageAccess storage)
        {
            _storage = storage;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlaybackStreamV1>()];
        protected override ModuleRequirement GetInstanceModules(PlaybackSessionParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlaybackSessionParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            // Only the owning profile's active session streams.
            var file = await PlaybackSessionFiles.ReadAsync(Context, Parameters.PlaybackSessionId, Auth.ProfileId!.Value, CancellationToken);
            var (content, contentType) = await PlaybackSessionFiles.OpenAsync(Context, _storage, file, CancellationToken);
            return new PlaybackStreamV1(content, contentType);
        }
    }

    // The file of a profile's running session, for the signed-in stream and the signed cast address alike.
    internal static class PlaybackSessionFiles
    {
        public static Task<PlaybackSessionFileData> ReadAsync(LogicContext context, Guid playbackSessionId, long profileId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."RelativePath",
                    root."RelativePath" AS "RootRelativePath",
                    mount."Id" AS "StorageMountId",
                    session."PlaybackModeTypeId"
                FROM
                    "PlaybackSessions" AS session
                    JOIN "StoredFiles" AS file ON file."Id" = session."StoredFileId"
                    JOIN "LibraryRoots" AS root ON root."Id" = file."LibraryRootId"
                    JOIN "StorageMounts" AS mount ON mount."Id" = root."StorageMountId"
                WHERE
                    session."PublicId" = @PlaybackSessionId
                    AND session."ProfileId" = @ProfileId
                    AND session."EndedAt" IS NULL;
                """;
            sql.Parameters.Add(new PlaybackSessionLookupData(playbackSessionId, profileId));
            return context.ReadSql.ReadRequiredAsync<PlaybackSessionFileData>(sql, ct);
        }

        // Ends the caller's read before the storage is touched. The HTTP adapter streams the file with ranges.
        public static async Task<(Stream Content, string ContentType)> OpenAsync(LogicContext context, StorageAccess storage, PlaybackSessionFileData file, CancellationToken ct)
        {
            var mount = await context.ReadStorageMountAsync(file.StorageMountId, ct);
            await context.EndReadAsync(ct);
            var content = await storage.Open(mount).OpenReadAsync(StoragePath.Combine(file.RootRelativePath, file.RelativePath), ct);
            return (content, LibraryFileTypes.GetStream(file.RelativePath).ContentType);
        }
    }

    [ServiceEndpoint("GET", "/api/v1/playback/sessions/{playbackSessionId:guid}/playlist.m3u8")]
    public sealed class ReadPlaybackPlaylistV1 : UserService<PlaybackSessionParametersV1>
    {
        private readonly PlaybackTranscodes _transcodes;

        internal ReadPlaybackPlaylistV1(PlaybackTranscodes transcodes)
        {
            _transcodes = transcodes;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlaybackPlaylistV1>()];
        protected override ModuleRequirement GetInstanceModules(PlaybackSessionParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlaybackSessionParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override Task<IServiceOutput> OnRead()
        {
            // Only the planning profile's conversion is listed.
            var source = _transcodes.Find(Parameters.PlaybackSessionId, Auth.ProfileId!.Value) ?? throw new KeyNotFoundException("The playback session is not active.");
            return Task.FromResult<IServiceOutput>(new PlaybackPlaylistV1(PlaybackTranscodes.BuildPlaylist(source)));
        }
    }

    [ServiceEndpoint("GET", "/api/v1/playback/sessions/{playbackSessionId:guid}/segments/{index:int}.ts")]
    public sealed class ReadPlaybackSegmentV1 : UserService<PlaybackSegmentParametersV1>
    {
        private readonly PlaybackTranscodes _transcodes;

        internal ReadPlaybackSegmentV1(PlaybackTranscodes transcodes)
        {
            _transcodes = transcodes;
        }

        // Segments of an authorized session wait without database work.
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlaybackStreamV1>()];
        protected override ModuleRequirement GetInstanceModules(PlaybackSegmentParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlaybackSegmentParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            var path = await _transcodes.GetSegmentAsync(Parameters.PlaybackSessionId, Auth.ProfileId!.Value, Parameters.Index, CancellationToken);
            return new PlaybackStreamV1(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous), "video/mp2t");
        }
    }

    // The init segment of copied video; the playlist names it.
    [ServiceEndpoint("GET", "/api/v1/playback/sessions/{playbackSessionId:guid}/init.mp4")]
    public sealed class ReadPlaybackInitV1 : UserService<PlaybackSessionParametersV1>
    {
        private readonly PlaybackTranscodes _transcodes;

        internal ReadPlaybackInitV1(PlaybackTranscodes transcodes)
        {
            _transcodes = transcodes;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlaybackStreamV1>()];
        protected override ModuleRequirement GetInstanceModules(PlaybackSessionParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlaybackSessionParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            var path = await _transcodes.GetInitAsync(Parameters.PlaybackSessionId, Auth.ProfileId!.Value, CancellationToken);
            return new PlaybackStreamV1(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous), "video/mp4");
        }
    }

    [ServiceEndpoint("GET", "/api/v1/playback/sessions/{playbackSessionId:guid}/segments/{index:int}.m4s")]
    public sealed class ReadPlaybackFragmentV1 : UserService<PlaybackSegmentParametersV1>
    {
        private readonly PlaybackTranscodes _transcodes;

        internal ReadPlaybackFragmentV1(PlaybackTranscodes transcodes)
        {
            _transcodes = transcodes;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlaybackStreamV1>()];
        protected override ModuleRequirement GetInstanceModules(PlaybackSegmentParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlaybackSegmentParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            var path = await _transcodes.GetFragmentAsync(Parameters.PlaybackSessionId, Auth.ProfileId!.Value, Parameters.Index, CancellationToken);
            return new PlaybackStreamV1(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous), "video/mp4");
        }
    }

    // A player that stands paused reports the same place again by itself: that is no use of Jularr and holds no job up.
    [CountsItsOwnUse]
    [ServiceEndpoint("PUT", "/api/v1/playback/sessions/{playbackSessionId:guid}")]
    public sealed class UpdatePlaybackV1 : UserService<PlaybackSessionParametersV1, UpdatePlaybackDataV1>
    {
        private readonly PlaybackTranscodes _transcodes;

        private readonly UserActivity _activity;
        private bool _isUse;

        internal UpdatePlaybackV1(PlaybackTranscodes transcodes, UserActivity activity)
        {
            _transcodes = transcodes;
            _activity = activity;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(PlaybackSessionParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlaybackSessionParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            var data = new PlaybackUpdateData(Parameters.PlaybackSessionId, Auth.ProfileId!.Value, Data.PositionMs, Data.DurationMs, Data.IsEnded, Data.IsCompleted, Data.IsStarted);
            var isMoved = await Context.UpdatePlaybackAsync(data, CancellationToken);
            _isUse = isMoved || Data.IsStarted || Data.IsEnded;

            return new UpdateResult(true);
        }

        protected override void OnCommitted()
        {
            if (_isUse) _activity.Touch();

            // The conversion must survive any rollback of the session update.
            if (Data.IsEnded) _transcodes.Stop(Parameters.PlaybackSessionId);
        }
    }
}
