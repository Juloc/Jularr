using Base.Ui;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Library.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The one heart of every page with titles (Discover, Library, Favorites, Calendar): base's <see cref="MediaHeart"/> on the door <see cref="FavoriteHeartPage"/>. A page gives it to its cards and rows and writes <see cref="Script"/> once;
/// with it the heart changes at once and the person stays where they are (<c>Assets/heart.js</c>), without script the door leads back to <c>back</c>.
/// </summary>
public static class FavoriteHearts
{
    /// <param name="back">The page's own address, where the door leads back to without script.</param>
    public static MediaHeart Of(LibraryItemV1 title, string back) => Of(title.Id, title.IsWatchlisted, back);

    /// <inheritdoc cref="Of(LibraryItemV1, string)"/>
    public static MediaHeart Of(ContinueItemV1 title, string back) => Of(title.WorkId, title.IsWatchlisted, back);

    /// <summary>The heart of a title that is neither of these (a release of the calendar).</summary>
    public static MediaHeart Of(long workId, bool on, string back) => new(FavoriteHeartPage.Door(workId), on, ("back", back));

    /// <summary>The script with the two words it writes on a heart that changed (each with its {title} open); titles added later (base's Pager) need nothing more.</summary>
    public static readonly IComponent Script = new Compose((ref Html h) =>
    {
        h.Use("heart.js");
        h.Open(Tag.Span); h.Flag(Attr.Hidden);
        h.AttrT(Attr.Data("heart-on"), "media.unlike"); h.AttrT(Attr.Data("heart-off"), "media.like");
        h.Close(Tag.Span);
    });
}
