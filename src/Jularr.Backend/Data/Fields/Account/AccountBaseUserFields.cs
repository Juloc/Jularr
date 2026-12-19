namespace Jularr.Backend.Data.Fields.Account
{
    public static class AccountBaseUserFields
    {
        public static readonly LongField AccountId = new() { Minimum = 1 };
        public static readonly GuidField BaseUserId = new();
        public static readonly DateTimeField ImportedAt = new();
    }
}
