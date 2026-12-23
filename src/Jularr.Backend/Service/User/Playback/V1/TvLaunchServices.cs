using System.Security;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Playback.V1
{
    /// <summary>The account's Jularr TVs that are open on this profile right now: the targets of "Play on TV".</summary>
    [ServiceEndpoint("GET", "/api/v1/playback/tvs", RateLimit = "companion-read")]
    public sealed class ReadTvTargetsV1 : UserService<TvTargetsParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<TvTargetV1>>()];
        protected override ModuleRequirement GetInstanceModules(TvTargetsParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(TvTargetsParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                $"""
                SELECT
                    target."PublicId" AS "Id",
                    target."DeviceName" AS "Name"
                FROM
                    "AccountSessions" AS target
                    JOIN "PlaybackLaunchTargets" AS open ON open."SessionId" = target."Id"
                    JOIN "Accounts" AS account ON account."Id" = target."AccountId"
                WHERE
                    target."AccountId" = @AccountId
                    AND target."PublicId" <> @ControllerPublicId
                    AND target."ActiveProfileId" = @ProfileId
                    AND target."DevicePlatform" = 'AndroidTV'
                    AND target."RevokedAt" IS NULL
                    AND target."ExpiresAt" > statement_timestamp()
                    AND target."CredentialRevision" = account."CredentialRevision"
                    AND account."IsEnabled"
                    AND open."SessionRevision" = target."RotationRevision"
                    AND open."PolledAt" > statement_timestamp() - interval '{TvLaunchLogic.OnlineSeconds} seconds'
                ORDER BY
                    target."DeviceName",
                    target."Id"
                LIMIT 25;
                """;
            sql.Parameters.Add(Controller());
            return new BaseDataList<TvTargetV1>(await Context.ReadSql.ReadListAsync<TvTargetV1>(sql, CancellationToken));
        }

        private TvLaunchControllerData Controller() =>
            new(Auth.SessionPublicId!.Value, Auth.SessionRevision!.Value, Auth.AccountId!.Value, Auth.ProfileId!.Value);
    }

    [ServiceEndpoint("POST", "/api/v1/playback/tvs/{tvId:guid}/launches", RateLimit = "companion-claim")]
    public sealed class StartTvLaunchV1 : UserService<TvTargetParametersV1, StartTvLaunchDataV1>
    {
        private readonly RemoteSignals _signals;

        internal StartTvLaunchV1(RemoteSignals signals) => _signals = signals;

        // A TV that waits in remote/next takes the launch at once.
        protected override void OnCommitted() => _signals.Notify(Parameters.TvId, RemoteSignalKind.Commands);

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Create;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<TvLaunchV1>()];
        protected override ModuleRequirement GetInstanceModules(TvTargetParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(TvTargetParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnCreate()
        {
            var id = await Context.QueueTvLaunchAsync(
                new TvLaunchControllerData(Auth.SessionPublicId!.Value, Auth.SessionRevision!.Value, Auth.AccountId!.Value, Auth.ProfileId!.Value),
                new TvLaunchRequestData(Guid.NewGuid(), Parameters.TvId, Data.MediaAssetId), CancellationToken);
            return new TvLaunchV1(id);
        }
    }

    /// <summary>The phone follows its launch: taken by the TV, expired unseen, or playing with a remote to use.</summary>
    [ServiceEndpoint("GET", "/api/v1/playback/launches/{launchId:guid}", RateLimit = "companion-read")]
    public sealed class ReadTvLaunchV1 : UserService<TvLaunchParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<TvLaunchStateV1>()];
        protected override ModuleRequirement GetInstanceModules(TvLaunchParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(TvLaunchParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    launch."Id",
                    launch."DeliveredAt" IS NOT NULL AS "IsDelivered",
                    launch."DeliveredAt" IS NULL AND launch."ExpiresAt" <= statement_timestamp() AS "IsExpired",
                    launch."CompanionGrantId" AS "CompanionId"
                FROM
                    "PlaybackLaunches" AS launch
                    JOIN "AccountSessions" AS controller ON controller."Id" = launch."ControllerSessionId"
                WHERE
                    launch."Id" = @LaunchId
                    AND controller."PublicId" = @ControllerPublicId
                    AND controller."RotationRevision" = launch."ControllerSessionRevision"
                    AND controller."RotationRevision" = @ControllerRevision
                    AND controller."ActiveProfileId" = launch."ProfileId"
                    AND controller."ActiveProfileId" = @ProfileId
                    AND controller."AccountId" = @AccountId
                    AND controller."RevokedAt" IS NULL;
                """;
            sql.Parameters.Add(new TvLaunchIdData(Parameters.LaunchId));
            sql.Parameters.Add(new TvLaunchControllerData(Auth.SessionPublicId!.Value, Auth.SessionRevision!.Value, Auth.AccountId!.Value,
                Auth.ProfileId!.Value));
            var row = await Context.ReadSql.ReadOptionalAsync<TvLaunchStateRow>(sql, CancellationToken)
                ?? throw new KeyNotFoundException("The launch is unavailable.");
            return new TvLaunchStateV1(row.Id, row.IsDelivered, row.IsExpired, row.CompanionId);
        }
    }

    /// <summary>The open TV app asks every few seconds; asking lists it as a target and hands it the next launch once.</summary>
    [ServiceEndpoint("POST", "/api/v1/playback/launches/next", RateLimit = "companion-read")]
    [SentByItself]
    public sealed class TakeNextTvLaunchV1 : UserService<NextTvLaunchParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Create;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<TvPendingLaunchV1>()];
        protected override ModuleRequirement GetInstanceModules(NextTvLaunchParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(NextTvLaunchParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnCreate()
        {
            if (!Auth.IsDevice) throw new SecurityException("Only a paired TV can take launches.");
            var launch = await Context.TakeNextTvLaunchAsync(
                new TvLaunchTargetData(Auth.SessionPublicId!.Value, Auth.SessionRevision!.Value, Auth.ProfileId!.Value), CancellationToken);
            return new TvPendingLaunchV1(launch?.Id, launch?.MediaAssetId);
        }
    }

    [ServiceEndpoint("PUT", "/api/v1/playback/launches/{launchId:guid}/session")]
    public sealed class AttachTvLaunchV1 : UserService<TvLaunchParametersV1, AttachTvLaunchDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(TvLaunchParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(TvLaunchParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            if (!Auth.IsDevice) throw new SecurityException("Only the TV can link its playback to a launch.");
            await Context.AttachTvLaunchAsync(
                new TvLaunchTargetData(Auth.SessionPublicId!.Value, Auth.SessionRevision!.Value, Auth.ProfileId!.Value),
                new TvLaunchAttachData(Parameters.LaunchId, Data.PlaybackSessionId, Guid.NewGuid()), CancellationToken);
            return new UpdateResult(true);
        }
    }
}
