using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Logic.Media;

namespace Jularr.Backend.Logic.Acquisition
{
    // What a viewer is told about a request, from stored facts only.
    internal static class RequestStateLogic
    {
        // The outcomes of an answered search that had nothing to take.
        private static readonly HashSet<string> NothingToTake = new(StringComparer.Ordinal) { "no_candidates", "manual_review", "profile_rejected", "identity_invalid" };

        public static RequestStateType Read(AcquisitionRequestStatusType status, bool isDownloading, string? outcomeKey, IReadOnlyList<string>? searchedLanguages, string searchLanguage)
        {
            switch (status)
            {
                case AcquisitionRequestStatusType.Completed:
                    return RequestStateType.Done;
                case AcquisitionRequestStatusType.Rejected or AcquisitionRequestStatusType.Cancelled:
                    return RequestStateType.Rejected;
                case AcquisitionRequestStatusType.Open:
                    return RequestStateType.AwaitingApproval;
                case AcquisitionRequestStatusType.Failed:
                    return RequestStateType.NotFound;
            }

            if (isDownloading || status == AcquisitionRequestStatusType.Importing)
            {
                return RequestStateType.Downloading;
            }

            // Nothing found counts only for a search that asked for this language; a search without any language (a game) asked for every one.
            var askedIt = searchedLanguages is not null && (searchedLanguages.Count == 0 || searchedLanguages.Contains(searchLanguage, StringComparer.OrdinalIgnoreCase));
            return askedIt && outcomeKey is not null && NothingToTake.Contains(outcomeKey) ? RequestStateType.NotFound : RequestStateType.Searching;
        }

        // What on the server holds a request up: only while it is searched or downloaded, and the paused search before everything else.
        public static string? BlockedReason(RequestStateType state, bool isSearchPaused, string? outcomeKey, IReadOnlyList<string> attentionKeys) => state switch
        {
            RequestStateType.Searching when isSearchPaused => "search_paused",
            RequestStateType.Searching => outcomeKey switch
            {
                "download_storage_reserve" => "storage_full",
                "download_storage_unavailable" => "storage_unavailable",
                "indexers_unavailable" => "sources_unavailable",
                _ => null
            },
            RequestStateType.Downloading when attentionKeys.Any(key => key is "download_storage_reserve" or "import_storage_full") => "storage_full",
            RequestStateType.Downloading when attentionKeys.Any(key => key is "download_storage_unavailable" or "import_storage_unavailable") => "storage_unavailable",
            _ => null
        };

        public static RequestStateV1 Describe(RequestStateData data)
        {
            var state = Read(data.AcquisitionRequestStatusTypeId, data.IsDownloading, data.OutcomeKey, data.SearchedLanguages, data.SearchLanguage);
            return new RequestStateV1(data.Id, data.WorkId, state, state == RequestStateType.Downloading ? data.ProgressPercent : null, data.SearchLanguage,
                state == RequestStateType.NotFound ? [.. data.FoundLanguages.Where(language => !string.Equals(language, data.SearchLanguage, StringComparison.OrdinalIgnoreCase))] : [], data.IsKeptSearching,
                BlockedReason(state, data.IsSearchPaused, data.OutcomeKey, data.AttentionKeys));
        }

        // The languages a search of the target asks for, as two-letter codes.
        public static string[] SearchedLanguages(WantedTargetData target) => TwoLetter(AcquisitionSelectionLogic.ReadProfile(target).LanguageOrder);

        // The languages of the releases that are this title and could be taken at all; a quality or language the profile refuses still says the language exists.
        public static string[] FoundLanguages(IEnumerable<CandidateEvaluation> evaluations) => TwoLetter(evaluations
            .Select(evaluation => evaluation.Candidate)
            .Where(candidate => candidate.Parsed is not null && candidate.SafetyRejection is null && candidate.Rejection is null && candidate.Identity.Confidence != IdentityConfidence.Conflict)
            .SelectMany(candidate => candidate.Languages));

        private static string[] TwoLetter(IEnumerable<string> languages) =>
            [.. languages.Select(LanguageCodes.ToTwoLetter).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }
}
