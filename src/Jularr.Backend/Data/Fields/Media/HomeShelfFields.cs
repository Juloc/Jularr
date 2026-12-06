using Jularr.Backend.Data.Enums.Media;

namespace Jularr.Backend.Data.Fields.Media
{
    public static class HomeShelfFields
    {
        public static readonly EnumField HomeShelfTypeId = new(typeof(HomeShelfType));
        public static readonly BoolField IsHidden = new();
        public static readonly StringArrayField Keys = new() { ItemMaximumLength = 32, MaximumLength = 32 };
    }

    /// <summary>One row of the TV's home page as the server describes it.</summary>
    public static class TvHomeRowFields
    {
        public static readonly StringField Kind = new() { MaximumLength = 32, AllowBlank = false };
        public static readonly StringField Title = new() { MaximumLength = 200, AllowBlank = false };
        /// <summary>A TV app version such as 0.3.0.</summary>
        public static readonly StringField Version = new() { MaximumLength = 32, AllowBlank = false };
        /// <summary>Where a TV menu entry sits: "main" or "footer".</summary>
        public static readonly StringField Place = new() { MaximumLength = 16, AllowBlank = false };
    }
}
