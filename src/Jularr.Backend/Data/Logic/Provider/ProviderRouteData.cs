using Jularr.Backend.Data.Common;

namespace Jularr.Backend.Data.Logic.Provider
{
    // Whether one provider is reached through a VPN tunnel.
    internal sealed class ProviderRouteData(string key, bool useVpn) : BaseData
    {
        public string Key { get; } = key;
        public bool UseVpn { get; } = useVpn;
    }
}
