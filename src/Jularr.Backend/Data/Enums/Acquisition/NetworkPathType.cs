namespace Jularr.Backend.Data.Enums.Acquisition
{
    // Which network a download client's traffic uses, as seen from Jularr: through its own VPN tunnel, straight from the host, or in the network of an external program.
    public enum NetworkPathType : byte
    {
        Vpn = 1,
        Direct = 2,
        External = 3
    }
}
