using Jularr.Backend.Data.Admin.Network.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Network;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Instance;
using Jularr.Backend.Logic.Network;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.Admin.Network.V1
{
    // The switches of the /vpn page: which sources are reached only through a VPN tunnel. The three writers clear every route cache in the same request (VpnRouteCaches), so the very
    // next call of the source goes through the tunnel or waits for one, never over a route that was cached for the old choice. A LAN-only source has no switch.
    [ServiceEndpoint("GET", "/api/v1/admin/network/vpn/sources")]
    public sealed class ReadVpnSourcesV1 : AdminService<ReadVpnSourcesParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<VpnSourceV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadVpnSourcesParametersV1 parameters) => ModuleRequirement.All("Vpn");
        protected override ServicePermission GetPermission(ReadVpnSourcesParametersV1 parameters, Type resultType) => new("instance.settings.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sources = new List<VpnSourceV1>();

            // The switchable connections only (NetworkSources is the one list), grouped as the page shows them.
            var connections = new SqlStatement();
            connections.Statement =
                """
                SELECT
                    CASE
                        WHEN connection."AcquisitionConnectionTypeId" = 6 THEN 1
                        WHEN connection."AcquisitionConnectionTypeId" IN (1, 10) THEN 2
                        ELSE 3
                    END::smallint AS "GroupId",
                    connection."Id",
                    connection."Name",
                    connection."UseVpn",
                    connection."IsEnabled"
                FROM
                    "AcquisitionConnections" AS connection
                WHERE
                    connection."AcquisitionConnectionTypeId" IN (1, 3, 4, 5, 6, 10, 11)
                ORDER BY
                    1,
                    connection."Name",
                    connection."Id"
                LIMIT 500;
                """;
            sources.AddRange(await Context.ReadSql.ReadListAsync<VpnSourceV1>(connections, CancellationToken));

            var providers = new SqlStatement();
            providers.Statement =
                """
                SELECT
                    4::smallint AS "GroupId",
                    provider."Id",
                    provider."Key" AS "Name",
                    provider."UseVpn",
                    provider."IsEnabled"
                FROM
                    "Providers" AS provider
                ORDER BY
                    provider."Key",
                    provider."Id"
                LIMIT 200;
                """;
            sources.AddRange((await Context.ReadSql.ReadListAsync<VpnSourceV1>(providers, CancellationToken)).Where(provider => !NetworkSources.IsLanOnlyProvider(provider.Name)));

            sources.Add(new VpnSourceV1(VpnSourceGroup.Browser, 0, "browser", await Context.ReadBrowserUseVpnAsync(CancellationToken), true));
            return new BaseDataList<VpnSourceV1>(sources);
        }
    }

    [ServiceEndpoint("PUT", "/api/v1/admin/network/vpn/sources/connections/{acquisitionConnectionId:long}")]
    public sealed class SetConnectionVpnV1 : AdminService<SetConnectionVpnParametersV1, SetSourceVpnDataV1>
    {
        private readonly VpnRouteCaches _caches;
        private bool _browserSource;

        internal SetConnectionVpnV1(VpnRouteCaches caches) => _caches = caches;

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(SetConnectionVpnParametersV1 parameters) => ModuleRequirement.All("Vpn");
        protected override ServicePermission GetPermission(SetConnectionVpnParametersV1 parameters, Type resultType) => new("instance.settings.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            var type = await Context.SetConnectionUseVpnAsync(new ConnectionVpnData(Parameters.AcquisitionConnectionId, Data.UseVpn), CancellationToken);
            _browserSource = type == AcquisitionConnectionType.AnnasArchive;
            return new UpdateResult(true);
        }

        protected override void OnCommitted() => _caches.SourceChangedAsync(_browserSource).GetAwaiter().GetResult();
    }

    [ServiceEndpoint("PUT", "/api/v1/admin/network/vpn/sources/providers/{providerId:long}")]
    public sealed class SetProviderVpnV1 : AdminService<SetProviderVpnParametersV1, SetSourceVpnDataV1>
    {
        private readonly VpnRouteCaches _caches;

        internal SetProviderVpnV1(VpnRouteCaches caches) => _caches = caches;

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(SetProviderVpnParametersV1 parameters) => ModuleRequirement.All("Vpn");
        protected override ServicePermission GetPermission(SetProviderVpnParametersV1 parameters, Type resultType) => new("instance.settings.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            await Context.SetProviderUseVpnAsync(new ProviderVpnData(Parameters.ProviderId, Data.UseVpn), CancellationToken);
            return new UpdateResult(true);
        }

        protected override void OnCommitted() => _caches.SourceChangedAsync().GetAwaiter().GetResult();
    }

    [ServiceEndpoint("PUT", "/api/v1/admin/network/vpn/sources/browser")]
    public sealed class SetBrowserVpnV1 : AdminService<SetBrowserVpnParametersV1, SetSourceVpnDataV1>
    {
        private readonly VpnRouteCaches _caches;

        internal SetBrowserVpnV1(VpnRouteCaches caches) => _caches = caches;

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(SetBrowserVpnParametersV1 parameters) => ModuleRequirement.All("Vpn");
        protected override ServicePermission GetPermission(SetBrowserVpnParametersV1 parameters, Type resultType) => new("instance.settings.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            await Context.SetBrowserUseVpnAsync(new BrowserVpnData(Data.UseVpn), CancellationToken);
            return new UpdateResult(true);
        }

        // No open direct connection of the browser survives the switch.
        protected override void OnCommitted() => _caches.BrowserChangedAsync().GetAwaiter().GetResult();
    }
}
