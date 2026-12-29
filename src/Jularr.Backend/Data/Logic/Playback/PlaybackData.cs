using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Playback;
using Jularr.Backend.Data.Fields.Profile;
using Jularr.Backend.Data.Fields.Storage;

namespace Jularr.Backend.Data.Logic.Playback
{
    internal sealed class PlaybackSourceParameters : BaseData
    {
        public PlaybackSourceParameters(long mediaAssetId, long profileId, Guid? sessionPublicId = null)
        {
            MediaAssetId = mediaAssetId;
            ProfileId = profileId;
            SessionPublicId = sessionPublicId;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        // The device asking, for its music quality.
        [DataField(typeof(Fields.Account.AccountSessionFields), nameof(Fields.Account.AccountSessionFields.PublicId), false)]
        public Guid? SessionPublicId { get; }
    }

    internal sealed class PlaybackAudioSyncData : BaseData
    {
        public PlaybackAudioSyncData(long profileId, long storedFileId, int audioOffsetMs, decimal audioTempo)
        {
            ProfileId = profileId;
            StoredFileId = storedFileId;
            AudioOffsetMs = audioOffsetMs;
            AudioTempo = audioTempo;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id))]
        public long StoredFileId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.AudioOffsetMs))]
        public int AudioOffsetMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.AudioTempo))]
        public decimal AudioTempo { get; }
    }

    // The part of an audiobook to open; without one the asset's first file.
    internal sealed class PlaybackFileChoiceData : BaseData
    {
        public PlaybackFileChoiceData(long? storedFileId)
        {
            StoredFileId = storedFileId;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id), false)]
        public long? StoredFileId { get; }
    }

    // The session an update moved.
    internal sealed class PlaybackMovedSessionData : BaseData
    {
        public PlaybackMovedSessionData(long id, long storedFileId, bool isSong, bool isMoved)
        {
            IsMoved = isMoved;
            IsSong = isSong;
            Id = id;
            StoredFileId = storedFileId;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long Id { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id))]
        public long StoredFileId { get; }

        // The session plays music: no place to resume is kept for it.
        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.Flag))]
        public bool IsSong { get; }

        // The report names another place than the one before it.
        [DataField(typeof(MusicQueueFields), nameof(MusicQueueFields.Flag))]
        public bool IsMoved { get; }
    }

    // The place a player asks a song to start at.
    internal sealed class PlaybackStartPlaceData : BaseData
    {
        public PlaybackStartPlaceData(long? positionMs)
        {
            PositionMs = positionMs;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs), false)]
        public long? PositionMs { get; }
    }

    internal sealed class PlaybackSourceData : BaseData
    {
        public PlaybackSourceData(long storedFileId, string relativePath, string rootRelativePath, long storageMountId,
            string? wakeMacAddress, string? wakeBroadcastAddress, bool wakeOnDemand, long? durationMs, long? resumePositionMs, long? bitRate, PlaybackQuality playbackQuality,
            int? audioOffsetMs, decimal? audioTempo, long libraryRootId)
        {
            LibraryRootId = libraryRootId;
            AudioOffsetMs = audioOffsetMs;
            AudioTempo = audioTempo;
            BitRate = bitRate;
            PlaybackQuality = playbackQuality;
            StoredFileId = storedFileId;
            RelativePath = relativePath;
            RootRelativePath = rootRelativePath;
            StorageMountId = storageMountId;
            WakeMacAddress = wakeMacAddress;
            WakeBroadcastAddress = wakeBroadcastAddress;
            WakeOnDemand = wakeOnDemand;
            DurationMs = durationMs;
            ResumePositionMs = resumePositionMs;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id))]
        public long StoredFileId { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.RelativePath))]
        public string RelativePath { get; }

        [DataField(typeof(LibraryRootFields), nameof(LibraryRootFields.RelativePath))]
        public string RootRelativePath { get; }

        [DataField(typeof(LibraryRootFields), nameof(LibraryRootFields.Id))]
        public long LibraryRootId { get; }

        [DataField(typeof(StorageMountFields), nameof(StorageMountFields.Id))]
        public long StorageMountId { get; }

        [DataField(typeof(StorageMountFields), nameof(StorageMountFields.WakeMacAddress))]
        public string? WakeMacAddress { get; }

        [DataField(typeof(StorageMountFields), nameof(StorageMountFields.WakeBroadcastAddress))]
        public string? WakeBroadcastAddress { get; }

        [DataField(typeof(StorageMountFields), nameof(StorageMountFields.WakeOnDemand))]
        public bool WakeOnDemand { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.DurationMs))]
        public long? DurationMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs), false)]
        public long? ResumePositionMs { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.BitRate))]
        public long? BitRate { get; }

        // The profile's remembered audio sync of this file, none without one.
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.AudioOffsetMs), false)]
        public int? AudioOffsetMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.AudioTempo), false)]
        public decimal? AudioTempo { get; }

        // The playing device's music quality.
        [DataField(typeof(Fields.Account.AccountSessionFields), nameof(Fields.Account.AccountSessionFields.PlaybackQuality))]
        public PlaybackQuality PlaybackQuality { get; }
    }

    internal sealed class PlaybackTrackData : BaseData
    {
        public PlaybackTrackData(int streamIndex, MediaTrackType mediaTrackTypeId, string? codec, bool isDefault, string? language = null, int? height = null, int? channels = null, int? bitDepth = null,
            string? dynamicRange = null)
        {
            BitDepth = bitDepth;
            DynamicRange = dynamicRange;
            Channels = channels;
            StreamIndex = streamIndex;
            MediaTrackTypeId = mediaTrackTypeId;
            Codec = codec;
            IsDefault = isDefault;
            Language = language;
            Height = height;
        }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.StreamIndex))]
        public int StreamIndex { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.MediaTrackTypeId))]
        public MediaTrackType MediaTrackTypeId { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Codec))]
        public string? Codec { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.IsDefault))]
        public bool IsDefault { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Language))]
        public string? Language { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Height))]
        public int? Height { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Channels), false)]
        public int? Channels { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.BitDepth), false)]
        public int? BitDepth { get; }

        // HDR10, HLG, DV and so on as probed; none for a standard picture.
        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.DynamicRange), false)]
        public string? DynamicRange { get; }
    }

    internal sealed class PlaybackSessionCreationData : BaseData
    {
        public PlaybackSessionCreationData(Guid publicId, long profileId, long mediaAssetId, long storedFileId, PlaybackModeType playbackModeTypeId, long positionMs, Guid ownerPublicId, long ownerRevision)
        {
            PublicId = publicId;
            ProfileId = profileId;
            MediaAssetId = mediaAssetId;
            StoredFileId = storedFileId;
            PlaybackModeTypeId = playbackModeTypeId;
            PositionMs = positionMs;
            OwnerPublicId = ownerPublicId;
            OwnerRevision = ownerRevision;
        }

        // Chosen before the session exists, so the server's budget can hold its conversion first.
        [DataField(typeof(Fields.Account.AccountSessionFields), nameof(Fields.Account.AccountSessionFields.PublicId))]
        public Guid PublicId { get; }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id))]
        public long StoredFileId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PlaybackModeTypeId))]
        public PlaybackModeType PlaybackModeTypeId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs))]
        public long PositionMs { get; }

        [DataField(typeof(Fields.Account.AccountSessionFields), nameof(Fields.Account.AccountSessionFields.PublicId))]
        public Guid OwnerPublicId { get; }

        [DataField(typeof(Fields.Account.AccountSessionFields), nameof(Fields.Account.AccountSessionFields.RotationRevision))]
        public long OwnerRevision { get; }
    }

    internal sealed class PlaybackSessionIdData : BaseData
    {
        public PlaybackSessionIdData(Guid publicId)
        {
            PublicId = publicId;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PlaybackSessionId))]
        public Guid PublicId { get; }
    }

    internal sealed class PlaybackSessionLookupData : BaseData
    {
        public PlaybackSessionLookupData(Guid playbackSessionId, long profileId)
        {
            PlaybackSessionId = playbackSessionId;
            ProfileId = profileId;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PlaybackSessionId))]
        public Guid PlaybackSessionId { get; }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }
    }

    internal sealed class PlaybackSessionAssetData : BaseData
    {
        public PlaybackSessionAssetData(long mediaAssetId)
        {
            MediaAssetId = mediaAssetId;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }
    }

    internal sealed class PlaybackStreamData : BaseData
    {
        public PlaybackStreamData(string relativePath, string rootRelativePath, long storageMountId)
        {
            RelativePath = relativePath;
            RootRelativePath = rootRelativePath;
            StorageMountId = storageMountId;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.RelativePath))]
        public string RelativePath { get; }

        [DataField(typeof(LibraryRootFields), nameof(LibraryRootFields.RelativePath))]
        public string RootRelativePath { get; }

        [DataField(typeof(StorageMountFields), nameof(StorageMountFields.Id))]
        public long StorageMountId { get; }

    }

    internal sealed class PlaybackSessionFileData : BaseData
    {
        public PlaybackSessionFileData(string relativePath, string rootRelativePath, long storageMountId, PlaybackModeType playbackModeTypeId)
        {
            RelativePath = relativePath;
            RootRelativePath = rootRelativePath;
            StorageMountId = storageMountId;
            PlaybackModeTypeId = playbackModeTypeId;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.RelativePath))]
        public string RelativePath { get; }

        [DataField(typeof(LibraryRootFields), nameof(LibraryRootFields.RelativePath))]
        public string RootRelativePath { get; }

        [DataField(typeof(StorageMountFields), nameof(StorageMountFields.Id))]
        public long StorageMountId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PlaybackModeTypeId))]
        public PlaybackModeType PlaybackModeTypeId { get; }
    }

    internal sealed class PlaybackUpdateData : BaseData
    {
        public PlaybackUpdateData(Guid playbackSessionId, long profileId, long positionMs, long? durationMs, bool isEnded, bool isCompleted, bool isStarted)
        {
            IsStarted = isStarted;
            PlaybackSessionId = playbackSessionId;
            ProfileId = profileId;
            PositionMs = positionMs;
            DurationMs = durationMs;
            IsEnded = isEnded;
            IsCompleted = isCompleted;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PlaybackSessionId))]
        public Guid PlaybackSessionId { get; }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs))]
        public long PositionMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.DurationMs))]
        public long? DurationMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsEnded))]
        public bool IsEnded { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsCompleted))]
        public bool IsCompleted { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsStarted))]
        public bool IsStarted { get; }
    }

    // An audio or subtitle stream of the media file, or a subtitle file beside it.
    internal sealed class PlaybackTrackRowData : BaseData
    {
        public PlaybackTrackRowData(int? streamIndex, long? storedFileId, string? relativePath, MediaTrackType mediaTrackTypeId, string? codec, string? language, string? title, int? channels,
            bool isDefault, bool isForced, int? offsetMs, decimal? tempo)
        {
            OffsetMs = offsetMs;
            Tempo = tempo;
            StreamIndex = streamIndex;
            StoredFileId = storedFileId;
            RelativePath = relativePath;
            MediaTrackTypeId = mediaTrackTypeId;
            Codec = codec;
            Language = language;
            Title = title;
            Channels = channels;
            IsDefault = isDefault;
            IsForced = isForced;
        }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.StreamIndex), false)]
        public int? StreamIndex { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id), false)]
        public long? StoredFileId { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.RelativePath), false)]
        public string? RelativePath { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.MediaTrackTypeId))]
        public MediaTrackType MediaTrackTypeId { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Codec))]
        public string? Codec { get; }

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

        // The profile's remembered subtitle timing, none without one.
        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.SubtitleOffsetMs), false)]
        public int? OffsetMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.SubtitleTempo), false)]
        public decimal? Tempo { get; }
    }

    // Where a subtitle comes from: a subtitle file, or a text stream of the media file.
    // A stored marker with where it came from and how long the file is, for the player to leave out one that cannot be right.
    internal sealed class PlaybackMarkerRowData : BaseData
    {
        public PlaybackMarkerRowData(MediaMarkerKind mediaMarkerKindTypeId, MediaMarkerSource mediaMarkerSourceTypeId, long startMs, long endMs, long? durationMs)
        {
            MediaMarkerKindTypeId = mediaMarkerKindTypeId;
            MediaMarkerSourceTypeId = mediaMarkerSourceTypeId;
            StartMs = startMs;
            EndMs = endMs;
            DurationMs = durationMs;
        }

        [DataField(typeof(MediaMarkerFields), nameof(MediaMarkerFields.MediaMarkerKindTypeId))]
        public MediaMarkerKind MediaMarkerKindTypeId { get; }

        [DataField(typeof(MediaMarkerFields), nameof(MediaMarkerFields.MediaMarkerSourceTypeId))]
        public MediaMarkerSource MediaMarkerSourceTypeId { get; }

        [DataField(typeof(MediaMarkerFields), nameof(MediaMarkerFields.StartMs))]
        public long StartMs { get; }

        [DataField(typeof(MediaMarkerFields), nameof(MediaMarkerFields.EndMs))]
        public long EndMs { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.DurationMs))]
        public long? DurationMs { get; }
    }

    internal sealed class PlaybackSubtitleFileData : BaseData
    {
        public PlaybackSubtitleFileData(long storedFileId) => StoredFileId = storedFileId;

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id))]
        public long StoredFileId { get; }
    }

    internal sealed class PlaybackSubtitleStreamData : BaseData
    {
        public PlaybackSubtitleStreamData(int streamIndex, MediaTrackType mediaTrackTypeId, string? codec)
        {
            StreamIndex = streamIndex;
            MediaTrackTypeId = mediaTrackTypeId;
            Codec = codec;
        }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.StreamIndex))]
        public int StreamIndex { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.MediaTrackTypeId))]
        public MediaTrackType MediaTrackTypeId { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Codec))]
        public string? Codec { get; }
    }

    internal sealed class PlaybackSubtitleSourceData : BaseData
    {
        public PlaybackSubtitleSourceData(long storedFileId, string relativePath, DateTime modifiedAt, string rootRelativePath, long storageMountId, string? codec, string? language, bool isForced)
        {
            Language = language;
            IsForced = isForced;
            StoredFileId = storedFileId;
            RelativePath = relativePath;
            ModifiedAt = modifiedAt;
            RootRelativePath = rootRelativePath;
            StorageMountId = storageMountId;
            Codec = codec;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id))]
        public long StoredFileId { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.RelativePath))]
        public string RelativePath { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.ModifiedAt))]
        public DateTime ModifiedAt { get; }

        [DataField(typeof(LibraryRootFields), nameof(LibraryRootFields.RelativePath))]
        public string RootRelativePath { get; }

        [DataField(typeof(StorageMountFields), nameof(StorageMountFields.Id))]
        public long StorageMountId { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Codec))]
        public string? Codec { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Language))]
        public string? Language { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.IsForced))]
        public bool IsForced { get; }
    }

    // What a viewer chose as subtitles of a whole work: language, forced and styled of the shown track and of the second one.
    internal sealed class PlaybackSubtitleChoiceData : BaseData
    {
        public PlaybackSubtitleChoiceData(bool isShown, string? language, bool isForced, bool isStyled, bool hasSecond, string? secondLanguage, bool secondIsForced, bool secondIsStyled)
        {
            IsShown = isShown;
            Language = language;
            IsForced = isForced;
            IsStyled = isStyled;
            HasSecond = hasSecond;
            SecondLanguage = secondLanguage;
            SecondIsForced = secondIsForced;
            SecondIsStyled = secondIsStyled;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsSelected))]
        public bool IsShown { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Language))]
        public string? Language { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.IsForced))]
        public bool IsForced { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsStyled))]
        public bool IsStyled { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsSecond))]
        public bool HasSecond { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Language))]
        public string? SecondLanguage { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.IsForced))]
        public bool SecondIsForced { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.IsStyled))]
        public bool SecondIsStyled { get; }
    }

    internal sealed class PlaybackSubtitleLookupData : BaseData
    {
        public PlaybackSubtitleLookupData(long mediaAssetId, long profileId, int? streamIndex, long? storedFileId)
        {
            MediaAssetId = mediaAssetId;
            ProfileId = profileId;
            StreamIndex = streamIndex;
            StoredFileId = storedFileId;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.StreamIndex), false)]
        public int? StreamIndex { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id), false)]
        public long? StoredFileId { get; }
    }

    internal sealed class PlaybackSubtitleSyncData : BaseData
    {
        public PlaybackSubtitleSyncData(long profileId, long storedFileId, string trackKey, int offsetMs, decimal tempo)
        {
            ProfileId = profileId;
            StoredFileId = storedFileId;
            TrackKey = trackKey;
            OffsetMs = offsetMs;
            Tempo = tempo;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id))]
        public long StoredFileId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.TrackKey))]
        public string TrackKey { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.SubtitleOffsetMs))]
        public int OffsetMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.SubtitleTempo))]
        public decimal Tempo { get; }
    }

    internal sealed class TrickplayFileData : BaseData
    {
        public TrickplayFileData(int trickplayFrames, int width, int height)
        {
            TrickplayFrames = trickplayFrames;
            Width = width;
            Height = height;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.TrickplayFrames))]
        public int TrickplayFrames { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Width))]
        public int Width { get; }

        [DataField(typeof(MediaTrackFields), nameof(MediaTrackFields.Height))]
        public int Height { get; }
    }

    internal sealed class TrickplaySheetFileData : BaseData
    {
        public TrickplaySheetFileData(long id, int? trickplayFrames)
        {
            Id = id;
            TrickplayFrames = trickplayFrames;
        }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.Id))]
        public long Id { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.TrickplayFrames), false)]
        public int? TrickplayFrames { get; }
    }
}
