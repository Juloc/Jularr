using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Provider;

namespace Jularr.Backend.Data.Logic.Provider
{
    public sealed class ProviderParameters : BaseData
    {
        public ProviderParameters(string providerKey)
        {
            ProviderKey = providerKey;
        }

        [DataField(typeof(ProviderFields), nameof(ProviderFields.Key))]
        public string ProviderKey { get; }
    }

    public sealed class ProviderRunData : BaseData
    {
        public ProviderRunData(string providerKey, bool succeeded)
        {
            ProviderKey = providerKey;
            Succeeded = succeeded;
        }

        [DataField(typeof(ProviderFields), nameof(ProviderFields.Key))]
        public string ProviderKey { get; }

        [DataField(typeof(ProviderSyncFields), nameof(ProviderSyncFields.Succeeded))]
        public bool Succeeded { get; }
    }

    public sealed class ProviderData : BaseData
    {
        public ProviderData(long id)
        {
            Id = id;
        }

        [DataField(typeof(ProviderFields), nameof(ProviderFields.Id))]
        public long Id { get; }
    }
}
