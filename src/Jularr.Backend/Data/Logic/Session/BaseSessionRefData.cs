using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Account;

namespace Jularr.Backend.Data.Logic.Session
{
    // The base session a row of "AccountSessions" stands for, and whose it is.
    public sealed class BaseSessionRefData : BaseData
    {
        public BaseSessionRefData(Guid baseUserId, Guid baseSessionId)
        {
            BaseUserId = baseUserId;
            BaseSessionId = baseSessionId;
        }

        [DataField(typeof(AccountBaseUserFields), nameof(AccountBaseUserFields.BaseUserId))]
        public Guid BaseUserId { get; }

        [DataField(typeof(AccountSessionFields), nameof(AccountSessionFields.BaseSessionId))]
        public Guid BaseSessionId { get; }
    }
}
