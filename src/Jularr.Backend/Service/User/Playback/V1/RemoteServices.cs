using System.Security;
using System.Text.Json;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Playback.V1
{
    /// <summary>Every Jularr TV signed in to this account: the targets of the phone remote.</summary>
    [ServiceEndpoint("GET", "/api/v1/remote/tvs", RateLimit = ServiceApi.RemoteRateLimit)]
    [SentByItself]
    public sealed class ReadRemoteTvsV1 : UserService<RemoteParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<RemoteTvV1>>()];
        protected override ModuleRequirement GetInstanceModules(RemoteParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(RemoteParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead() => new BaseDataList<RemoteTvV1>(await Context.ReadRemoteTvsAsync(
            new RemoteControllerData(Auth.SessionPublicId!.Value, Auth.SessionRevision!.Value, Auth.AccountId!.Value), null, CancellationToken));
    }

    [ServiceEndpoint("POST", "/api/v1/remote/tvs/{tvId:guid}/commands", RateLimit = ServiceApi.RemoteRateLimit)]
    public sealed class QueueRemoteCommandV1 : UserService<RemoteTvParametersV1, RemoteCommandDataV1>
    {
        private readonly RemoteSignals _signals;

        internal QueueRemoteCommandV1(RemoteSignals signals) => _signals = signals;

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Create;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<RemoteCommandQueuedV1>()];
        protected override ModuleRequirement GetInstanceModules(RemoteTvParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(RemoteTvParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnCreate()
        {
            if (!_signals.TryCountCommand(Auth.SessionPublicId!.Value)) throw new ServiceUnavailableException("rate_limit_exceeded");
            await Context.QueueRemoteCommandAsync(new RemoteControllerData(Auth.SessionPublicId!.Value, Auth.SessionRevision!.Value, Auth.AccountId!.Value),
                new RemoteTvIdData(Parameters.TvId), Data, CancellationToken);
            return new RemoteCommandQueuedV1(Data.Id);
        }

        protected override void OnCommitted() => _signals.Notify(Parameters.TvId, RemoteSignalKind.Commands);
    }

    /// <summary>The TV's state: at once when its revision is not the one the phone holds, else when it changes or after the wait.</summary>
    [ServiceEndpoint("GET", "/api/v1/remote/tvs/{tvId:guid}/state", RateLimit = ServiceApi.RemoteRateLimit)]
    [SentByItself]
    public sealed class ReadRemoteStateV1 : UserService<RemoteStateParametersV1>
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        private readonly RemoteSignals _signals;
        private readonly TimeProvider _time;

        internal ReadRemoteStateV1(RemoteSignals signals, TimeProvider time)
        {
            _signals = signals;
            _time = time;
        }

        protected override bool IsTimed => false;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<RemoteStateV1>()];
        protected override ModuleRequirement GetInstanceModules(RemoteStateParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(RemoteStateParametersV1 parameters, Type resultType) => new("profile.playback");

        // The wait holds no database connection: each look is a short batch of its own, which checks both sessions again.
        protected override async Task<object?> OnPrepareAsync()
        {
            var controller = new RemoteControllerData(Auth.SessionPublicId!.Value, Auth.SessionRevision!.Value, Auth.AccountId!.Value);
            var tv = new RemoteTvIdData(Parameters.TvId);
            var wait = TimeSpan.FromSeconds(Parameters.WaitSeconds ?? 0);
            var started = _time.GetTimestamp();
            using var waiter = _signals.Listen(Parameters.TvId, RemoteSignalKind.State, Auth.SessionPublicId!.Value);
            while (true)
            {
                var row = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadRemoteStateAsync(controller, tv, ct), CancellationToken, SqlAccessMode.ReadOnly);
                var left = wait - _time.GetElapsedTime(started);
                if (row.Revision != Parameters.After || left <= TimeSpan.Zero || waiter.IsReleased) return row;
                await waiter.WaitAsync(left, CancellationToken);
            }
        }

        protected override Task<IServiceOutput> OnRead()
        {
            var row = (RemoteStateRow)Prepared!;
            var state = row.State is null ? null : JsonSerializer.Deserialize<RemoteStateDataV1>(row.State, Json);
            return Task.FromResult<IServiceOutput>(new RemoteStateV1(row.Revision, row.ReportedAt, state?.Screen, state?.IsPlaying ?? false, state?.Speed ?? 1m,
                state?.HasPrevious ?? false, state?.HasNext ?? false, state?.AudioTracks ?? new([]), state?.SubtitleTracks ?? new([]), state?.Chapters ?? new([]),
                state?.Title, state?.Subtitle, state?.WorkId, state?.MediaAssetId, state?.PositionMs, state?.DurationMs, state?.TextInput));
        }
    }

    /// <summary>
    /// The one call of an open TV app: it lists the TV as open, waits for work and hands out each command and the next "Play on TV" launch once.
    /// </summary>
    [ServiceEndpoint("POST", "/api/v1/remote/next", RateLimit = ServiceApi.RemoteRateLimit)]
    [SentByItself]
    public sealed class TakeRemoteNextV1 : UserService<RemoteParametersV1, RemoteNextDataV1>
    {
        // While it waits the TV is marked open again this often: below the window of the old launch list.
        private static readonly TimeSpan MarkEvery = TimeSpan.FromSeconds(10);

        private readonly RemoteSignals _signals;
        private readonly TimeProvider _time;

        internal TakeRemoteNextV1(RemoteSignals signals, TimeProvider time)
        {
            _signals = signals;
            _time = time;
        }

        protected override bool IsTimed => false;
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<RemoteNextV1>()];
        protected override ModuleRequirement GetInstanceModules(RemoteParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(RemoteParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnExecute()
        {
            if (!Auth.IsDevice) throw new SecurityException("Only a paired TV can take commands.");
            var tv = new TvLaunchTargetData(Auth.SessionPublicId!.Value, Auth.SessionRevision!.Value, Auth.ProfileId!.Value);
            var wait = TimeSpan.FromSeconds(Data.WaitSeconds);
            var started = _time.GetTimestamp();
            using var waiter = _signals.Listen(Auth.SessionPublicId!.Value, RemoteSignalKind.Commands, Auth.SessionPublicId!.Value);
            var marked = started;
            var next = await TakeAsync(tv, new RemoteSwitchData(Data.IsAllowed));
            while (next.Commands.Count == 0 && next.Launch is null)
            {
                var left = wait - _time.GetElapsedTime(started);
                if (left <= TimeSpan.Zero) break;
                await waiter.WaitAsync(left, CancellationToken);
                if (waiter.IsReleased) break;
                if (_time.GetElapsedTime(marked) < MarkEvery
                    && !await Context.ExecuteBatchAsync((ctx, ct) => ctx.HasWaitingForTvAsync(tv, ct), CancellationToken, SqlAccessMode.ReadOnly)) continue;

                marked = _time.GetTimestamp();
                // The switch counts as the newest ask sent it, so an older wait never flips it back.
                next = await TakeAsync(tv, new RemoteSwitchData(null));
            }

            return next;
        }

        private Task<RemoteNextV1> TakeAsync(TvLaunchTargetData tv, RemoteSwitchData allowed) => Context.ExecuteBatchAsync(async (ctx, ct) =>
        {
            _ = await ctx.MarkRemoteTvAsync(tv, allowed, ct) ?? throw new SecurityException("Only a Jularr TV can take commands.");
            var commands = await ctx.TakeRemoteCommandsAsync(tv, ct);
            var launch = await ctx.TakeNextTvLaunchAsync(tv, ct);
            return new RemoteNextV1(new BaseDataList<RemoteCommandV1>(commands), launch is null ? null : new RemoteLaunchV1(launch.Id, launch.MediaAssetId));
        }, CancellationToken);
    }

    [ServiceEndpoint("PUT", "/api/v1/remote/state", RateLimit = ServiceApi.RemoteRateLimit)]
    [SentByItself]
    public sealed class ReportRemoteStateV1 : UserService<RemoteParametersV1, RemoteStateDataV1>
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        private readonly RemoteSignals _signals;

        internal ReportRemoteStateV1(RemoteSignals signals) => _signals = signals;

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(RemoteParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(RemoteParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            var tv = new TvLaunchTargetData(Auth.SessionPublicId!.Value, Auth.SessionRevision!.Value, Auth.ProfileId!.Value);
            if (!Auth.IsDevice || !await Context.ReportRemoteStateAsync(tv, new RemoteReportData(Data.Screen, JsonSerializer.Serialize(Data, Json)), CancellationToken))
                throw new SecurityException("Only a Jularr TV can report its state.");
            return new UpdateResult(true);
        }

        protected override void OnCommitted() => _signals.Notify(Auth.SessionPublicId!.Value, RemoteSignalKind.State);
    }
}
