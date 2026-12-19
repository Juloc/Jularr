using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Account;
using Jularr.Backend.Data.Fields.Profile;

namespace Jularr.Backend.Data.Admin.Account.V1
{
    public sealed class ReadProfileChoicesParametersV1 : BaseParameters
    {
    }

    // Every profile with its account, for choosing one elsewhere (an account has exactly one).
    public sealed class ProfileChoiceV1 : BaseResponse
    {
        public ProfileChoiceV1(long profileId, string displayName, string accountName)
        {
            ProfileId = profileId;
            DisplayName = displayName;
            AccountName = accountName;
        }

        [DataField(typeof(AccountProfileFields), nameof(AccountProfileFields.ProfileId))]
        public long ProfileId { get; }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.DisplayName))]
        public string DisplayName { get; }

        [DataField(typeof(AccountFields), nameof(AccountFields.DisplayName))]
        public string AccountName { get; }
    }
}
