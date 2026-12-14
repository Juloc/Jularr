using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Account;

namespace Jularr.Backend.Data.Logic.Account
{
    public sealed class AccountSessionParameters : BaseData
    {
        public AccountSessionParameters(long accountId, Guid sessionPublicId)
        {
            AccountId = accountId;
            SessionPublicId = sessionPublicId;
        }

        [DataField(typeof(AccountFields), nameof(AccountFields.Id))]
        public long AccountId { get; }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.PublicId))]
        public Guid SessionPublicId { get; }
    }
}
