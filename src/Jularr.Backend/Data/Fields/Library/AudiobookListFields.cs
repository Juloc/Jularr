using Jularr.Backend.Data.Enums.Media;

namespace Jularr.Backend.Data.Fields.Library
{
    public static class AudiobookListFields
    {
        public static readonly EnumField KindId = new(typeof(EditionFormat)) { Required = false };
        public static readonly EnumField StateId = new(typeof(AudiobookListState)) { Required = false };
        public static readonly EnumField SortId = new(typeof(AudiobookListSort));
        public static readonly StringField Query = new() { MaximumLength = 200, Trim = true, Required = false };
        public static readonly StringField LanguageCode = new() { MaximumLength = 35, Trim = true, Required = false };
        public static readonly LongField PersonId = new() { Minimum = 1, Required = false };
        public static readonly LongField SeriesId = new() { Minimum = 1, Required = false };
    }
}
