using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Account;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Playback;
using Jularr.Backend.Data.Fields.Profile;

namespace Jularr.Backend.Data.Logic.Playback
{
    /// <summary>The TV app asking for its launches: its own device session and active profile.</summary>
    internal sealed class TvLaunchTargetData : BaseData
    {
        public TvLaunchTargetData(Guid targetPublicId, long targetRevision, long profileId)
        {
            TargetPublicId = targetPublicId;
            TargetRevision = targetRevision;
            ProfileId = profileId;
        }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.PublicId))]
        public Guid TargetPublicId { get; }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.RotationRevision))]
        public long TargetRevision { get; }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }
    }

    /// <summary>The phone or browser that asks a TV to play: its session, account and active profile.</summary>
    internal sealed class TvLaunchControllerData : BaseData
    {
        public TvLaunchControllerData(Guid controllerPublicId, long controllerRevision, long accountId, long profileId)
        {
            ControllerPublicId = controllerPublicId;
            ControllerRevision = controllerRevision;
            AccountId = accountId;
            ProfileId = profileId;
        }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.PublicId))]
        public Guid ControllerPublicId { get; }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.RotationRevision))]
        public long ControllerRevision { get; }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.AccountId))]
        public long AccountId { get; }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }
    }

    internal sealed class TvLaunchRequestData : BaseData
    {
        public TvLaunchRequestData(Guid launchId, Guid tvPublicId, long mediaAssetId)
        {
            LaunchId = launchId;
            TvPublicId = tvPublicId;
            MediaAssetId = mediaAssetId;
        }

        [DataField(typeof(TvLaunchFields), nameof(TvLaunchFields.Id))]
        public Guid LaunchId { get; }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.PublicId))]
        public Guid TvPublicId { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }
    }

    internal sealed class TvLaunchAttachData : BaseData
    {
        public TvLaunchAttachData(Guid launchId, Guid playbackSessionId, Guid grantId)
        {
            LaunchId = launchId;
            PlaybackSessionId = playbackSessionId;
            GrantId = grantId;
        }

        [DataField(typeof(TvLaunchFields), nameof(TvLaunchFields.Id))]
        public Guid LaunchId { get; }

        [DataField(typeof(PlaybackFields), nameof(PlaybackFields.PlaybackSessionId))]
        public Guid PlaybackSessionId { get; }

        [DataField(typeof(CompanionFields), nameof(CompanionFields.Id))]
        public Guid GrantId { get; }
    }

    internal sealed class TvLaunchIdData : BaseData
    {
        public TvLaunchIdData(Guid launchId)
        {
            LaunchId = launchId;
        }

        [DataField(typeof(TvLaunchFields), nameof(TvLaunchFields.Id))]
        public Guid LaunchId { get; }
    }

    internal sealed class TvPendingLaunchRow : BaseData
    {
        public TvPendingLaunchRow(Guid id, long mediaAssetId)
        {
            Id = id;
            MediaAssetId = mediaAssetId;
        }

        [DataField(typeof(TvLaunchFields), nameof(TvLaunchFields.Id))]
        public Guid Id { get; }

        [DataField(typeof(MediaAssetFields), nameof(MediaAssetFields.Id))]
        public long MediaAssetId { get; }
    }

    internal sealed class TvLaunchStateRow : BaseData
    {
        public TvLaunchStateRow(Guid id, bool isDelivered, bool isExpired, Guid? companionId)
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
}
