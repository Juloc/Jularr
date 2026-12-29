namespace Jularr.Backend.Data.Fields.Library
{
    public static class AudiobookAdminFields
    {
        public static readonly StringField Name = new() { MaximumLength = 300, Trim = true, AllowBlank = false };
        public static readonly StringField Figure = new() { MaximumLength = 300, Trim = true, Required = false };
    }
}
