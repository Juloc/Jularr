namespace Base.Ui;

/// <summary>One medium of a <see cref="MediaPlace"/>: the key of its name, the page's own address for it, its icon, and whether the page shows it now.</summary>
public readonly record struct MediaChoice(string TextKey, string Href, string IconName, bool Current = false);

/// <summary>
/// Which medium a page shows, on a PHONE (a computer has the media in its side menu): the top bar says where one is, the page's name and under it the medium with its icon ("Library / Anime"), ONE key that opens the sheet with every medium, a large icon over its name; the page stays, only the
/// medium changes (each <see cref="MediaChoice.Href"/> is the same page). The same part on every page with media: call <see cref="Put"/> once. With <see cref="Row"/> the bar has the name only and the media are a row of icons in the kit's tray under it, where the chosen one says its name.
/// Without script the key is a link to the sheet (<c>:target</c>).
/// </summary>
/// <param name="pageKey">The text key of the page's name ("Library"), without the medium.</param>
/// <param name="kinds">Every medium, "All" first; one is <see cref="MediaChoice.Current"/>.</param>
public sealed class MediaPlace(string pageKey, params MediaChoice[] kinds)
{
    private const string SheetId = "media-kinds";

    /// <summary>The media stand as a row of icons under the bar instead of behind the name.</summary>
    public bool Row { get; init; }

    /// <summary>Puts the name and the medium into the phone's bar and the sheet (or the row) into the page; call it before the page's other parts, so the row stands first.</summary>
    public void Put(PageBody page)
    {
        page.TopBarSlot(new Written(WriteKey));
        page.Add(Row ? new Written(WriteRow) : new BottomSheet(SheetId, pageKey, new Written(WriteTiles)));
    }

    /// <summary>What the sheet shows: the tray with every medium.</summary>
    public IComponent Tiles => new Written(WriteTiles);

    private MediaChoice Now => Array.Find(kinds, k => k.Current) is { TextKey: not null } now ? now : kinds[0];

    private void WriteKey(ref Html h)
    {
        MediaStyles.Use(ref h);
        h.Use("c/MediaBack.js");        // a page of media is a list a title leads back to
        h.Open(Row ? Tag.Div : Tag.A); h.Class("slot-phone"u8); h.Class("media-place"u8);
        if (!Row) h.Set(Attr.Href, BottomSheet.Opener(SheetId));
        h.Open(Tag.Span); h.Class("media-place-page"u8); h.T(pageKey); h.Close(Tag.Span);
        if (!Row)
        {
            h.Open(Tag.Span); h.Class("media-place-kind"u8);
            Icon.WriteSmall(ref h, Now.IconName); h.Open(Tag.Span); h.T(Now.TextKey); h.Close(Tag.Span); Icon.WriteSmall(ref h, Ic.Down);
            h.Close(Tag.Span);
        }
        h.Close(Row ? Tag.Div : Tag.A);
    }

    private void WriteTiles(ref Html h)
    {
        h.Open(Tag.Nav); h.Class("media-kinds"u8); h.AttrT(Attr.AriaLabel, "media.kinds");
        foreach (var k in kinds)
        {
            h.Open(Tag.A); h.Set(Attr.Href, k.Href); if (k.Current) h.Set(Attr.AriaCurrent, "page");
            Icon.Write(ref h, k.IconName); h.Open(Tag.Span); h.T(k.TextKey); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        h.Close(Tag.Nav);
    }

    private void WriteRow(ref Html h)
    {
        h.Use("c/Swipe.js");
        h.Open(Tag.Div); h.Class("media-kind-row"u8);
        h.Open(Tag.Nav); h.Class("capsule"u8); h.Class("swipe"u8); h.AttrT(Attr.AriaLabel, "media.kinds");
        foreach (var k in kinds)
        {
            h.Open(Tag.A); h.Class("capsule-item"u8); h.Set(Attr.Href, k.Href); if (k.Current) h.Set(Attr.AriaCurrent, "page"); else h.AttrT(Attr.Title, k.TextKey);
            Icon.Write(ref h, k.IconName); h.Open(Tag.Span); if (!k.Current) h.Class("sr-only"u8); h.T(k.TextKey); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        h.Open(Tag.BSwipe); h.Close(Tag.BSwipe);
        h.Close(Tag.Nav);
        h.Close(Tag.Div);
    }
}
