using Jularr.Backend.Data.Enums.Provider;

namespace Jularr.Backend.Data.Fields.Provider
{
    public static class ProviderSyncFields
    {
        public static readonly EnumField ProviderSyncTypeId = new(typeof(ProviderSyncType));
        public static readonly BoolField Succeeded = new();
    }
}
