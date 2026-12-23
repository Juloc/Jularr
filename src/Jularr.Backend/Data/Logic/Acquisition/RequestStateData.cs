using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Fields.Acquisition;
using Jularr.Backend.Data.Fields.Media;

namespace Jularr.Backend.Data.Logic.Acquisition
{
    // The stored facts of one request that its client state is derived from.
    internal sealed class RequestStateData : BaseData
    {
        public RequestStateData(long id, long workId, AcquisitionRequestStatusType acquisitionRequestStatusTypeId, bool isDownloading, int? progressPercent, string? outcomeKey,
            string[]? searchedLanguages, string[] foundLanguages, string searchLanguage, bool isKeptSearching = false,
            bool isSearchPaused = false, string[]? attentionKeys = null)
        {
            IsSearchPaused = isSearchPaused;
            AttentionKeys = attentionKeys ?? [];
            Id = id;
            WorkId = workId;
            AcquisitionRequestStatusTypeId = acquisitionRequestStatusTypeId;
            IsDownloading = isDownloading;
            ProgressPercent = progressPercent;
            OutcomeKey = outcomeKey;
            SearchedLanguages = searchedLanguages;
            FoundLanguages = foundLanguages;
            SearchLanguage = searchLanguage;
            IsKeptSearching = isKeptSearching;
        }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.Id))]
        public long Id { get; }

        [DataField(typeof(WorkFields), nameof(WorkFields.Id))]
        public long WorkId { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.AcquisitionRequestStatusTypeId))]
        public AcquisitionRequestStatusType AcquisitionRequestStatusTypeId { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.IsDownloading))]
        public bool IsDownloading { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.ProgressPercent), false)]
        public int? ProgressPercent { get; }

        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.OutcomeKey), false)]
        public string? OutcomeKey { get; }

        // Null until a search answered.
        [DataField(typeof(WantedItemFields), nameof(WantedItemFields.SearchedLanguages), false)]
        public string[]? SearchedLanguages { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.FoundLanguages))]
        public string[] FoundLanguages { get; }

        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.SearchLanguage))]
        public string SearchLanguage { get; }

        public bool IsKeptSearching { get; }

        // The worker job that searches the wanted titles is paused.
        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.IsSearchPaused))]
        public bool IsSearchPaused { get; }

        // Why the running downloads wait, when they do.
        [DataField(typeof(AcquisitionRequestFields), nameof(AcquisitionRequestFields.AttentionKeys))]
        public string[] AttentionKeys { get; }
    }
}
