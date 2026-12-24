using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Account;

namespace Jularr.Backend.Data.Logic.Offline
{
    // The account's switch for keeping films and episodes on a device.
    internal sealed class OfflineRightData : BaseData
    {
        public OfflineRightData(bool mayDownload)
        {
            MayDownload = mayDownload;
        }

        [DataField(typeof(AccountFields), nameof(AccountFields.MayDownload))]
        public bool MayDownload { get; }
    }

    internal sealed class OfflineAccountData : BaseData
    {
        public OfflineAccountData(long id)
        {
            Id = id;
        }

        [DataField(typeof(AccountFields), nameof(AccountFields.Id))]
        public long Id { get; }
    }
}
