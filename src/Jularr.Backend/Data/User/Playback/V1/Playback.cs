using System.Text.Json.Serialization;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.Fields.Account;
using Jularr.Backend.Data.Fields.Acquisition;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Playback;

namespace Jularr.Backend.Data.User.Playback.V1
{
    public sealed class MediaAssetParametersV1 : BaseParameters
    {
        public MediaAssetParametersV1(long mediaAssetId)
        {
            MediaAssetId = mediaAssetId;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }
    }

    public sealed class PlaybackSessionParametersV1 : BaseParameters
    {
        public PlaybackSessionParametersV1(Guid playbackSessionId)
        {
            PlaybackSessionId = playbackSessionId;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PlaybackSessionId))]
        public Guid PlaybackSessionId { get; }
    }

    public sealed class PlaybackSegmentParametersV1 : BaseParameters
    {
        public PlaybackSegmentParametersV1(Guid playbackSessionId, int index)
        {
            PlaybackSessionId = playbackSessionId;
            Index = index;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PlaybackSessionId))]
        public Guid PlaybackSessionId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.SegmentIndex))]
        public int Index { get; }
    }

    // An audio or subtitle choice. Picture subtitles are not "supported": only a player that draws them takes them from their own address.
    public sealed class PlaybackTrackV1 : BaseResponse
    {
        public PlaybackTrackV1(string key, MediaTrackType mediaTrackTypeId, string? language, string? title, int? channels, bool isDefault, bool isForced, bool isSupported, bool isSelected, bool isStyled = false, string? languageCode = null)
        {
            LanguageCode = languageCode;
            IsStyled = isStyled;
            IsSelected = isSelected;
            Key = key;
            MediaTrackTypeId = mediaTrackTypeId;
            Language = language;
            Title = title;
            Channels = channels;
            IsDefault = isDefault;
            IsForced = isForced;
            IsSupported = isSupported;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.TrackKey))]
        public string Key { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.MediaTrackTypeId))]
        public MediaTrackType MediaTrackTypeId { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Language))]
        public string? Language { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Title))]
        public string? Title { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Channels))]
        public int? Channels { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.IsDefault))]
        public bool IsDefault { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.IsForced))]
        public bool IsForced { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsSupported))]
        public bool IsSupported { get; }

        // The language as two letters (the stream may say "ger" or "deu"), what the profile's language choices are written in.
        [DataField(typeof(PlaybackPreferenceFields), nameof(PlaybackPreferenceFields.Language))]
        public string? LanguageCode { get; }

        // An ASS or SSA subtitle: the player draws it with its styles and positions instead of plain WebVTT lines.
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsStyled))]
        public bool IsStyled { get; }

        // The track the profile's preferences pick; one audio and at most one subtitle track.
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsSelected))]
        public bool IsSelected { get; }

        // The remembered timing of a subtitle: a cue of the track's own time t is due at video time t / tempo + offset.
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.SubtitleOffsetMs))]
        public int OffsetMs { get; init; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.SubtitleTempo))]
        public decimal Tempo { get; init; } = 1m;

        // The second subtitle the viewer chose to show beside the selected one.
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsSecond))]
        public bool IsSecond { get; init; }

        // PGS or VobSub pictures, read as Matroska from the track's pictures address.
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsPicture))]
        public bool IsPicture { get; init; }
    }

    // The track to translate, in which language it is written and which language is wanted.
    public sealed class StartSubtitleTranslationDataV1 : BaseData
    {
        public StartSubtitleTranslationDataV1(string sourceKey, string? sourceLanguage, string? language)
        {
            SourceKey = sourceKey;
            SourceLanguage = sourceLanguage;
            Language = language;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.TrackKey))]
        public string SourceKey { get; }

        // No source language is taken as English.
        [DataField(typeof(PlaybackPreferenceFields), nameof(PlaybackPreferenceFields.Language))]
        public string? SourceLanguage { get; }

        [DataField(typeof(PlaybackPreferenceFields), nameof(PlaybackPreferenceFields.Language))]
        public string? Language { get; }
    }

    // How far a translation of a subtitle is; its key is the track key to ask for the subtitle once it is done.
    public sealed class SubtitleTranslationV1 : BaseResponse
    {
        public SubtitleTranslationV1(string key, string state, int done, int total)
        {
            Key = key;
            State = state;
            Done = done;
            Total = total;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.TrackKey))]
        public string Key { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.TranslationState))]
        public string State { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.TranslationCues))]
        public int Done { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.TranslationCues))]
        public int Total { get; }
    }

    // A font the played file carries.
    public sealed class PlaybackFontV1 : BaseResponse
    {
        public PlaybackFontV1(int key, string name, long sizeBytes)
        {
            Key = key;
            Name = name;
            SizeBytes = sizeBytes;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.FontKey))]
        public int Key { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.FontName))]
        public string Name { get; }

        // The same number as the key.
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.FontKey))]
        public int Index => Key;

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.FontSizeBytes))]
        public long SizeBytes { get; }
    }

    public sealed class PlaybackFontParametersV1 : BaseParameters
    {
        public PlaybackFontParametersV1(long mediaAssetId, int key)
        {
            MediaAssetId = mediaAssetId;
            Key = key;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.FontKey))]
        public int Key { get; }
    }

    // A stretch of the sound of one audio stream of the played file, in milliseconds of its own time.
    public sealed class PlaybackWaveformParametersV1 : BaseParameters
    {
        public PlaybackWaveformParametersV1(long mediaAssetId, int stream, long from, long length)
        {
            MediaAssetId = mediaAssetId;
            Stream = stream;
            From = from;
            Length = length;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.StreamIndex))]
        public int Stream { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs))]
        public long From { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.WaveformLengthMs))]
        public long Length { get; }
    }

    public sealed class PlaybackSubtitleParametersV1 : BaseParameters
    {
        public PlaybackSubtitleParametersV1(long mediaAssetId, string key, bool styled = false, long? positionMs = null)
        {
            PositionMs = positionMs;
            MediaAssetId = mediaAssetId;
            Key = key;
            Styled = styled;
        }

        // Where the player is: an embedded track that is not read yet answers with a window around it.
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs), false)]
        public long? PositionMs { get; }

        // The subtitle as ASS text, for the tracks that are ASS or SSA.
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.Styled))]
        public bool Styled { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.TrackKey))]
        public string Key { get; }
    }

    public sealed class SubtitleSyncDataV1 : BaseData
    {
        public SubtitleSyncDataV1(int offsetMs, decimal tempo)
        {
            OffsetMs = offsetMs;
            Tempo = tempo;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.SubtitleOffsetMs))]
        public int OffsetMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.SubtitleTempo))]
        public decimal Tempo { get; }
    }

    // The subtitles a viewer chose for this work: no key means off; a second one only beside a first.
    public sealed class SubtitleChoiceDataV1 : BaseData
    {
        public SubtitleChoiceDataV1(string? key, string? secondKey = null)
        {
            Key = key;
            SecondKey = secondKey;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.TrackKey), false)]
        public string? Key { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.TrackKey), false)]
        public string? SecondKey { get; }
    }

    public sealed class SubtitleSearchDataV1 : BaseData
    {
        public SubtitleSearchDataV1(string language)
        {
            Language = language;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.SubtitleLanguage))]
        public string Language { get; }
    }

    // One subtitle a provider offers; the id holds for this account and file for the following minutes only.
    public sealed class PlaybackSubtitleOfferV1 : BaseResponse
    {
        public PlaybackSubtitleOfferV1(string id, string provider, string language, string? releaseName, bool isHearingImpaired, long downloads)
        {
            Id = id;
            Provider = provider;
            Language = language;
            ReleaseName = releaseName;
            IsHearingImpaired = isHearingImpaired;
            Downloads = downloads;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.SubtitleOfferId))]
        public string Id { get; }

        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.Name))]
        public string Provider { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.SubtitleLanguage))]
        public string Language { get; }

        [DataField(typeof(AcquisitionReleaseFields), nameof(AcquisitionReleaseFields.Title), false)]
        public string? ReleaseName { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.IsHearingImpaired))]
        public bool IsHearingImpaired { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Downloads))]
        public long Downloads { get; }
    }

    public sealed class SubtitleDownloadDataV1 : BaseData
    {
        public SubtitleDownloadDataV1(string offerId)
        {
            OfferId = offerId;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.SubtitleOfferId))]
        public string OfferId { get; }
    }

    // The track key of the subtitle file; not new when a file of that language already stood beside the video and was kept.
    public sealed class SubtitleDownloadV1 : BaseResponse
    {
        public SubtitleDownloadV1(string key, bool isNew)
        {
            Key = key;
            IsNew = isNew;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.TrackKey))]
        public string Key { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsNew))]
        public bool IsNew { get; }
    }

    public sealed class PlaybackSubtitleV1 : BaseResponse, ITextOutput, IWindowOutput
    {
        public PlaybackSubtitleV1(string text, bool styled = false, long? untilMs = null)
        {
            UntilMs = untilMs;
            Text = text;
            ContentType = styled ? "text/x-ssa; charset=utf-8" : "text/vtt; charset=utf-8";
        }

        [JsonIgnore]
        public string Text { get; }

        [JsonIgnore]
        public string ContentType { get; }

        [JsonIgnore]
        public long? UntilMs { get; }
    }

    public sealed class PlaybackPlaylistV1 : BaseResponse, ITextOutput
    {
        public PlaybackPlaylistV1(string text)
        {
            Text = text;
        }

        [JsonIgnore]
        public string Text { get; }

        [JsonIgnore]
        public string ContentType => "application/vnd.apple.mpegurl";
    }

    public sealed class PlaybackItemV1 : BaseResponse
    {
        public PlaybackItemV1(long mediaAssetId, long workId, string canonicalTitle, MediaAssetType mediaAssetTypeId, WorkUnitType? workUnitTypeId, decimal? unitNumber,
            decimal? parentUnitNumber, string? unitTitle, long? resumePositionMs, long? previousMediaAssetId, long? nextMediaAssetId, long? durationMs = null)
        {
            DurationMs = durationMs;
            UnitTitle = unitTitle;
            PreviousMediaAssetId = previousMediaAssetId;
            NextMediaAssetId = nextMediaAssetId;
            MediaAssetId = mediaAssetId;
            WorkId = workId;
            CanonicalTitle = canonicalTitle;
            MediaAssetTypeId = mediaAssetTypeId;
            WorkUnitTypeId = workUnitTypeId;
            UnitNumber = unitNumber;
            ParentUnitNumber = parentUnitNumber;
            ResumePositionMs = resumePositionMs;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string CanonicalTitle { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.MediaAssetTypeId))]
        public MediaAssetType MediaAssetTypeId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.WorkUnitTypeId), false)]
        public WorkUnitType? WorkUnitTypeId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitNumber), false)]
        public decimal? UnitNumber { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitNumber), false)]
        public decimal? ParentUnitNumber { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.UnitTitle))]
        public string? UnitTitle { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs), false)]
        public long? ResumePositionMs { get; }

        // The neighbouring units of the same Work that can be played, e.g. the album's previous and next track.
        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id), false)]
        public long? PreviousMediaAssetId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id), false)]
        public long? NextMediaAssetId { get; }

        // The whole length of an audiobook, whose resume point counts over all parts; null for all else.
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.DurationMs))]
        public long? DurationMs { get; }
    }

    public sealed class StartPlaybackDataV1 : BaseData
    {
        public StartPlaybackDataV1(string[] containers, string[] videoCodecs, string[] audioCodecs, int? audioStreamIndex = null, PlaybackQuality? quality = null, int? audioOffsetMs = null, decimal? audioTempo = null, int? partNumber = null, long? positionMs = null, int? maxAudioChannels = null)
        {
            MaxAudioChannels = maxAudioChannels;
            PositionMs = positionMs;
            PartNumber = partNumber;
            AudioOffsetMs = audioOffsetMs;
            AudioTempo = audioTempo;
            Quality = quality;
            Containers = containers;
            VideoCodecs = videoCodecs;
            AudioCodecs = audioCodecs;
            AudioStreamIndex = audioStreamIndex;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.Formats))]
        public string[] Containers { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.Formats))]
        public string[] VideoCodecs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.Formats))]
        public string[] AudioCodecs { get; }

        // With more than two, a conversion keeps surround sound: Dolby tracks are passed on, others become AC-3 or AAC with up to six channels. Without it, stereo.
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.MaxAudioChannels), false)]
        public int? MaxAudioChannels { get; }

        // An audio track other than the file's default is delivered through a conversion.
        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.StreamIndex), false)]
        public int? AudioStreamIndex { get; }

        // The audio sync: moved against the picture by the offset and played at the tempo. Video time v plays the file's audio time (v - offset) * tempo; anything but
        // zero and one is delivered through a conversion. With neither given, what the profile last used on this file applies; with one given, the other is its default.
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.AudioOffsetMs), false)]
        public int? AudioOffsetMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.AudioTempo), false)]
        public decimal? AudioTempo { get; }

        // The part of an audiobook to play; without one the part the account is in.
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PartNumber), false)]
        public int? PartNumber { get; }

        // Where a song starts; without it at its beginning. Other media go on at the account's own place.
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs), false)]
        public long? PositionMs { get; }

        // This playback's own quality; the device's applies without one.
        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.PlaybackQuality), false)]
        public PlaybackQuality? Quality { get; }

        public override void Validate()
        {
            base.Validate();

            // Capability documents stay small.
            if (Containers.Length > 32 || VideoCodecs.Length > 32 || AudioCodecs.Length > 32 || Containers.Concat(VideoCodecs).Concat(AudioCodecs).Any(item => item.Length is 0 or > 32))
            {
                throw new DataValidationException(nameof(Containers), "out_of_range");
            }
        }
    }

    // The address a cast device plays this session from: the HLS playlist of a conversion or the file of a direct session, signed, ending with the session.
    public sealed class PlaybackCastV1 : BaseResponse
    {
        public PlaybackCastV1(string url)
        {
            Url = url;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.CastUrl))]
        public string Url { get; }
    }

    public sealed class CastPlaylistParametersV1 : BaseParameters
    {
        public CastPlaylistParametersV1(string castToken)
        {
            CastToken = castToken;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.CastToken))]
        public string CastToken { get; }
    }

    public sealed class CastSegmentParametersV1 : BaseParameters
    {
        public CastSegmentParametersV1(string castToken, int index)
        {
            CastToken = castToken;
            Index = index;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.CastToken))]
        public string CastToken { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.SegmentIndex))]
        public int Index { get; }
    }

    public sealed class CastPlaylistV1 : BaseResponse, ITextOutput, ICrossOriginOutput
    {
        public CastPlaylistV1(string text)
        {
            Text = text;
        }

        [JsonIgnore]
        public string Text { get; }

        [JsonIgnore]
        public string ContentType => "application/vnd.apple.mpegurl";
    }

    public sealed class CastStreamV1 : BaseResponse, IFileOutput, ICrossOriginOutput
    {
        public CastStreamV1(Stream content, string contentType)
        {
            Content = content;
            ContentType = contentType;
        }

        [JsonIgnore]
        public Stream Content { get; }

        [JsonIgnore]
        public string ContentType { get; }
    }

    public sealed class CastSubtitleParametersV1 : BaseParameters
    {
        public CastSubtitleParametersV1(string castToken, string key)
        {
            CastToken = castToken;
            Key = key;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.CastToken))]
        public string CastToken { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.TrackKey))]
        public string Key { get; }
    }

    public sealed class CastSubtitleV1 : BaseResponse, ITextOutput, ICrossOriginOutput
    {
        public CastSubtitleV1(string text)
        {
            Text = text;
        }

        [JsonIgnore]
        public string Text { get; }

        [JsonIgnore]
        public string ContentType => "text/vtt; charset=utf-8";
    }

    public sealed class CastSegmentV1 : BaseResponse, IFileOutput, ICrossOriginOutput
    {
        public CastSegmentV1(Stream content)
        {
            Content = content;
        }

        [JsonIgnore]
        public Stream Content { get; }

        [JsonIgnore]
        public string ContentType => "video/mp2t";
    }

    // The file of a playback as probed, and what a conversion does with its streams.
    public sealed class PlaybackFactsV1 : BaseResponse
    {
        public PlaybackFactsV1(PlaybackModeType playbackModeTypeId, string? container, long? bitRate, string? videoCodec, int? videoWidth, int? videoHeight, int? bitDepth, string? dynamicRange,
            string? audioCodec, int? audioChannels, string? audioLanguage, bool? copyVideo, bool? copyAudio, int? targetHeight, int? videoKilobits, int? audioKilobits, string? encoder)
        {
            PlaybackModeTypeId = playbackModeTypeId;
            Container = container;
            BitRate = bitRate;
            VideoCodec = videoCodec;
            VideoWidth = videoWidth;
            VideoHeight = videoHeight;
            BitDepth = bitDepth;
            DynamicRange = dynamicRange;
            AudioCodec = audioCodec;
            AudioChannels = audioChannels;
            AudioLanguage = audioLanguage;
            CopyVideo = copyVideo;
            CopyAudio = copyAudio;
            TargetHeight = targetHeight;
            VideoKilobits = videoKilobits;
            AudioKilobits = audioKilobits;
            Encoder = encoder;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PlaybackModeTypeId))]
        public PlaybackModeType PlaybackModeTypeId { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Container))]
        public string? Container { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.BitRate))]
        public long? BitRate { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Codec))]
        public string? VideoCodec { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Width))]
        public int? VideoWidth { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Height))]
        public int? VideoHeight { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.BitDepth))]
        public int? BitDepth { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.DynamicRange))]
        public string? DynamicRange { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Codec))]
        public string? AudioCodec { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Channels))]
        public int? AudioChannels { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Language))]
        public string? AudioLanguage { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.CopyVideo))]
        public bool? CopyVideo { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.CopyAudio))]
        public bool? CopyAudio { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.TargetHeight))]
        public int? TargetHeight { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.Kilobits))]
        public int? VideoKilobits { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.Kilobits))]
        public int? AudioKilobits { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.Encoder))]
        public string? Encoder { get; }
    }

    public sealed class PlaybackPlanV1 : BaseResponse
    {
        public PlaybackPlanV1(Guid playbackSessionId, PlaybackModeType playbackModeTypeId, string streamUrl, long resumePositionMs, long? durationMs, int? audioStreamIndex,
            PlaybackQuality quality, bool isReduced = false)
        {
            IsReduced = isReduced;
            AudioStreamIndex = audioStreamIndex;
            Quality = quality;
            PlaybackSessionId = playbackSessionId;
            PlaybackModeTypeId = playbackModeTypeId;
            StreamUrl = streamUrl;
            ResumePositionMs = resumePositionMs;
            DurationMs = durationMs;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PlaybackSessionId))]
        public Guid PlaybackSessionId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PlaybackModeTypeId))]
        public PlaybackModeType PlaybackModeTypeId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.StreamUrl), true)]
        public string StreamUrl { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs))]
        public long ResumePositionMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.DurationMs))]
        public long? DurationMs { get; }

        // The audio stream that plays; the quality that applies after the device's and the request's choice.
        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.StreamIndex), false)]
        public int? AudioStreamIndex { get; }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.PlaybackQuality))]
        public PlaybackQuality Quality { get; }

        // The audio sync this playback applies: the request's, else the one remembered for this file, else none (0 and 1).
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.AudioOffsetMs))]
        public int AudioOffsetMs { get; init; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.AudioTempo))]
        public decimal AudioTempo { get; init; } = 1m;

        // The server had no room for the wanted conversion and plays a lighter one.
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsReduced))]
        public bool IsReduced { get; }

        // The Owner's choices: seconds the player loads ahead, and seconds of a standing picture before it asks whether its session is still there.
        [DataField(typeof(TranscodeFields), nameof(TranscodeFields.BufferSeconds))]
        public int BufferSeconds { get; init; } = 120;

        [DataField(typeof(TranscodeFields), nameof(TranscodeFields.ReconnectSeconds))]
        public int ReconnectSeconds { get; init; } = 3;

        // Audiobooks only: the part that plays, its start within the whole, and the whole length when every part's is known.
        // The resume point and the duration above are those of the part.
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PartNumber), false)]
        public int? PartNumber { get; init; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PartNumber), false)]
        public int? PartCount { get; init; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs), false)]
        public long? PartOffsetMs { get; init; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.DurationMs))]
        public long? TotalDurationMs { get; init; }
    }

    public sealed class UpdatePlaybackDataV1 : BaseData
    {
        public UpdatePlaybackDataV1(long positionMs, long? durationMs, bool isEnded, bool isCompleted, bool isStarted = false)
        {
            IsStarted = isStarted;
            PositionMs = positionMs;
            DurationMs = durationMs;
            IsEnded = isEnded;
            IsCompleted = isCompleted;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs))]
        public long PositionMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.DurationMs))]
        public long? DurationMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsEnded))]
        public bool IsEnded { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsCompleted))]
        public bool IsCompleted { get; }

        // The item starts to play now: a session made ahead of time (a queued episode of a cast device) counts its time from here.
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsStarted))]
        public bool IsStarted { get; }

        public override void Validate()
        {
            base.Validate();

            // Completion is an explicit end of playback.
            if (IsCompleted && !IsEnded)
            {
                throw new DataValidationException(nameof(IsCompleted), "invalid_transition");
            }
        }
    }

    public sealed class PlaybackStreamV1 : BaseResponse, IFileOutput, IWindowOutput
    {
        public PlaybackStreamV1(Stream content, string contentType, long? untilMs = null)
        {
            UntilMs = untilMs;
            Content = content;
            ContentType = contentType;
        }

        [JsonIgnore]
        public Stream Content { get; }

        [JsonIgnore]
        public string ContentType { get; }

        [JsonIgnore]
        public long? UntilMs { get; }
    }

    // Seek thumbnails: one tile per interval, row by row on sheets of columns times rows.
    public sealed class TrickplayV1 : BaseResponse
    {
        public TrickplayV1(int intervalSeconds, int frames, int columns, int rows, int tileWidth, int tileHeight)
        {
            IntervalSeconds = intervalSeconds;
            Frames = frames;
            Columns = columns;
            Rows = rows;
            TileWidth = tileWidth;
            TileHeight = tileHeight;
        }

        [DataField(typeof(TrickplayFields), nameof(TrickplayFields.IntervalSeconds))]
        public int IntervalSeconds { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.TrickplayFrames))]
        public int Frames { get; }

        [DataField(typeof(TrickplayFields), nameof(TrickplayFields.Tiles))]
        public int Columns { get; }

        [DataField(typeof(TrickplayFields), nameof(TrickplayFields.Tiles))]
        public int Rows { get; }

        [DataField(typeof(TrickplayFields), nameof(TrickplayFields.Pixels))]
        public int TileWidth { get; }

        [DataField(typeof(TrickplayFields), nameof(TrickplayFields.Pixels))]
        public int TileHeight { get; }
    }

    public sealed class TrickplaySheetParametersV1 : BaseParameters
    {
        public TrickplaySheetParametersV1(long mediaAssetId, int sheet)
        {
            MediaAssetId = mediaAssetId;
            Sheet = sheet;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(TrickplayFields), nameof(TrickplayFields.Sheet))]
        public int Sheet { get; }
    }
}
