using Base.Ui;
using Jularr.Backend.Data.User.Discover.V1;

namespace Jularr.Web.Pages;

/// <summary>The one row of the titles the person started (Discover and Library, every medium and each alone): the word that fits the medium, cards or, in the list view, a few rows.</summary>
public static class StartedTitles
{
    /// <summary>How many a list shows, so that the titles of the page follow soon.</summary>
    public const int Rows = 4;

    public static ReadContinueParametersV1 Of(LibraryKind? kind)
    {
        var (types, subtypes) = MediaPages.Filter(kind);
        return new(types, subtypes);
    }

    public static string TextKey(LibraryKind? kind) => "explore.continue." + kind?.Key switch { null => "all", "manga" or "lightnovels" or "buecher" => "read", "musik" => "listen", "spiele" => "play", _ => "watch" };

    public static MediaCard Card(ContinueItemV1 x, MediaListQuery query, TextSet texts) => MediaCards.Started(x, texts, query.Kind is null, MediaCards.DetailsHref(x.WorkId), FavoriteHearts.Of(x, query.Here), query.Here, ContinueHidePage.Line(x.WorkId));

    public static MediaItem Item(ContinueItemV1 x, MediaListQuery query, TextSet texts) => MediaCards.Item(x, texts, query.Kind is null, MediaCards.DetailsHref(x.WorkId), FavoriteHearts.Of(x, query.Here), ContinueHidePage.Line(x.WorkId));
}
