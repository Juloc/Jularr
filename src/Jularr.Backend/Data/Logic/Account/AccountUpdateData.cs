using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.Fields.Account;

namespace Jularr.Backend.Data.Logic.Account
{
    internal sealed class AccountUpdateData : BaseData
    {
        public AccountUpdateData(long id, string displayName, AccountRoleType accountRoleTypeId, bool isEnabled, bool? mayConfirmSources = null, bool? transcodingPriority = null, bool? mayDownload = null)
        {
            MayDownload = mayDownload;
            MayConfirmSources = mayConfirmSources;
            TranscodingPriority = transcodingPriority;
            Id = id;
            DisplayName = displayName;
            AccountRoleTypeId = accountRoleTypeId;
            IsEnabled = isEnabled;
        }

        [DataField(typeof(AccountFields), nameof(AccountFields.Id))]
        public long Id { get; set; }

        [DataField(typeof(AccountFields), nameof(AccountFields.DisplayName))]
        public string DisplayName { get; set; }

        [DataField(typeof(AccountFields), nameof(AccountFields.AccountRoleTypeId))]
        public AccountRoleType AccountRoleTypeId { get; set; }

        [DataField(typeof(AccountFields), nameof(AccountFields.IsEnabled))]
        public bool IsEnabled { get; set; }

        [DataField(typeof(AccountFields), nameof(AccountFields.MayConfirmSources), false)]
        public bool? MayConfirmSources { get; set; }

        [DataField(typeof(AccountFields), nameof(AccountFields.TranscodingPriority), false)]
        public bool? TranscodingPriority { get; set; }

        [DataField(typeof(AccountFields), nameof(AccountFields.MayDownload), false)]
        public bool? MayDownload { get; set; }
    }

    internal sealed class AccountFlagsData : BaseData
    {
        public AccountFlagsData(long id, bool mayConfirmSources, bool transcodingPriority, bool? mayDownload = null)
        {
            MayDownload = mayDownload;
            Id = id;
            MayConfirmSources = mayConfirmSources;
            TranscodingPriority = transcodingPriority;
        }

        [DataField(typeof(AccountFields), nameof(AccountFields.Id))]
        public long Id { get; set; }

        [DataField(typeof(AccountFields), nameof(AccountFields.MayConfirmSources))]
        public bool MayConfirmSources { get; set; }

        [DataField(typeof(AccountFields), nameof(AccountFields.TranscodingPriority))]
        public bool TranscodingPriority { get; set; }

        [DataField(typeof(AccountFields), nameof(AccountFields.MayDownload), false)]
        public bool? MayDownload { get; set; }
    }
}
