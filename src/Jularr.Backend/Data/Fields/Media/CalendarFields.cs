namespace Jularr.Backend.Data.Fields.Media
{
    public static class CalendarFields
    {
        public static readonly DateField Day = new();
        public static readonly IntField Days = new() { Minimum = 1, Maximum = 62 };
        public static readonly IntField SeasonDays = new() { Minimum = 1, Maximum = 100 };
        // The IANA name of the reader's time zone; the days of the range are days of that zone.
        public static readonly StringField TimeZone = new() { AllowBlank = false, MaximumLength = 64, Required = false };
        // The moment of release where a source names one.
        public static readonly DateTimeField ReleasedAt = new() { Required = false };
        // Titles of the whole catalog too, not only the profile's own.
        public static readonly BoolField IncludesCatalog = new();
        public static readonly IntField Releases = new() { Minimum = 0 };
        public static readonly IntField OutReleases = new() { Minimum = 0 };
        public static readonly IntField AvailableReleases = new() { Minimum = 0 };
        public static readonly BoolField IsAvailable = new();
        public static readonly BoolField IsWatchlisted = new();
        public static readonly BoolField IsRequested = new();
    }
}
