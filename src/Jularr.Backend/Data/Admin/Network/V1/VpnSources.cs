using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Acquisition;
using Jularr.Backend.Data.Fields.Instance;
using Jularr.Backend.Data.Fields.Provider;

namespace Jularr.Backend.Data.Admin.Network.V1
{
    // The groups of the /vpn page, in its order.
    public enum VpnSourceGroup : byte
    {
        UsenetServer = 1,
        Indexer = 2,
        DirectSource = 3,
        Provider = 4,
        Browser = 5
    }

    public sealed class ReadVpnSourcesParametersV1 : BaseParameters
    {
    }

    public sealed class SetConnectionVpnParametersV1(long acquisitionConnectionId) : BaseParameters
    {
        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.Id))]
        public long AcquisitionConnectionId { get; } = acquisitionConnectionId;
    }

    public sealed class SetProviderVpnParametersV1(long providerId) : BaseParameters
    {
        [DataField(typeof(ProviderFields), nameof(ProviderFields.Id))]
        public long ProviderId { get; } = providerId;
    }

    public sealed class SetBrowserVpnParametersV1 : BaseParameters
    {
    }

    public sealed class SetSourceVpnDataV1(bool useVpn) : BaseData
    {
        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.UseVpn))]
        public bool UseVpn { get; } = useVpn;
    }

    // One source that can go through the VPN, with its choice. A LAN-only source is not here. The browser is one row with id 0.
    public sealed class VpnSourceV1(VpnSourceGroup groupId, long id, string name, bool useVpn, bool isEnabled) : BaseResponse
    {
        public VpnSourceGroup GroupId { get; } = groupId;
        public long Id { get; } = id;
        public string Name { get; } = name;
        public bool UseVpn { get; } = useVpn;
        public bool IsEnabled { get; } = isEnabled;
    }
}
