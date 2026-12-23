using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Account;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Profile;
using Jularr.Backend.Data.User.Music.V1;

namespace Jularr.Backend.Data.Logic.Media
{
    // One profile's follow of one person, as it is saved.
    internal sealed class PersonFollowData(long profileId, long personId, PersonRole personRoleId, long accountId, bool isOwnerSession, SaveMusicFollowDataV1 switches) : BaseData
    {
        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; } = profileId;

        [DataField(typeof(PersonFields), nameof(PersonFields.Id))]
        public long PersonId { get; } = personId;

        [DataField(typeof(PersonFields), nameof(PersonFields.PersonRoleId))]
        public PersonRole PersonRoleId { get; } = personRoleId;

        [DataField(typeof(AccountFields), nameof(AccountFields.Id))]
        public long AccountId { get; } = accountId;

        [DataField(typeof(PersonFollowFields), nameof(PersonFollowFields.Switch))]
        public bool IsOwnerSession { get; } = isOwnerSession;

        [DataField(typeof(PersonFollowFields), nameof(PersonFollowFields.Switch))]
        public bool LoadsAtOnce { get; } = switches.LoadsAtOnce;

        [DataField(typeof(PersonFollowFields), nameof(PersonFollowFields.Switch))]
        public bool IncludesAlbums { get; } = switches.IncludesAlbums;

        [DataField(typeof(PersonFollowFields), nameof(PersonFollowFields.Switch))]
        public bool IncludesEps { get; } = switches.IncludesEps;

        [DataField(typeof(PersonFollowFields), nameof(PersonFollowFields.Switch))]
        public bool IncludesSingles { get; } = switches.IncludesSingles;

        [DataField(typeof(PersonFollowFields), nameof(PersonFollowFields.Switch))]
        public bool IncludesLive { get; } = switches.IncludesLive;

        [DataField(typeof(PersonFollowFields), nameof(PersonFollowFields.Switch))]
        public bool IncludesCompilations { get; } = switches.IncludesCompilations;
    }

    internal sealed class PersonFollowKeyData(long profileId, long personId, PersonRole personRoleId) : BaseData
    {
        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; } = profileId;

        [DataField(typeof(PersonFields), nameof(PersonFields.Id))]
        public long PersonId { get; } = personId;

        [DataField(typeof(PersonFields), nameof(PersonFields.PersonRoleId))]
        public PersonRole PersonRoleId { get; } = personRoleId;
    }

    internal sealed class FollowedReleaseKeyData(long profileId, long releaseId) : BaseData
    {
        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; } = profileId;

        [DataField(typeof(PersonFollowFields), nameof(PersonFollowFields.ReleaseId))]
        public long ReleaseId { get; } = releaseId;
    }
}
