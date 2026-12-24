using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Account;

namespace Jularr.Backend.Data.Logic.Download
{
    // The account's switch for keeping films and episodes on a device.
    internal sealed class DownloadRightData : BaseData
    {
        public DownloadRightData(bool mayDownload)
        {
            MayDownload = mayDownload;
        }

        [DataField(typeof(AccountFields), nameof(AccountFields.MayDownload))]
        public bool MayDownload { get; }
    }

    internal sealed class DownloadAccountData : BaseData
    {
        public DownloadAccountData(long id)
        {
            Id = id;
        }

        [DataField(typeof(AccountFields), nameof(AccountFields.Id))]
        public long Id { get; }
    }
}
