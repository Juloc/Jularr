using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Fields.Media;
using Jularr.Backend.Data.Fields.Profile;

namespace Jularr.Backend.Data.User.Home.V1
{
    public sealed class TvHomeParametersV1 : BaseParameters
    {
    }

    /// <summary>
    /// One row of the TV's home page, in order. The TV draws the kinds it knows and skips the others, so a newer server never breaks an older
    /// app. Kinds: "continue", "recent", "discover" (with scope and feed), "series", "movies". The title is in the profile's language.
    /// </summary>
    public sealed class TvHomeRowV1 : BaseResponse
    {
        public TvHomeRowV1(string kind, string title, string? scopeSlug = null, DiscoverFeedType? discoverFeedTypeId = null)
        {
            Kind = kind;
            Title = title;
            ScopeSlug = scopeSlug;
            DiscoverFeedTypeId = discoverFeedTypeId;
        }

        [DataField(typeof(TvHomeRowFields), nameof(TvHomeRowFields.Kind))]
        public string Kind { get; }

        [DataField(typeof(TvHomeRowFields), nameof(TvHomeRowFields.Title))]
        public string Title { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.ScopeSlug), false)]
        public string? ScopeSlug { get; }

        [DataField(typeof(DiscoverFields), nameof(DiscoverFields.DiscoverFeedTypeId), false)]
        public DiscoverFeedType? DiscoverFeedTypeId { get; }
    }

    public sealed class TvMenuParametersV1 : BaseParameters
    {
    }

    /// <summary>
    /// One entry of the TV's side menu, in order. Kinds: "search", "home", "watchlist", "profiles", "settings"; places: "main", "footer".
    /// The TV draws the kinds it knows and skips the others, and always keeps home and settings, so nobody is locked out.
    /// </summary>
    public sealed class TvMenuEntryV1 : BaseResponse
    {
        public TvMenuEntryV1(string kind, string place)
        {
            Kind = kind;
            Place = place;
        }

        [DataField(typeof(TvHomeRowFields), nameof(TvHomeRowFields.Kind))]
        public string Kind { get; }

        [DataField(typeof(TvHomeRowFields), nameof(TvHomeRowFields.Place))]
        public string Place { get; }
    }

    public sealed class TvLookParametersV1 : BaseParameters
    {
    }

    /// <summary>
    /// The TV's colours, from the current profile: the accent the profile chose on the web. The TV keeps its own colours for a value it
    /// cannot read, and on an older server.
    /// </summary>
    public sealed class TvLookV1 : BaseResponse
    {
        public TvLookV1(string accentHex)
        {
            AccentHex = accentHex;
        }

        [DataField(typeof(ProfileFields), nameof(ProfileFields.AccentHex))]
        public string AccentHex { get; }
    }
}
