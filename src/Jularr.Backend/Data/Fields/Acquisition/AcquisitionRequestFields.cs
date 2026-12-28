using Jularr.Backend.Data.Enums.Acquisition;
using NpgsqlTypes;

namespace Jularr.Backend.Data.Fields.Acquisition
{
    public static class AcquisitionRequestFields
    {
        public static readonly EnumField RequestTabTypeId = new(typeof(RequestTabType));
        public static readonly EnumArrayField RequestTabTypeIds = new(typeof(RequestTabType)) { MaximumLength = 6, IsSet = true };
        public static readonly StringField Search = new() { MaximumLength = 200, Required = false, Trim = true };
        public static readonly EnumField RequestListFilterTypeId = new(typeof(RequestListFilterType));
        public static readonly EnumField RequestSortTypeId = new(typeof(RequestSortType));
        public static readonly LongField Id = new() { Minimum = 1 };
        public static readonly EnumField AcquisitionRequestStatusTypeId = new(typeof(AcquisitionRequestStatusType));
        public static readonly LongField Version = new() { Minimum = 1 };
        public static readonly DateTimeField CreatedAt = new();
        public static readonly BoolField IsGame = new();
        public static readonly BoolField IsPlatformListed = new();
        public static readonly BoolField IsOwner = new();
        public static readonly BoolField IsEbookWanted = new();
        public static readonly BoolField IsAudiobookWanted = new();
        public static readonly BoolField IsPlainBook = new();
        public static readonly BoolField IsPartial = new();
        public static readonly BoolField IsAsked = new();
        public static readonly BoolField IsNarrowed = new();
        public static readonly LongArrayField WorkUnitIds = new() { Minimum = 1, MaximumLength = 500, IsSet = true };
        public static readonly StringArrayField UnitKeys = new() { ItemMaximumLength = 24 };
        public static readonly EnumField BookWantTypeId = new(typeof(BookWantType)) { Required = false };
        public static readonly BoolField IsBlocked = new();
        public static readonly BoolField IsProfileAllowed = new();
        public static readonly LongField RecentCount = new() { Minimum = 0 };
        public static readonly IntField RequestCount = new() { Minimum = 0 };
        public static readonly BoolField HasLanguage = new();
        public static readonly BoolField IsLanguageFixed = new();
        public static readonly BoolField IsKeptSearching = new() { Required = false };
        public static readonly StringField ChosenLanguage = new(NpgsqlDbType.Varchar) { MaximumLength = 16, Required = false };
        public static readonly EnumField RequestStateTypeId = new(typeof(RequestStateType));
        public static readonly BoolField IsSearchPaused = new();
        public static readonly StringArrayField AttentionKeys = new() { ItemMaximumLength = 64 };
        public static readonly StringField BlockedReasonKey = new(NpgsqlDbType.Varchar) { MaximumLength = 32, Required = false };
        public static readonly IntField ProgressPercent = new() { Minimum = 0, Required = false };
        public static readonly StringArrayField FoundLanguages = new() { ItemMaximumLength = 3 };
        public static readonly StringField SearchLanguage = new(NpgsqlDbType.Varchar) { MaximumLength = 3 };
    }

    public static class WantedItemFields
    {
        public static readonly BoolField IsAudiobook = new();
        public static readonly LongField Id = new() { Minimum = 1 };
        public static readonly BoolField IsPaused = new();
        public static readonly BoolField MonitorsNewUnits = new();
        public static readonly LongField Version = new() { Minimum = 1 };
        public static readonly StringArrayField RequestedLanguages = new() { ItemMaximumLength = 32 };
        public static readonly StringField BookLanguage = new(NpgsqlDbType.Varchar) { MaximumLength = 2, Required = false };
        public static readonly IntField SearchCount = new() { Minimum = 0 };
        public static readonly DateTimeField LastSearchedAt = new() { Required = false };
        public static readonly DateTimeField NextSearchAt = new() { Required = false };
        public static readonly DateTimeField PeriodicSearchAt = new() { Required = false };
        public static readonly BoolField SearchesAll = new();
        public static readonly BoolField AnyTime = new();
        public static readonly BoolField IsAnswered = new();
        public static readonly StringField OutcomeKey = new(NpgsqlDbType.Varchar) { MaximumLength = 64, Required = false };
        public static readonly BoolField HasMedia = new();
        public static readonly BoolField IsLanguageOpen = new();
        public static readonly BoolField NeedsUpgrade = new();
        public static readonly BoolField HasUnits = new();
        public static readonly BoolField IsDownloading = new();
        public static readonly StringArrayField SearchedLanguages = new() { ItemMaximumLength = 3, Required = false };
        public static readonly StringArrayField FoundLanguages = new() { ItemMaximumLength = 3, Required = false };
        public static readonly BoolField IsAvailable = new();
        public static readonly BoolField IsCovered = new();
        public static readonly EnumField WantedViewTypeId = new(typeof(WantedViewType));
        public static readonly IntField TargetCount = new() { Minimum = 0 };
        public static readonly EnumField WantedPriorityTypeId = new(typeof(WantedPriorityType));
        public static readonly LongArrayField Ids = new() { Minimum = 1, MaximumLength = 500, IsSet = true };
    }
}
