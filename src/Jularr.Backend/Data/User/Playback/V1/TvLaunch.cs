using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Account;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Playback;

namespace Jularr.Backend.Data.User.Playback.V1
{
    /// <summary>A paired Jularr TV of this account and profile whose app is open right now.</summary>
    public sealed class TvTargetV1 : BaseResponse
    {
        public TvTargetV1(Guid id, string? name)
        {
            Id = id;
            Name = name;
        }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.PublicId))]
        public Guid Id { get; }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.DeviceName))]
        public string? Name { get; }
    }

    public sealed class TvTargetsParametersV1 : BaseParameters
    {
    }

    public sealed class NextTvLaunchParametersV1 : BaseParameters
    {
    }

    public sealed class TvTargetParametersV1 : BaseParameters
    {
        public TvTargetParametersV1(Guid tvId)
        {
            TvId = tvId;
        }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.PublicId))]
        public Guid TvId { get; }
    }

    public sealed class StartTvLaunchDataV1 : BaseData
    {
        public StartTvLaunchDataV1(long mediaAssetId)
        {
            MediaAssetId = mediaAssetId;
        }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }
    }

    public sealed class TvLaunchParametersV1 : BaseParameters
    {
        public TvLaunchParametersV1(Guid launchId)
        {
            LaunchId = launchId;
        }

        [DataField(typeof(TvLaunchFields), nameof(TvLaunchFields.Id))]
        public Guid LaunchId { get; }
    }

    public sealed class TvLaunchV1 : BaseResponse
    {
        public TvLaunchV1(Guid id)
        {
            Id = id;
        }

        [DataField(typeof(TvLaunchFields), nameof(TvLaunchFields.Id))]
        public Guid Id { get; }
    }

    /// <summary>What the phone sees: the TV took the launch, and once it plays, the remote it may use.</summary>
    public sealed class TvLaunchStateV1 : BaseResponse
    {
        public TvLaunchStateV1(Guid id, bool isDelivered, bool isExpired, Guid? companionId)
        {
            Id = id;
            IsDelivered = isDelivered;
            IsExpired = isExpired;
            CompanionId = companionId;
        }

        [DataField(typeof(TvLaunchFields), nameof(TvLaunchFields.Id))]
        public Guid Id { get; }

        [DataField(typeof(TvLaunchFields), nameof(TvLaunchFields.IsDelivered))]
        public bool IsDelivered { get; }

        [DataField(typeof(TvLaunchFields), nameof(TvLaunchFields.IsExpired))]
        public bool IsExpired { get; }

        [DataField(typeof(TvLaunchFields), nameof(TvLaunchFields.CompanionId))]
        public Guid? CompanionId { get; }
    }

    /// <summary>What the TV takes: nothing (both null), or the asset a phone asked it to play.</summary>
    public sealed class TvPendingLaunchV1 : BaseResponse
    {
        public TvPendingLaunchV1(Guid? id, long? mediaAssetId)
        {
            Id = id;
            MediaAssetId = mediaAssetId;
        }

        [DataField(typeof(TvLaunchFields), nameof(TvLaunchFields.PendingId))]
        public Guid? Id { get; }

        [DataField(typeof(TvLaunchFields), nameof(TvLaunchFields.PendingMediaAssetId))]
        public long? MediaAssetId { get; }
    }

    public sealed class AttachTvLaunchDataV1 : BaseData
    {
        public AttachTvLaunchDataV1(Guid playbackSessionId)
        {
            PlaybackSessionId = playbackSessionId;
        }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PlaybackSessionId))]
        public Guid PlaybackSessionId { get; }
    }
}
