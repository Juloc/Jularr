using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Account;

namespace Jularr.Backend.Data.Logic.Session
{
    // A session of the base host, as the base verified it on this request: the base person, the base session and how long the old host's row may live.
    public sealed class BaseSessionParameters : BaseData
    {
        public BaseSessionParameters(Guid baseUserId, Guid baseSessionId, DateTime expiresAt)
        {
            BaseUserId = baseUserId;
            BaseSessionId = baseSessionId;
            ExpiresAt = expiresAt;
        }

        [DataField(typeof(AccountBaseUserFields), nameof(AccountBaseUserFields.BaseUserId))]
        public Guid BaseUserId { get; }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.BaseSessionId))]
        public Guid BaseSessionId { get; }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.ExpiresAt))]
        public DateTime ExpiresAt { get; }
    }

    // The account's row for that base session: what the principal of the request carries.
    public sealed class BaseSessionData : BaseData
    {
        public BaseSessionData(long accountId, Guid publicId, long rotationRevision)
        {
            AccountId = accountId;
            PublicId = publicId;
            RotationRevision = rotationRevision;
        }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.AccountId))]
        public long AccountId { get; }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.PublicId))]
        public Guid PublicId { get; }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.RotationRevision))]
        public long RotationRevision { get; }
    }
}
