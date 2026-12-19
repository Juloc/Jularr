using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Fields.Acquisition;
using Jularr.Backend.Data.Fields.Instance;
using Jularr.Backend.Data.Fields.Provider;

namespace Jularr.Backend.Data.Logic.Network
{
    // One acquisition connection's VPN choice to write.
    internal sealed class ConnectionVpnData(long id, bool useVpn) : BaseData
    {
        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.Id))]
        public long Id { get; } = id;

        [DataField(typeof(AcquisitionConnectionFields), nameof(AcquisitionConnectionFields.UseVpn))]
        public bool UseVpn { get; } = useVpn;
    }

    internal sealed class ConnectionTypeData(AcquisitionConnectionType acquisitionConnectionTypeId) : BaseData
    {
        public AcquisitionConnectionType AcquisitionConnectionTypeId { get; } = acquisitionConnectionTypeId;
    }

    // One provider's VPN choice to write.
    internal sealed class ProviderVpnData(long id, bool useVpn) : BaseData
    {
        [DataField(typeof(ProviderFields), nameof(ProviderFields.Id))]
        public long Id { get; } = id;

        [DataField(typeof(ProviderFields), nameof(ProviderFields.UseVpn))]
        public bool UseVpn { get; } = useVpn;
    }

    internal sealed class ProviderKeyData(string key) : BaseData
    {
        public string Key { get; } = key;
    }

    // The browser's choice to write (the instance settings' one row).
    internal sealed class BrowserVpnData(bool browserUseVpn) : BaseData
    {
        [DataField(typeof(InstanceSettingsFields), nameof(InstanceSettingsFields.BrowserUseVpn))]
        public bool BrowserUseVpn { get; } = browserUseVpn;
    }

    // Which enabled Usenet server or direct source uses a VPN, to tell a download client's path.
    internal sealed class SourceVpnData(AcquisitionConnectionType acquisitionConnectionTypeId, bool useVpn) : BaseData
    {
        public AcquisitionConnectionType AcquisitionConnectionTypeId { get; } = acquisitionConnectionTypeId;
        public bool UseVpn { get; } = useVpn;
    }
}
