using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Account;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Profile;

namespace Jularr.Backend.Data.Logic.Media
{
    // One read of an author, as it is saved. Entries are JSON rows. IsTruncated: the oldest records were not read.
    internal sealed class BookAuthorData(string gndId, string name, string? lifeDates, string entries, bool isTruncated) : BaseData
    {
        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.GndId))]
        public string GndId { get; } = gndId;

        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.Name))]
        public string Name { get; } = name;

        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.LifeDates))]
        public string? LifeDates { get; } = lifeDates;

        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.Entries))]
        public string Entries { get; } = entries;

        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.Switch))]
        public bool IsTruncated { get; } = isTruncated;
    }

    // One read of an author at Apple, as it is saved.
    internal sealed class BookAuthorAppleData(string gndId, string entries, bool isTruncated) : BaseData
    {
        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.GndId))]
        public string GndId { get; } = gndId;

        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.Entries))]
        public string Entries { get; } = entries;

        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.Switch))]
        public bool IsTruncated { get; } = isTruncated;
    }

    internal sealed class BookAuthorKeyData(string gndId) : BaseData
    {
        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.GndId))]
        public string GndId { get; } = gndId;
    }

    // One profile's follow of one author.
    internal sealed class BookAuthorFollowData(long profileId, string gndId, long accountId, bool isOwnerSession = false, bool loadsAtOnce = false) : BaseData
    {
        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; } = profileId;

        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.GndId))]
        public string GndId { get; } = gndId;

        [DataField(typeof(AccountFields), nameof(AccountFields.Id))]
        public long AccountId { get; } = accountId;

        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.Switch))]
        public bool IsOwnerSession { get; } = isOwnerSession;

        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.Switch))]
        public bool LoadsAtOnce { get; } = loadsAtOnce;
    }

    internal sealed class BookAuthorProposalKeyData(long profileId, long proposalId) : BaseData
    {
        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; } = profileId;

        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.ProposalId))]
        public long ProposalId { get; } = proposalId;
    }

    // A request for a proposed title, as the account that acts.
    internal sealed class BookAuthorRequestData(long profileId, long proposalId, long accountId, bool isOwner) : BaseData
    {
        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; } = profileId;

        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.ProposalId))]
        public long ProposalId { get; } = proposalId;

        [DataField(typeof(AccountFields), nameof(AccountFields.Id))]
        public long AccountId { get; } = accountId;

        public bool IsOwner { get; } = isOwner;
    }

    // A proposed title to request at once, as the account that switched it on.
    internal sealed record BookAuthorLoadData(long Id, long ProfileId, long AccountId, bool IsOwner);

    // The profile's interface language, the title's language, and the book the proposed title stands for, if there is one.
    internal sealed record BookAuthorTitleData(long UiLocaleId, long? WorkId, EditionFormat AudioEditionFormatId, string Language);

    // A book, the recording a profile asks for (reading or audio play) and its language.
    internal sealed class BookAuthorRecordingData(long workId, EditionFormat audioEditionFormatId, long profileId, string language) : BaseData
    {
        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; } = profileId;

        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.Language))]
        public string Language { get; } = language;

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; } = workId;

        [DataField(typeof(AudiobookListFields), nameof(AudiobookListFields.KindId))]
        public EditionFormat AudioEditionFormatId { get; } = audioEditionFormatId;
    }

    internal sealed class BookAuthorProposalListData(long[] proposalIds) : BaseData
    {
        [DataField(typeof(BookAuthorFields), nameof(BookAuthorFields.ProposalIds))]
        public long[] ProposalIds { get; } = proposalIds;
    }

    internal sealed record BookAuthorIdData(string GndId);

    internal sealed record BookAuthorDueData(string GndId, string Name);
}
