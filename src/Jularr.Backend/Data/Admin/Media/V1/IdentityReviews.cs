using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.Admin.Media.V1
{
    public sealed class ReadIdentityReviewsParametersV1 : BaseParameters
    {
        public ReadIdentityReviewsParametersV1(int page = 1, int pageSize = 25, MediaType[]? mediaTypeIds = null, MediaSubtype[]? mediaSubtypeIds = null)
        {
            Page = page;
            PageSize = pageSize;
            MediaTypeIds = mediaTypeIds ?? [];
            MediaSubtypeIds = mediaSubtypeIds ?? [];
        }

        public int Page { get; }
        public int PageSize { get; }

        // A type lists its Works without subtype, a subtype lists that subtype across types; none lists everything.
        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeIds))]
        public MediaType[] MediaTypeIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeIds))]
        public MediaSubtype[] MediaSubtypeIds { get; }
    }

    // A Work whose AniList match waits for a person, with its candidates.
    public sealed class IdentityReviewV1 : BaseResponse
    {
        public IdentityReviewV1(long workId, string canonicalTitle, MediaType mediaTypeId, MediaSubtype? mediaSubtypeId, int[] candidateIds, string[] candidateLabels, bool isWebNovel, string[]? candidateTitles = null, string[]? candidateYears = null, string[]? candidateFormats = null, string[]? candidateImages = null, string? posterUrl = null)
        {
            IsWebNovel = isWebNovel;
            WorkId = workId;
            CanonicalTitle = canonicalTitle;
            MediaTypeId = mediaTypeId;
            MediaSubtypeId = mediaSubtypeId;
            CandidateIds = candidateIds;
            CandidateLabels = candidateLabels;
            CandidateTitles = candidateTitles ?? [];
            CandidateYears = candidateYears ?? [];
            CandidateFormats = candidateFormats ?? [];
            CandidateImages = candidateImages ?? [];
            PosterUrl = posterUrl;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string CanonicalTitle { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeId))]
        public MediaType MediaTypeId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeId))]
        public MediaSubtype? MediaSubtypeId { get; }

        [DataField(typeof(IdentityMatchFields), nameof(IdentityMatchFields.CandidateIds))]
        public int[] CandidateIds { get; }

        // Title, year and format of each candidate, in the same order; for a web novel also the Japanese title and writer.
        [DataField(typeof(IdentityMatchFields), nameof(IdentityMatchFields.CandidateLabels))]
        public string[] CandidateLabels { get; }

        // The parts of each candidate, in the same order; an empty text where AniList gave none. The picture is an address of this host's cover cache (never AniList's own); a match stored before pictures were kept has none.
        [DataField(typeof(IdentityMatchFields), nameof(IdentityMatchFields.CandidateTitles))]
        public string[] CandidateTitles { get; }

        [DataField(typeof(IdentityMatchFields), nameof(IdentityMatchFields.CandidateYears))]
        public string[] CandidateYears { get; }

        [DataField(typeof(IdentityMatchFields), nameof(IdentityMatchFields.CandidateFormats))]
        public string[] CandidateFormats { get; }

        [DataField(typeof(IdentityMatchFields), nameof(IdentityMatchFields.CandidateImages))]
        public string[] CandidateImages { get; }

        // The Work's own poster, as the Works list has it.
        [DataField(typeof(WorkManagementFields), nameof(WorkManagementFields.ImageUrl))]
        public string? PosterUrl { get; }

        // A Narō web novel: accepting an entry gives it the entry's titles, never the entry itself.
        [DataField(typeof(IdentityMatchFields), nameof(IdentityMatchFields.IsWebNovel))]
        public bool IsWebNovel { get; }
    }

    public sealed class IdentityReviewParametersV1 : BaseParameters
    {
        public IdentityReviewParametersV1(long workId)
        {
            WorkId = workId;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }
    }

    // Either an AniList entry, for a series the first season's, or the decision that there is none.
    public sealed class ResolveIdentityReviewDataV1 : BaseData
    {
        public ResolveIdentityReviewDataV1(int? aniListId, bool isDismissed = false)
        {
            AniListId = aniListId;
            IsDismissed = isDismissed;
        }

        [DataField(typeof(IdentityMatchFields), nameof(IdentityMatchFields.ProviderId), false)]
        public int? AniListId { get; }

        [DataField(typeof(IdentityMatchFields), nameof(IdentityMatchFields.IsDismissed))]
        public bool IsDismissed { get; }

        public override void Validate()
        {
            base.Validate();
            if (AniListId is null != IsDismissed)
            {
                throw new DataValidationException(nameof(AniListId), "required");
            }
        }
    }
}
