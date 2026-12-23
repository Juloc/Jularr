using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>
/// The head of every page with media (Discover, Library, Favourites, Requests, Statistics, Calendar), so the choice of the medium is the same part everywhere: a computer has the media in the side menu and the heading "Library · Anime";
/// a phone has the page's name and the medium in the top bar, which open one sheet with every medium (base's <see cref="MediaPlace"/>). Changing the medium keeps the page.
/// </summary>
public static class MediaPages
{
    /// <summary>DRAFT: the three forms of the medium on a phone (a: under the page's name with a sheet of tiles, b: a row of icons, c: as the heading with a sheet of lines).</summary>
    /// <param name="own">What else the page lets him choose: the page has ONE panel with a row for each.</param>
    public static DraftChoice Draft(PageContext c, params (string Key, string Name, int Count)[] own) => DraftChoice.Read(c, [.. own, ("medium", "Medium am Handy", 3)]);

    /// <param name="pageKey">The text key of the page's name.</param>
    /// <param name="path">The page's path, whose places in the menu are <see cref="LibraryKind.PlaceOf"/>.</param>
    /// <param name="href">The page's address for a medium (null: every medium).</param>
    public static void Head(PageBody page, string pageKey, string path, LibraryKind? kind, TextSet texts, DraftChoice draft, Func<LibraryKind?, string>? href = null)
    {
        href ??= k => k is null ? path : path + "/" + k.Key;
        var name = MediaCards.Plain(texts, pageKey);
        page.TitleOf(kind is null ? name : name + " · " + MediaCards.Plain(texts, kind.TextKey));
        page.Place(LibraryKind.PlaceOf(path, kind));
        page.Add(draft.HasMoreThan("medium") ? draft.Panel(open: false) : new El(Tag.Div, draft.Panel(open: false)).Class("media-kind-row"));     // the medium alone is a phone's choice: a computer shows no panel for it
        var kinds = new List<MediaChoice> { new("mylibrary.all", href(null), Ic.Grid, kind is null) };
        foreach (var k in LibraryKind.Shown) kinds.Add(new(k.TextKey, href(k), MediaCards.KindIcon(k.Type, k.Subtype), k == kind));
        new MediaPlace(pageKey, [.. kinds]) { Form = draft["medium"] switch { 'b' => MediaPlaceForm.Row, 'c' => MediaPlaceForm.Heading, _ => MediaPlaceForm.UnderName } }.Put(page);
    }

    /// <summary>The types and subtypes a service filters by for a medium; none for every medium.</summary>
    public static (Jularr.Backend.Data.Enums.Media.MediaType[]? Types, Jularr.Backend.Data.Enums.Media.MediaSubtype[]? Subtypes) Filter(LibraryKind? kind) =>
        (kind?.Type is { } type ? [type] : null, kind?.Subtype is { } subtype ? [subtype] : null);
}
