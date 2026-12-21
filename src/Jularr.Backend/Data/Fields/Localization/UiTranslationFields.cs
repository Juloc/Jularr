using Jularr.Backend.Data.Enums.Localization;
using NpgsqlTypes;

namespace Jularr.Backend.Data.Fields.Localization
{
    public static class UiTranslationMessageFields
    {
        public static readonly LongField Id = new() { Minimum = 1 };
        public static readonly StringField Key = new(NpgsqlDbType.Varchar) { MaximumLength = 200, AllowBlank = false };
        public static readonly StringField EnglishText = new(NpgsqlDbType.Varchar) { MaximumLength = 8192, AllowBlank = false };
        public static readonly StringField Description = new(NpgsqlDbType.Varchar) { MaximumLength = 8192, AllowBlank = false, Required = false };
        public static readonly LongField Version = new() { Minimum = 1 };
        public static readonly DateTimeField UpdatedAt = new();
    }

    /// <summary>Inputs of a texts read that are no column.</summary>
    public static class UiTextQueryFields
    {
        /// <summary>Only the keys that start with this, such as "tv." for the TV app.</summary>
        public static readonly StringField KeyPrefix = new(NpgsqlDbType.Varchar) { MaximumLength = 40, AllowBlank = false, Required = false };

        /// <summary>Words of the key, the English text or the translation, in any case, anywhere in it.</summary>
        public static readonly StringField Search = new(NpgsqlDbType.Varchar) { MaximumLength = 100, AllowBlank = false, Required = false };

        /// <summary>Only the texts of this language that have no usable translation (none yet, or a missing or outdated one); nothing is missing in English, the source.</summary>
        public static readonly BoolField MissingOnly = new();
    }

    public static class UiTranslationFields
    {
        public static readonly LongField Id = new() { Minimum = 1 };
        public static readonly LongField UiLocaleId = new() { Minimum = 1 };
        public static readonly LongField UiTranslationMessageId = new() { Minimum = 1 };
        public static readonly StringField Text = new(NpgsqlDbType.Varchar) { MaximumLength = 8192, AllowBlank = false, Required = false };
        public static readonly EnumField UiTranslationStatusTypeId = new(typeof(UiTranslationStatusType));
        public static readonly LongField MessageVersion = new() { Minimum = 1 };
        public static readonly LongField Version = new() { Minimum = 1 };
        public static readonly DateTimeField UpdatedAt = new();
    }

    public static class UiTranslationStatusTypeFields
    {
        public static readonly EnumField Id = new(typeof(UiTranslationStatusType));
        public static readonly StringField Key = new() { AllowBlank = false };
    }
}
