using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Account;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Profile;

namespace Jularr.Backend.Data.Logic.Media
{
    // One read of a series, as it is saved. Entries are JSON rows.
    internal sealed class AudioSeriesData(string musicBrainzId, string name, string entries) : BaseData
    {
        [DataField(typeof(AudioSeriesFields), nameof(AudioSeriesFields.MusicBrainzId))]
        public string MusicBrainzId { get; } = musicBrainzId;

        [DataField(typeof(AudioSeriesFields), nameof(AudioSeriesFields.Name))]
        public string Name { get; } = name;

        [DataField(typeof(AudioSeriesFields), nameof(AudioSeriesFields.Entries))]
        public string Entries { get; } = entries;
    }

    internal sealed class AudioSeriesKeyData(string musicBrainzId) : BaseData
    {
        [DataField(typeof(AudioSeriesFields), nameof(AudioSeriesFields.MusicBrainzId))]
        public string MusicBrainzId { get; } = musicBrainzId;
    }

    // One profile's follow of one series.
    internal sealed class AudioSeriesFollowData(long profileId, string musicBrainzId, long accountId, bool isOwnerSession = false, bool loadsAtOnce = false) : BaseData
    {
        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; } = profileId;

        [DataField(typeof(AudioSeriesFields), nameof(AudioSeriesFields.MusicBrainzId))]
        public string MusicBrainzId { get; } = musicBrainzId;

        [DataField(typeof(AccountFields), nameof(AccountFields.Id))]
        public long AccountId { get; } = accountId;

        [DataField(typeof(AudioSeriesFields), nameof(AudioSeriesFields.Switch))]
        public bool IsOwnerSession { get; } = isOwnerSession;

        [DataField(typeof(AudioSeriesFields), nameof(AudioSeriesFields.Switch))]
        public bool LoadsAtOnce { get; } = loadsAtOnce;
    }

    internal sealed class AudioSeriesProposalKeyData(long profileId, long proposalId) : BaseData
    {
        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; } = profileId;

        [DataField(typeof(AudioSeriesFields), nameof(AudioSeriesFields.ProposalId))]
        public long ProposalId { get; } = proposalId;
    }

    // A request for a proposed episode, as the account that acts.
    internal sealed class AudioSeriesEpisodeRequestData(long profileId, long proposalId, long accountId, bool isOwner) : BaseData
    {
        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; } = profileId;

        [DataField(typeof(AudioSeriesFields), nameof(AudioSeriesFields.ProposalId))]
        public long ProposalId { get; } = proposalId;

        [DataField(typeof(AccountFields), nameof(AccountFields.Id))]
        public long AccountId { get; } = accountId;

        public bool IsOwner { get; } = isOwner;
    }

    // A proposed episode to request at once, as the account that switched it on.
    internal sealed record AudioSeriesLoadData(long Id, long ProfileId, long AccountId, bool IsOwner);

    internal sealed class AudioSeriesProposalListData(long[] proposalIds) : BaseData
    {
        [DataField(typeof(AudioSeriesFields), nameof(AudioSeriesFields.ProposalIds))]
        public long[] ProposalIds { get; } = proposalIds;
    }

    internal sealed record AudioSeriesIdData(string MusicBrainzId);

    // A proposed episode with its series, and the profile's language.
    internal sealed record AudioSeriesEpisodeData(string ReleaseGroupId, string Title, string? Number, string? FirstReleaseDate, string SeriesId, string SeriesName, long UiLocaleId);

    internal sealed class AudioSeriesEpisodeWorkData(string musicBrainzId, string canonicalTitle, int? releaseYear, string coverUrl) : BaseData
    {
        [DataField(typeof(AudioSeriesFields), nameof(AudioSeriesFields.MusicBrainzId))]
        public string MusicBrainzId { get; } = musicBrainzId;

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string CanonicalTitle { get; } = canonicalTitle;

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear))]
        public int? ReleaseYear { get; } = releaseYear;

        [DataField(typeof(AudioSeriesFields), nameof(AudioSeriesFields.CoverUrl))]
        public string CoverUrl { get; } = coverUrl;
    }

    internal sealed record AudioSeriesWorkData(long WorkId, bool IsPlainBook);
}
