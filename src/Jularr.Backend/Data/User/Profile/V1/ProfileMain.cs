using System.Text.Json.Serialization;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Profile;
using Jularr.Backend.Data.Logic.Session;
using Jularr.Backend.Data.Public.Authentication.V1;

namespace Jularr.Backend.Data.User.Profile.V1
{
    // An account has exactly one profile, its hidden main profile. The TV and phone apps still ask for the list and select the profile they find.
    public sealed class ReadProfilesParametersV1 : BaseParameters
    {
        public ReadProfilesParametersV1(int page = 1, int pageSize = 25)
        {
            Page = page;
            PageSize = pageSize;
        }

        public int Page { get; }
        public int PageSize { get; }
    }

    public sealed class SelectProfileParametersV1 : BaseParameters
    {
        public SelectProfileParametersV1(long profileId)
        {
            ProfileId = profileId;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }
    }

    // The answer the apps parse: IsLocked is always false and PinLength always absent, as there is no PIN any more.
    public sealed class ProfileSelectionDetailsV1 : BaseResponse
    {
        public ProfileSelectionDetailsV1(long id, string displayName, bool isLocked, int? pinLength, bool isOwned)
        {
            Id = id;
            DisplayName = displayName;
            IsLocked = isLocked;
            PinLength = pinLength;
            IsOwned = isOwned;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long Id { get; }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.DisplayName))]
        public string DisplayName { get; }

        public bool IsLocked { get; }

        public int? PinLength { get; }

        public bool IsOwned { get; }
    }

    public sealed class SelectProfileResultV1 : BaseResponse, ISessionResult
    {
        internal SelectProfileResultV1(SessionCredentialsData session)
        {
            ProfileId = session.ProfileId!.Value;
            Session = session;
        }

        public SelectProfileResultV1(long profileId)
        {
            ProfileId = profileId;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [JsonIgnore]
        public SessionCredentialsData? Session { get; }
    }
}
