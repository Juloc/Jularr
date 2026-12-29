using Jularr.Backend.Data.Enums.Media;

namespace Jularr.Backend.Data.Fields.Media
{
    public static class IdentityMatchFields
    {
        public static readonly EnumField IdentityMatchStatusTypeId = new(typeof(IdentityMatchStatusType));
        public static readonly StringField Candidates = new() { AllowBlank = false };
        public static readonly StringField Seasons = new() { AllowBlank = false };
        public static readonly IntField ProviderId = new() { Minimum = 1 };
        public static readonly IntField Limit = new() { Minimum = 1, Maximum = 100 };
        public static readonly IntField SeasonNumber = new() { Minimum = 1 };
        public static readonly IntField Episodes = new() { Minimum = 0 };
        public static readonly IntArrayField CandidateIds = new();
        public static readonly IntArrayField ProviderIds = new() { Minimum = 1 };
        public static readonly StringArrayField CandidateLabels = new() { ItemMaximumLength = 500 };
        public static readonly StringArrayField CandidateTitles = new() { AllowBlankItems = true, ItemMaximumLength = 500 };
        public static readonly StringArrayField CandidateYears = new() { AllowBlankItems = true, ItemMaximumLength = 10 };
        public static readonly StringArrayField CandidateFormats = new() { AllowBlankItems = true, ItemMaximumLength = 50 };
        public static readonly StringArrayField CandidatePlatforms = new() { AllowBlankItems = true, ItemMaximumLength = 500 };
        public static readonly StringArrayField CandidateImages = new() { AllowBlankItems = true, ItemMaximumLength = 1000 };
        public static readonly BoolField IsDismissed = new();
        public static readonly BoolField IsManual = new();
        public static readonly BoolField ReplacesAutomatic = new();
        public static readonly BoolField IsWebNovel = new();
    }
}
