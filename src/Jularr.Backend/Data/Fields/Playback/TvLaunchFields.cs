namespace Jularr.Backend.Data.Fields.Playback
{
    public static class TvLaunchFields
    {
        public static readonly GuidField Id = new();
        public static readonly BoolField IsDelivered = new();
        public static readonly BoolField IsExpired = new();
        public static readonly GuidField CompanionId = new() { Required = false };
        public static readonly GuidField PendingId = new() { Required = false };
        public static readonly LongField PendingMediaAssetId = new() { Minimum = 1, Required = false };
    }
}
