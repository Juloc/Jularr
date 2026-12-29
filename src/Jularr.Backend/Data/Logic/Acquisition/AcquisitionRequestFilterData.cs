using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Acquisition;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.Logic.Acquisition
{
    internal sealed class AcquisitionRequestFilterData : BaseData
    {
        public AcquisitionRequestFilterData(RequestTabType requestTabTypeId, MediaType[] mediaTypeIds, MediaSubtype[] mediaSubtypeIds, RequestTabType[] requestTabTypeIds, string? search)
        {
            RequestTabTypeIds = requestTabTypeIds;
            Search = search;
            RequestTabTypeId = requestTabTypeId;
            MediaTypeIds = mediaTypeIds;
            MediaSubtypeIds = mediaSubtypeIds;
        }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.RequestTabTypeId))]
        public RequestTabType RequestTabTypeId { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.RequestTabTypeIds))]
        public RequestTabType[] RequestTabTypeIds { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.Search))]
        public string? Search { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeIds))]
        public MediaType[] MediaTypeIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeIds))]
        public MediaSubtype[] MediaSubtypeIds { get; }
    }

    internal sealed class AcquisitionRequestTypeFilterData : BaseData
    {
        public AcquisitionRequestTypeFilterData(MediaType[] mediaTypeIds, MediaSubtype[] mediaSubtypeIds, string? search = null)
        {
            Search = search;
            MediaTypeIds = mediaTypeIds;
            MediaSubtypeIds = mediaSubtypeIds;
        }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeIds))]
        public MediaType[] MediaTypeIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeIds))]
        public MediaSubtype[] MediaSubtypeIds { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.Search))]
        public string? Search { get; }
    }

    internal sealed class ProfileRequestFilterData : BaseData
    {
        public ProfileRequestFilterData(RequestListFilterType requestListFilterTypeId, RequestSortType requestSortTypeId, MediaType[] mediaTypeIds, MediaSubtype[] mediaSubtypeIds)
        {
            RequestListFilterTypeId = requestListFilterTypeId;
            RequestSortTypeId = requestSortTypeId;
            MediaTypeIds = mediaTypeIds;
            MediaSubtypeIds = mediaSubtypeIds;
        }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.RequestListFilterTypeId))]
        public RequestListFilterType RequestListFilterTypeId { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.RequestSortTypeId))]
        public RequestSortType RequestSortTypeId { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaTypeIds))]
        public MediaType[] MediaTypeIds { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.MediaSubtypeIds))]
        public MediaSubtype[] MediaSubtypeIds { get; }
    }
}
