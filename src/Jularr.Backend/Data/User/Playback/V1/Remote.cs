using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Account;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Playback;

namespace Jularr.Backend.Data.User.Playback.V1
{
    /// <summary>A signed-in Jularr TV of this account, as the phone lists it.</summary>
    public sealed class RemoteTvV1 : BaseResponse
    {
        public RemoteTvV1(Guid id, string? name, bool isOpen, bool isAllowed, bool hasPlayer)
        {
            Id = id;
            Name = name;
            IsOpen = isOpen;
            IsAllowed = isAllowed;
            HasPlayer = hasPlayer;
        }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.PublicId))]
        public Guid Id { get; }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.DeviceName))]
        public string? Name { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.IsOpen))]
        public bool IsOpen { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.IsAllowed))]
        public bool IsAllowed { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.HasPlayer))]
        public bool HasPlayer { get; }
    }

    public sealed class RemoteParametersV1 : BaseParameters
    {
    }

    public sealed class RemoteTvParametersV1 : BaseParameters
    {
        public RemoteTvParametersV1(Guid tvId)
        {
            TvId = tvId;
        }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.PublicId))]
        public Guid TvId { get; }
    }

    public sealed class RemoteStateParametersV1 : BaseParameters
    {
        public RemoteStateParametersV1(Guid tvId, long? after = null, int? waitSeconds = null)
        {
            TvId = tvId;
            After = after;
            WaitSeconds = waitSeconds;
        }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.PublicId))]
        public Guid TvId { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Revision), false)]
        public long? After { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.WaitSeconds), false)]
        public int? WaitSeconds { get; }
    }

    /// <summary>One press or change of a phone. Which of the optional values counts depends on the type.</summary>
    public sealed class RemoteCommandDataV1 : BaseData
    {
        private static readonly string[] Types = ["key", "play", "pause", "seek", "previous", "next", "audio", "subtitle", "text", "submitText"];
        private static readonly string[] Keys = ["up", "down", "left", "right", "ok", "back", "home", "playPause"];

        public RemoteCommandDataV1(Guid id, string type, string? key = null, long? positionMs = null, string? trackKey = null, string? text = null)
        {
            Id = id;
            Type = type;
            Key = key;
            PositionMs = positionMs;
            TrackKey = trackKey;
            Text = text;
        }

        [DataField(typeof(TvLaunchFields), nameof(TvLaunchFields.Id))]
        public Guid Id { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Type))]
        public string Type { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Key))]
        public string? Key { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs), false)]
        public long? PositionMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.TrackKey), false)]
        public string? TrackKey { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Text))]
        public string? Text { get; }

        public override void Validate()
        {
            base.Validate();
            if (!Types.Contains(Type, StringComparer.Ordinal)) throw new DataValidationException(nameof(Type), "unknown_catalog_value");
            if (Type == "key" && !Keys.Contains(Key, StringComparer.Ordinal)) throw new DataValidationException(nameof(Key), "unknown_catalog_value");
            if (Type == "seek" && PositionMs is null) throw new DataValidationException(nameof(PositionMs), "required");
            if (Type == "audio" && TrackKey is null) throw new DataValidationException(nameof(TrackKey), "required");
        }
    }

    public sealed class RemoteCommandQueuedV1 : BaseResponse
    {
        public RemoteCommandQueuedV1(Guid id)
        {
            Id = id;
        }

        [DataField(typeof(TvLaunchFields), nameof(TvLaunchFields.Id))]
        public Guid Id { get; }
    }

    public sealed class RemoteNextDataV1 : BaseData
    {
        public RemoteNextDataV1(bool isAllowed, int waitSeconds)
        {
            IsAllowed = isAllowed;
            WaitSeconds = waitSeconds;
        }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.IsAllowed))]
        public bool IsAllowed { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.WaitSeconds))]
        public int WaitSeconds { get; }
    }

    public sealed class RemoteCommandV1 : BaseData
    {
        public RemoteCommandV1(Guid id, string type, string? key, long? positionMs, string? trackKey, string? text)
        {
            Id = id;
            Type = type;
            Key = key;
            PositionMs = positionMs;
            TrackKey = trackKey;
            Text = text;
        }

        [DataField(typeof(TvLaunchFields), nameof(TvLaunchFields.Id))]
        public Guid Id { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Type))]
        public string Type { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Key))]
        public string? Key { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs), false)]
        public long? PositionMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.TrackKey), false)]
        public string? TrackKey { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Text))]
        public string? Text { get; }
    }

    /// <summary>What the TV takes: the commands in their order and, if a phone asked "Play on TV", that launch.</summary>
    public sealed class RemoteNextV1 : BaseResponse
    {
        public RemoteNextV1(BaseDataList<RemoteCommandV1> commands, RemoteLaunchV1? launch)
        {
            Commands = commands;
            Launch = launch;
        }

        public BaseDataList<RemoteCommandV1> Commands { get; }

        public RemoteLaunchV1? Launch { get; }
    }

    public sealed class RemoteLaunchV1 : BaseData
    {
        public RemoteLaunchV1(Guid id, long mediaAssetId)
        {
            Id = id;
            MediaAssetId = mediaAssetId;
        }

        [DataField(typeof(TvLaunchFields), nameof(TvLaunchFields.Id))]
        public Guid Id { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }
    }

    public sealed class RemoteTrackV1 : BaseData
    {
        public RemoteTrackV1(string key, string name, bool isSelected, string? language = null)
        {
            Key = key;
            Name = name;
            IsSelected = isSelected;
            Language = language;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.TrackKey))]
        public string Key { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.TrackName))]
        public string Name { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.IsSelected))]
        public bool IsSelected { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Language))]
        public string? Language { get; }
    }

    public sealed class RemoteChapterV1 : BaseData
    {
        public RemoteChapterV1(long startMs, string? title = null)
        {
            StartMs = startMs;
            Title = title;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs))]
        public long StartMs { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Title))]
        public string? Title { get; }
    }

    public sealed class RemoteTextInputV1 : BaseData
    {
        public RemoteTextInputV1(string value)
        {
            Value = value;
        }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.InputValue))]
        public string Value { get; }
    }

    /// <summary>What the TV shows right now.</summary>
    public sealed class RemoteStateDataV1 : BaseData
    {
        public RemoteStateDataV1(string screen, bool isPlaying, decimal speed, bool hasPrevious, bool hasNext, BaseDataList<RemoteTrackV1> audioTracks,
            BaseDataList<RemoteTrackV1> subtitleTracks, BaseDataList<RemoteChapterV1> chapters, string? title = null, string? subtitle = null, long? workId = null,
            long? mediaAssetId = null, long? positionMs = null, long? durationMs = null, RemoteTextInputV1? textInput = null)
        {
            Screen = screen;
            IsPlaying = isPlaying;
            Speed = speed;
            HasPrevious = hasPrevious;
            HasNext = hasNext;
            AudioTracks = audioTracks;
            SubtitleTracks = subtitleTracks;
            Chapters = chapters;
            Title = title;
            Subtitle = subtitle;
            WorkId = workId;
            MediaAssetId = mediaAssetId;
            PositionMs = positionMs;
            DurationMs = durationMs;
            TextInput = textInput;
        }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Screen))]
        public string Screen { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.IsPlaying))]
        public bool IsPlaying { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Speed))]
        public decimal Speed { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.HasPrevious))]
        public bool HasPrevious { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.HasNext))]
        public bool HasNext { get; }

        public BaseDataList<RemoteTrackV1> AudioTracks { get; }

        public BaseDataList<RemoteTrackV1> SubtitleTracks { get; }

        public BaseDataList<RemoteChapterV1> Chapters { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Title))]
        public string? Title { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Title))]
        public string? Subtitle { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id), false)]
        public long? WorkId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id), false)]
        public long? MediaAssetId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs), false)]
        public long? PositionMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs), false)]
        public long? DurationMs { get; }

        public RemoteTextInputV1? TextInput { get; }

        public override void Validate()
        {
            base.Validate();
            if (Screen is not ("browse" or "player")) throw new DataValidationException(nameof(Screen), "unknown_catalog_value");
            if (AudioTracks is null || AudioTracks.Count > 100) throw new DataValidationException(nameof(AudioTracks), "out_of_range");
            if (SubtitleTracks is null || SubtitleTracks.Count > 200) throw new DataValidationException(nameof(SubtitleTracks), "out_of_range");
            if (Chapters is null || Chapters.Count > 500) throw new DataValidationException(nameof(Chapters), "out_of_range");
            AudioTracks.Validate(nameof(AudioTracks));
            SubtitleTracks.Validate(nameof(SubtitleTracks));
            Chapters.Validate(nameof(Chapters));
            TextInput?.Validate();
        }
    }

    /// <summary>The TV's last report with its revision; revision 0 and no screen while the TV never reported.</summary>
    public sealed class RemoteStateV1 : BaseResponse
    {
        public RemoteStateV1(long revision, DateTime? reportedAt, string? screen, bool isPlaying, decimal speed, bool hasPrevious, bool hasNext,
            BaseDataList<RemoteTrackV1> audioTracks, BaseDataList<RemoteTrackV1> subtitleTracks, BaseDataList<RemoteChapterV1> chapters, string? title, string? subtitle,
            long? workId, long? mediaAssetId, long? positionMs, long? durationMs, RemoteTextInputV1? textInput)
        {
            Revision = revision;
            ReportedAt = reportedAt;
            Screen = screen;
            IsPlaying = isPlaying;
            Speed = speed;
            HasPrevious = hasPrevious;
            HasNext = hasNext;
            AudioTracks = audioTracks;
            SubtitleTracks = subtitleTracks;
            Chapters = chapters;
            Title = title;
            Subtitle = subtitle;
            WorkId = workId;
            MediaAssetId = mediaAssetId;
            PositionMs = positionMs;
            DurationMs = durationMs;
            TextInput = textInput;
        }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Revision))]
        public long Revision { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.ReportedAt), false)]
        public DateTime? ReportedAt { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Screen), false)]
        public string? Screen { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.IsPlaying))]
        public bool IsPlaying { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Speed))]
        public decimal Speed { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.HasPrevious))]
        public bool HasPrevious { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.HasNext))]
        public bool HasNext { get; }

        public BaseDataList<RemoteTrackV1> AudioTracks { get; }

        public BaseDataList<RemoteTrackV1> SubtitleTracks { get; }

        public BaseDataList<RemoteChapterV1> Chapters { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Title))]
        public string? Title { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Title))]
        public string? Subtitle { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id), false)]
        public long? WorkId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id), false)]
        public long? MediaAssetId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs), false)]
        public long? PositionMs { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PositionMs), false)]
        public long? DurationMs { get; }

        public RemoteTextInputV1? TextInput { get; }
    }
}
