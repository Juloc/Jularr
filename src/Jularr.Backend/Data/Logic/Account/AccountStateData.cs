using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.Fields.Account;

namespace Jularr.Backend.Data.Logic.Account
{
    // The role and state of an account.
    public sealed class AccountStateData : BaseData
    {
        public AccountStateData(AccountRoleType accountRoleTypeId, bool isEnabled)
        {
            AccountRoleTypeId = accountRoleTypeId;
            IsEnabled = isEnabled;
        }

        [DataField(typeof(AccountFields), nameof(AccountFields.AccountRoleTypeId))]
        public AccountRoleType AccountRoleTypeId { get; }

        [DataField(typeof(AccountFields), nameof(AccountFields.IsEnabled))]
        public bool IsEnabled { get; }
    }

    // A base person with the role and state of the account mapped to them.
    public sealed class MappedPersonData : BaseData
    {
        public MappedPersonData(Guid baseUserId, AccountRoleType accountRoleTypeId, bool isEnabled)
        {
            BaseUserId = baseUserId;
            AccountRoleTypeId = accountRoleTypeId;
            IsEnabled = isEnabled;
        }

        [DataField(typeof(AccountBaseUserFields), nameof(AccountBaseUserFields.BaseUserId))]
        public Guid BaseUserId { get; }

        [DataField(typeof(AccountFields), nameof(AccountFields.AccountRoleTypeId))]
        public AccountRoleType AccountRoleTypeId { get; }

        [DataField(typeof(AccountFields), nameof(AccountFields.IsEnabled))]
        public bool IsEnabled { get; }
    }
}
