namespace Jularr.Backend.Data.Fields.Media
{
    public static class PersonFollowFields
    {
        public static readonly BoolField Switch = new();
        public static readonly LongField ReleaseId = new() { Minimum = 1 };
        public static readonly LongArrayField ReleaseIds = new() { Minimum = 1 };
    }
}
