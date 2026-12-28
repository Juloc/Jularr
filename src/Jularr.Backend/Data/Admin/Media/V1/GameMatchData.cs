using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.Admin.Media.V1
{
    public sealed class ReadGameMatchesParametersV1 : BaseParameters
    {
        public ReadGameMatchesParametersV1(int page = 1, int pageSize = 25)
        {
            Page = page;
            PageSize = pageSize;
        }

        public int Page { get; }
        public int PageSize { get; }
    }

    // A game the scan named by its file that waits for a person to choose its IGDB entry.
    public sealed class GameMatchV1 : BaseResponse
    {
        public GameMatchV1(long workId, string canonicalTitle, string? fileName, string? system, int[] candidateIds, string[] candidateTitles, string[] candidateYears,
            string[] candidatePlatforms, string[] candidateImages)
        {
            WorkId = workId;
            CanonicalTitle = canonicalTitle;
            FileName = fileName;
            System = system;
            CandidateIds = candidateIds;
            CandidateTitles = candidateTitles;
            CandidateYears = candidateYears;
            CandidatePlatforms = candidatePlatforms;
            CandidateImages = candidateImages;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.CanonicalTitle))]
        public string CanonicalTitle { get; }

        [DataField(typeof(StoredFileFields), nameof(StoredFileFields.RelativePath), false)]
        public string? FileName { get; }

        [DataField(typeof(GamePlatformFields), nameof(GamePlatformFields.Name), false)]
        public string? System { get; }

        // The proposed IGDB games and their parts in the same order; an empty text where IGDB gave none. The picture is an address of this host's cover cache.
        [DataField(typeof(IdentityMatchFields), nameof(IdentityMatchFields.CandidateIds))]
        public int[] CandidateIds { get; }

        [DataField(typeof(IdentityMatchFields), nameof(IdentityMatchFields.CandidateTitles))]
        public string[] CandidateTitles { get; }

        [DataField(typeof(IdentityMatchFields), nameof(IdentityMatchFields.CandidateYears))]
        public string[] CandidateYears { get; }

        [DataField(typeof(IdentityMatchFields), nameof(IdentityMatchFields.CandidatePlatforms))]
        public string[] CandidatePlatforms { get; }

        [DataField(typeof(IdentityMatchFields), nameof(IdentityMatchFields.CandidateImages))]
        public string[] CandidateImages { get; }
    }

    // Either an IGDB game, one of the proposals or another, or the decision that there is none.
    public sealed class ResolveGameMatchDataV1 : BaseData
    {
        public ResolveGameMatchDataV1(int? igdbId, bool isDismissed = false)
        {
            IgdbId = igdbId;
            IsDismissed = isDismissed;
        }

        [DataField(typeof(IdentityMatchFields), nameof(IdentityMatchFields.ProviderId), false)]
        public int? IgdbId { get; }

        [DataField(typeof(IdentityMatchFields), nameof(IdentityMatchFields.IsDismissed))]
        public bool IsDismissed { get; }

        public override void Validate()
        {
            base.Validate();
            if (IgdbId is null != IsDismissed)
            {
                throw new DataValidationException(nameof(IgdbId), "required");
            }
        }
    }
}
