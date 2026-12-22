using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Account;
using Jularr.Backend.Data.Fields.Playback;

namespace Jularr.Backend.Data.Logic.Playback
{
    /// <summary>The phone (or browser) that steers: its own session and account.</summary>
    internal sealed class RemoteControllerData : BaseData
    {
        public RemoteControllerData(Guid controllerPublicId, long controllerRevision, long accountId)
        {
            ControllerPublicId = controllerPublicId;
            ControllerRevision = controllerRevision;
            AccountId = accountId;
        }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.PublicId))]
        public Guid ControllerPublicId { get; }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.RotationRevision))]
        public long ControllerRevision { get; }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.AccountId))]
        public long AccountId { get; }
    }

    internal sealed class RemoteTvIdData : BaseData
    {
        public RemoteTvIdData(Guid tvPublicId)
        {
            TvPublicId = tvPublicId;
        }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.PublicId))]
        public Guid TvPublicId { get; }
    }

    /// <summary>The TV's switch for phones; null keeps the last value it sent.</summary>
    internal sealed class RemoteSwitchData : BaseData
    {
        public RemoteSwitchData(bool? isAllowed)
        {
            IsAllowed = isAllowed;
        }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.IsAllowed), false)]
        public bool? IsAllowed { get; }
    }

    internal sealed class RemoteReportData : BaseData
    {
        public RemoteReportData(string screen, string state)
        {
            Screen = screen;
            State = state;
        }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Screen))]
        public string Screen { get; }

        // The whole report as the TV sent it (JSON).
        [DataField(typeof(RemoteStoredFields), nameof(RemoteStoredFields.State))]
        public string State { get; }
    }

    internal sealed class RemoteMarkRow : BaseData
    {
        public RemoteMarkRow(long targetSessionId, bool isAllowed)
        {
            TargetSessionId = targetSessionId;
            IsAllowed = isAllowed;
        }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.Id))]
        public long TargetSessionId { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.IsAllowed))]
        public bool IsAllowed { get; }
    }

    internal sealed class RemotePairRow : BaseData
    {
        public RemotePairRow(long targetSessionId, long controllerSessionId)
        {
            TargetSessionId = targetSessionId;
            ControllerSessionId = controllerSessionId;
        }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.Id))]
        public long TargetSessionId { get; }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.Id))]
        public long ControllerSessionId { get; }
    }

    internal sealed class RemoteStateRow : BaseData
    {
        public RemoteStateRow(long revision, DateTime? reportedAt, string? state)
        {
            Revision = revision;
            ReportedAt = reportedAt;
            State = state;
        }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.Revision))]
        public long Revision { get; }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.ReportedAt), false)]
        public DateTime? ReportedAt { get; }

        [DataField(typeof(RemoteStoredFields), nameof(RemoteStoredFields.State), false)]
        public string? State { get; }
    }

    internal sealed class RemoteWaitingRow : BaseData
    {
        public RemoteWaitingRow(bool isWaiting)
        {
            IsWaiting = isWaiting;
        }

        [DataField(typeof(RemoteFields), nameof(RemoteFields.IsWaiting))]
        public bool IsWaiting { get; }
    }
}
