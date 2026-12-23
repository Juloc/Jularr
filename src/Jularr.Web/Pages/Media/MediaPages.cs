using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>
/// The head of every page with media (Discover, Library, Favourites, Requests, Statistics, Calendar), so the choice of the medium is the same part everywhere: a computer has the media in the side menu and the heading "Library · Anime";
/// a phone has the page's name and the medium in the top bar, which open one sheet with every medium (base's <see cref="MediaPlace"/>). Changing the medium keeps the page.
/// </summary>
public static class MediaPages
{
    /// <param name="pageKey">The text key of the page's name.</param>
    /// <param name="path">The page's path, whose places in the menu are <see cref="LibraryKind.PlaceOf"/>.</param>
    /// <param name="href">The page's address for a medium (null: every medium).</param>
    public static void Head(PageBody page, string pageKey, string path, LibraryKind? kind, TextSet texts, Func<LibraryKind?, string>? href = null)
    {
        href ??= k => k is null ? path : path + "/" + k.Key;
        var name = MediaCards.Plain(texts, pageKey);
        page.TitleOf(kind is null ? name : name + " · " + MediaCards.Plain(texts, kind.TextKey));
        page.Place(LibraryKind.PlaceOf(path, kind));
        var kinds = new List<MediaChoice> { new("mylibrary.all", href(null), Ic.Grid, kind is null) };
        foreach (var k in LibraryKind.Shown) kinds.Add(new(k.TextKey, href(k), MediaCards.KindIcon(k.Type, k.Subtype), k == kind));
        new MediaPlace(pageKey, [.. kinds]).Put(page);
    }

    /// <summary>The types and subtypes a service filters by for a medium; none for every medium.</summary>
    public static (Jularr.Backend.Data.Enums.Media.MediaType[]? Types, Jularr.Backend.Data.Enums.Media.MediaSubtype[]? Subtypes) Filter(LibraryKind? kind) =>
        (kind?.Type is { } type ? [type] : null, kind?.Subtype is { } subtype ? [subtype] : null);
}
