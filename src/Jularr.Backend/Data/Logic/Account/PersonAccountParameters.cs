using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Account;

namespace Jularr.Backend.Data.Logic.Account
{
    // A base person, to find the account that "AccountBaseUsers" maps it to.
    public sealed class PersonParameters : BaseData
    {
        public PersonParameters(Guid baseUserId)
        {
            BaseUserId = baseUserId;
        }

        [DataField(typeof(AccountBaseUserFields), nameof(AccountBaseUserFields.BaseUserId))]
        public Guid BaseUserId { get; }
    }

    // The account's role to set (the person-changed hook of Jularr.Web).
    public sealed class AccountRoleParameters : BaseData
    {
        public AccountRoleParameters(long accountId, Enums.Account.AccountRoleType accountRoleTypeId)
        {
            AccountId = accountId;
            AccountRoleTypeId = accountRoleTypeId;
        }

        [DataField(typeof(AccountFields), nameof(AccountFields.Id))]
        public long AccountId { get; }

        [DataField(typeof(AccountFields), nameof(AccountFields.AccountRoleTypeId))]
        public Enums.Account.AccountRoleType AccountRoleTypeId { get; }
    }

    // A base person and the account made for it, to store the mapping of "AccountBaseUsers" (a person who joined through base).
    public sealed class PersonAccountParameters : BaseData
    {
        public PersonAccountParameters(long accountId, Guid baseUserId)
        {
            AccountId = accountId;
            BaseUserId = baseUserId;
        }

        [DataField(typeof(AccountBaseUserFields), nameof(AccountBaseUserFields.AccountId))]
        public long AccountId { get; }

        [DataField(typeof(AccountBaseUserFields), nameof(AccountBaseUserFields.BaseUserId))]
        public Guid BaseUserId { get; }
    }
}
