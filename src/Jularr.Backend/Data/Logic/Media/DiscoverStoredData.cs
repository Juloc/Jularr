using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.User.Discover.V1;

namespace Jularr.Backend.Data.Logic.Media
{
    // One scope of a stored read: its place in the request, its catalog's Works and its kept lists, and which of the two holds it.
    internal sealed record DiscoverStoredScopeData(int Shelf, string Namespace, string FeedNamespace, short MediaTypeId, short MediaSubtypeId, bool IsKept, short[] Feeds);

    // The values a stored read is narrowed by; the scopes travel as JSON.
    internal sealed class DiscoverStoredQueryData : BaseData
    {
        public DiscoverStoredQueryData(string shelves, Genre[] genreIds, Genre[] excludedGenreIds, int? releaseYearFrom, int? releaseYearTo, string? searchTerms,
            ProgressStateType? progressStateId, int topVotes, DateOnly newSince, DateOnly day, long[]? workIds = null)
        {
            Shelves = shelves;
            GenreIds = genreIds;
            ExcludedGenreIds = excludedGenreIds;
            ReleaseYearFrom = releaseYearFrom;
            ReleaseYearTo = releaseYearTo;
            SearchTerms = searchTerms;
            ProgressStateId = progressStateId;
            TopVotes = topVotes;
            NewSince = newSince;
            Day = day;
            WorkIds = workIds ?? [];
        }

        [DataField(typeof(ExternalWorkFields), nameof(ExternalWorkFields.WorkIds))]
        public long[] WorkIds { get; }

        [DataField(typeof(ExternalWorkFields), nameof(ExternalWorkFields.Shelves))]
        public string Shelves { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.GenreIds))]
        public Genre[] GenreIds { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.GenreIds))]
        public Genre[] ExcludedGenreIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear), false)]
        public int? ReleaseYearFrom { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ReleaseYear), false)]
        public int? ReleaseYearTo { get; }

        [DataField(typeof(ExternalWorkFields), nameof(ExternalWorkFields.SearchTerms), false)]
        public string? SearchTerms { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.ProgressStateId), false)]
        public ProgressStateType? ProgressStateId { get; }

        [DataField(typeof(ExternalWorkFields), nameof(ExternalWorkFields.TopVotes))]
        public int TopVotes { get; }

        [DataField(typeof(ExternalWorkFields), nameof(ExternalWorkFields.Day))]
        public DateOnly NewSince { get; }

        [DataField(typeof(ExternalWorkFields), nameof(ExternalWorkFields.Day))]
        public DateOnly Day { get; }
    }

    // One genre a stored title has.
    internal sealed class DiscoverStoredGenreData : BaseData
    {
        public DiscoverStoredGenreData(Genre genre)
        {
            Genre = genre;
        }

        [DataField(typeof(ExternalWorkFields), nameof(ExternalWorkFields.Genre))]
        public Genre Genre { get; }
    }
}
