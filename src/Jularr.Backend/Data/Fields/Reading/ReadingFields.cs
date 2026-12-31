using Jularr.Backend.Data.Enums.Reading;
using NpgsqlTypes;

namespace Jularr.Backend.Data.Fields.Reading
{
    public static class ReadingFields
    {
        public static readonly LongField DocumentId = new() { Minimum = 1 };
        // A batch of documents counted together, in Id order.
        public static readonly LongArrayField DocumentIds = new() { Minimum = 1, MaximumLength = 1000, IsSet = true };
        public static readonly ByteArrayField ContentHash = new() { MinimumLength = 32, MaximumLength = 32 };
        // Stable source fingerprint plus completed extraction revision for client layout caches.
        public static readonly StringField Revision = new(NpgsqlDbType.Varchar) { MaximumLength = 160, AllowBlank = false };
        public static readonly IntField AnalyzerVersion = new() { Minimum = 1 };
        // JSON rows of the files the preparation is done with.
        public static readonly StringField SettledFiles = new() { AllowBlank = false };
        public static readonly EnumField ReadingFormatTypeId = new(typeof(ReadingFormatType));
        public static readonly StringField Title = new(NpgsqlDbType.Varchar) { MaximumLength = 500, Required = false };
        public static readonly StringField Language = new(NpgsqlDbType.Varchar) { MaximumLength = 35, Required = false };
        public static readonly StringField Structure = new() { AllowBlank = false };
        public static readonly LongField TotalCharacters = new() { Minimum = 0 };
        public static readonly LongField CacheBytes = new() { Minimum = 0 };
        public static readonly LongField SizeBytes = new() { Minimum = 0 };
        public static readonly DateTimeField CacheCompletedAt = new() { Required = false };
        public static readonly DateTimeField ModifiedAt = new();
        public static readonly BoolField IsCached = new();
        public static readonly BoolField IsMissing = new();
        public static readonly BoolField IsPending = new();
        public static readonly BoolField IsPdf = new();
        public static readonly StringField Path = new(NpgsqlDbType.Varchar) { MaximumLength = 1024, AllowBlank = false };
        // A few resources of one document read together, such as one section's translation by several models.
        public static readonly StringArrayField Paths = new() { ItemMaximumLength = 1024, MaximumLength = 64 };
        public static readonly StringField MediaType = new(NpgsqlDbType.Varchar) { MaximumLength = 128, AllowBlank = false };
        public static readonly ByteArrayField Bytes = new();
        public static readonly StringField Html = new() { AllowBlank = true };
        public static readonly IntField SectionIndex = new() { Minimum = 0, Maximum = 200_000 };
        public static readonly IntField PageIndex = new() { Minimum = -1, Maximum = 100_000 };
        public static readonly StringField PageEntry = new() { MaximumLength = 4096, Required = false };

        // "original" or a language code such as "de"; empty follows the profile's language.
        public static readonly StringField ReadingLanguage = new(NpgsqlTypes.NpgsqlDbType.Varchar) { MaximumLength = 8, Required = false, AllowBlank = false, Trim = true };
        public static readonly IntField SectionCount = new() { Minimum = 0, Maximum = 100_000 };
        public static readonly IntField Level = new() { Minimum = 0, Maximum = 10 };
        public static readonly StringField Anchor = new() { MaximumLength = 256, Required = false };
        public static readonly StringField Locator = new(NpgsqlDbType.Varchar) { MaximumLength = 128, Required = false };
        public static readonly BoolField IsRightToLeft = new();
        public static readonly DecimalField Progression = new() { Minimum = 0, Maximum = 1, Scale = 4 };
        public static readonly LongField CacheBudgetBytes = new() { Minimum = 0 };
        public static readonly IntField CacheBudgetWorks = new() { Minimum = 0, Maximum = 10_000 };
        public static readonly DateTimeField ProtectedSince = new();
        public static readonly IntField Count = new() { Minimum = 0 };
        public static readonly StringField Query = new() { MinimumLength = 2, MaximumLength = 100, AllowBlank = false, Trim = true, Format = Enums.Field.StringFormat.SingleLine };
        public static readonly StringField Snippet = new() { MaximumLength = 400 };
        public static readonly ByteArrayField Sha256 = new() { MinimumLength = 32, MaximumLength = 32, Required = false };
        public static readonly EnumField ReadingDerivationStatusTypeId = new(typeof(ReadingDerivationStatus));
        public static readonly EnumField ReadingDerivationStatusTypeIdOptional = new(typeof(ReadingDerivationStatus)) { Required = false };
        public static readonly StringField Reason = new(NpgsqlDbType.Varchar) { MaximumLength = 32, Required = false };
        public static readonly IntField Pages = new() { Minimum = 0, Required = false };
        public static readonly IntArrayField SmartPages = new() { Minimum = 1, Maximum = 5000, MaximumLength = 5000 };
        public static readonly IntField Chapters = new() { Minimum = 0, Required = false };
        public static readonly IntField Figures = new() { Minimum = 0, Required = false };
        public static readonly IntField Attempts = new() { Minimum = 0 };

        // The view a profile chose for a book (none is automatic), pages of a PDF and where a page lies in the Smart Book.
        public static readonly EnumField ReadingViewTypeId = new(typeof(ReadingView));
        public static readonly IntField PageNumber = new() { Minimum = 1, Maximum = 100_000 };
        public static readonly IntField BlockIndex = new() { Minimum = 0 };
        public static readonly IntArrayField BlockIndexes = new() { Minimum = 0, Maximum = 1_000_000, MaximumLength = 5_000, IsSet = true };
        public static readonly EnumField TranslationScopeId = new(typeof(ReadingTranslationScope));
        public static readonly StringField RecognizedReason = new(NpgsqlDbType.Varchar) { MaximumLength = 24, AllowBlank = false };
        public static readonly DecimalField Quality = new() { Minimum = 0, Maximum = 1, Scale = 3 };
        public static readonly StringField RecognizedLines = new() { AllowBlank = false };
        public static readonly StringField PageNote = new() { MaximumLength = 4000, AllowBlank = false, Trim = true };
        public static readonly StringField PageAnchor = new(NpgsqlDbType.Varchar) { MaximumLength = 200, AllowBlank = false, Trim = true };
        public static readonly BoolField IsRecommended = new();
        public static readonly BoolField RendersPages = new();
        public static readonly LongField PageNoteId = new() { Minimum = 1 };
    }
}
