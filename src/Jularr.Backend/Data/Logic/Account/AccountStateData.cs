using System.Text.Json.Serialization;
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

    // A base person and a moment, to ask what base's history holds for them since then.
    public sealed class PersonSinceParameters : BaseData
    {
        public PersonSinceParameters(Guid baseUserId, DateTime changedAt)
        {
            BaseUserId = baseUserId;
            ChangedAt = changedAt;
        }

        [DataField(typeof(AccountBaseUserFields), nameof(AccountBaseUserFields.BaseUserId))]
        public Guid BaseUserId { get; }

        [DataField(typeof(AccountPasswordFields), nameof(AccountPasswordFields.ChangedAt))]
        public DateTime ChangedAt { get; }
    }

    // The password this host still holds for a base person, and when it was last changed here.
    public sealed class MappedPasswordData : BaseData
    {
        public MappedPasswordData(Guid baseUserId, string passwordHash, DateTime changedAt)
        {
            BaseUserId = baseUserId;
            PasswordHash = passwordHash;
            ChangedAt = changedAt;
        }

        [DataField(typeof(AccountBaseUserFields), nameof(AccountBaseUserFields.BaseUserId))]
        public Guid BaseUserId { get; }

        [JsonIgnore]
        [DataField(typeof(AccountPasswordFields), nameof(AccountPasswordFields.PasswordHash))]
        public string PasswordHash { get; }

        [DataField(typeof(AccountPasswordFields), nameof(AccountPasswordFields.ChangedAt))]
        public DateTime ChangedAt { get; }
    }
}
