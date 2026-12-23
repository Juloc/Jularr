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
    internal sealed class AudioSeriesFollowData(long profileId, string musicBrainzId, long accountId) : BaseData
    {
        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; } = profileId;

        [DataField(typeof(AudioSeriesFields), nameof(AudioSeriesFields.MusicBrainzId))]
        public string MusicBrainzId { get; } = musicBrainzId;

        [DataField(typeof(AccountFields), nameof(AccountFields.Id))]
        public long AccountId { get; } = accountId;
    }

    internal sealed class AudioSeriesProposalKeyData(long profileId, long proposalId) : BaseData
    {
        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; } = profileId;

        [DataField(typeof(AudioSeriesFields), nameof(AudioSeriesFields.ProposalId))]
        public long ProposalId { get; } = proposalId;
    }

    internal sealed class AudioSeriesProposalListData(long[] proposalIds) : BaseData
    {
        [DataField(typeof(AudioSeriesFields), nameof(AudioSeriesFields.ProposalIds))]
        public long[] ProposalIds { get; } = proposalIds;
    }

    internal sealed record AudioSeriesIdData(string MusicBrainzId);
}
