using System.Text.Json;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Profile;

namespace Jularr.Backend.Data.Logic.Media
{
    // A title a profile finished, whose row is to be computed.
    internal sealed class TasteSeedData : BaseData
    {
        public TasteSeedData(long workId, MediaType mediaTypeId, MediaSubtype? mediaSubtypeId, Genre[] genreIds)
        {
            WorkId = workId;
            MediaTypeId = mediaTypeId;
            MediaSubtypeId = mediaSubtypeId;
            GenreIds = genreIds;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeId))]
        public MediaSubtype? MediaSubtypeId { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.GenreIds))]
        public Genre[] GenreIds { get; }
    }

    // A title that goes with a finished one.
    internal sealed class TasteSeedTitleData : BaseData
    {
        public TasteSeedTitleData(long seedWorkId, long workId)
        {
            SeedWorkId = seedWorkId;
            WorkId = workId;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long SeedWorkId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }
    }

    internal sealed class TasteSeedQueryData : BaseData
    {
        public TasteSeedQueryData(long profileId, IReadOnlyList<long> workIds)
        {
            ProfileId = profileId;
            WorkIds = [.. workIds];
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(ExternalWorkFields), nameof(ExternalWorkFields.WorkIds))]
        public long[] WorkIds { get; }
    }

    internal sealed class TasteSeedScopeData : BaseData
    {
        public TasteSeedScopeData(IReadOnlyList<string> scopeSlugs)
        {
            ScopeSlugs = [.. scopeSlugs];
        }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.ScopeSlugs))]
        public string[] ScopeSlugs { get; }
    }

    // A profile's computed rows, as the background job stores them.
    internal sealed class TasteSeedStoreData : BaseData
    {
        public TasteSeedStoreData(long profileId, IReadOnlyList<(string Scope, long Seed, IReadOnlyList<long> Works)> seeds)
        {
            ProfileId = profileId;
            Seeds = JsonSerializer.Serialize(seeds.Select((seed, index) => new { Place = index + 1, seed.Scope, WorkId = seed.Seed, seed.Works }));
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.Id))]
        public long ProfileId { get; }

        [DataField(typeof(ExternalWorkFields), nameof(ExternalWorkFields.TasteJson))]
        public string Seeds { get; }
    }
}
