using Jularr.Backend.Data.Enums.Media;
using NpgsqlTypes;

namespace Jularr.Backend.Data.Fields.Media
{
    // Titles known from a provider's catalog, kept as catalog Works.
    public static class ExternalWorkFields
    {
        public static readonly StringField Namespace = new(NpgsqlDbType.Varchar) { AllowBlank = false, MaximumLength = 16 };
        public static readonly StringField Value = new(NpgsqlDbType.Varchar) { AllowBlank = false, MaximumLength = 64 };
        public static readonly StringField Title = new(NpgsqlDbType.Varchar) { AllowBlank = false, Trim = true, MaximumLength = 500 };
        public static readonly StringField OriginalTitle = new(NpgsqlDbType.Varchar) { MaximumLength = 500, Required = false };
        public static readonly StringField Overview = new(NpgsqlDbType.Varchar) { MaximumLength = 4000, Required = false };
        public static readonly StringField Creator = new(NpgsqlDbType.Varchar) { MaximumLength = 4000, Required = false };
        public static readonly StringField ImageUrl = new(NpgsqlDbType.Varchar) { MaximumLength = 500, Required = false };
        public static readonly StringField BackdropUrl = new(NpgsqlDbType.Varchar) { MaximumLength = 500, Required = false };
        public static readonly IntField TrendingRank = new() { Minimum = 1, Required = false };
        public static readonly DateTimeField FetchedAt = new();
        public static readonly DateField ListedOn = new() { Required = false };
        public static readonly DateTimeField ChangesReadAt = new() { Required = false };
        public static readonly IntField Limit = new() { Minimum = 1, Maximum = 1000 };
        public static readonly IntField Offset = new() { Minimum = 0 };
        // The place of a Discover shelf or scope in its request.
        public static readonly IntField Shelf = new() { Minimum = 0 };
        public static readonly IntField Candidates = new() { Minimum = 1, Maximum = 10000 };
        public static readonly IntField TopVotes = new() { Minimum = 0 };
        // An anime season, 1 winter to 4 fall, and the year it counts to.
        public static readonly IntField Season = new() { Minimum = 1, Maximum = 4 };
        public static readonly IntField SeasonYear = new() { Minimum = 1800, Maximum = 2200 };
        public static readonly DateField Day = new();
        public static readonly StringField Shelves = new() { AllowBlank = false };
        public static readonly StringField SearchTerms = new() { AllowBlank = false, MaximumLength = 1000 };
        public static readonly IntField RequestsPerMinute = new() { Minimum = 1, Maximum = 600 };
        public static readonly BoolField PausesWhileUsed = new();
        public static readonly IntField Cursor = new() { Minimum = 1, Required = false };
        public static readonly LongField Version = new() { Minimum = 1 };
        public static readonly TimeField StartsAt = new();
        public static readonly TimeField EndsAt = new();
        public static readonly LongField Entries = new() { Minimum = 0 };
        public static readonly LongField Pending = new() { Minimum = 0 };
        // When the worker last counted a catalog's titles; null before its first count.
        public static readonly DateTimeField CountedAt = new() { Required = false };
        public static readonly EnumField Tier = new(typeof(CachingTier));
        // Works a pass leaves out for now, such as titles that just could not be detailed.
        public static readonly LongArrayField WorkIds = new() { Minimum = 1, MaximumLength = 10000, IsSet = true };
        public static readonly BoolField IsDetailed = new();
        // Whether Discover keeps its lists (the Caching module is on).
        public static readonly BoolField KeepsDiscoverLists = new();
        public static readonly BoolField AreDetailsUnavailable = new();
        // Whether something ties a Work to the library (WorkLibraryRelations).
        public static readonly BoolField IsInLibrary = new();
        public static readonly BoolField HoldsValue = new();
        // The kinds of a profile's taste: a media type (0 for every type of its subtype) and its subtype (0 for none), in pairs.
        public static readonly IntArrayField KindTypes = new() { Minimum = 0, MaximumLength = 20 };
        public static readonly IntArrayField KindSubtypes = new() { Minimum = 0, MaximumLength = 20 };
        public static readonly EnumField Genre = new(typeof(Genre));
        // A stored "For you" shelf: its scope, its place among a profile's rows (0 for the liked genres, then the favourite genres) and its genre (0 for none).
        public static readonly StringField TasteScope = new() { MaximumLength = 32, AllowBlank = false };
        public static readonly IntField TasteRank = new() { Minimum = 0, Maximum = 9 };
        public static readonly IntField TasteGenre = new() { Minimum = 0, Maximum = 255 };
        public static readonly StringField TasteJson = new() { AllowBlank = false };
    }
}
