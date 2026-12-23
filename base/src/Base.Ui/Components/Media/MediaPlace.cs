namespace Base.Ui;

/// <summary>One medium of a <see cref="MediaPlace"/>: the key of its name, the page's own address for it, its icon, and whether the page shows it now.</summary>
public readonly record struct MediaChoice(string TextKey, string Href, string IconName, bool Current = false);

/// <summary>How a <see cref="MediaPlace"/> looks on a phone. Every form is made of a word, an icon, a key, a tray and a sheet from below, so a native app draws the same.</summary>
public enum MediaPlaceForm
{
    /// <summary>The top bar has two lines: the page's name and under it the medium with its icon; the whole of it is one key, the sheet has a tile for every medium.</summary>
    UnderName,
    /// <summary>The top bar has the page's name; under it a tray with an icon for every medium, where the chosen one is the raised key and says its name. One tap, no sheet.</summary>
    Row,
    /// <summary>The top bar has the page's name; the medium is the large heading of the page, a key with its icon and an arrow; the sheet has a line for every medium.</summary>
    Heading,
}

/// <summary>
/// Which medium a page shows, on a PHONE (a computer has the media in its side menu): one part for every page with media, in one of three forms (<see cref="Form"/>). The page stays, only the medium changes (each <see cref="MediaChoice.Href"/> is the same page). Call <see cref="Put"/> once.
/// Without script the key is a link to the sheet (<c>:target</c>).
/// </summary>
/// <param name="pageKey">The text key of the page's name ("Library"), without the medium.</param>
/// <param name="kinds">Every medium, "All" first; one is <see cref="MediaChoice.Current"/>.</param>
public sealed class MediaPlace(string pageKey, params MediaChoice[] kinds)
{
    private const string SheetId = "media-kinds";

    public MediaPlaceForm Form { get; init; }

    /// <summary>Puts the name and the medium into the phone's bar and the rest (the sheet, the row, the heading) into the page; call it before the page's other parts, so what is seen stands first.</summary>
    public void Put(PageBody page)
    {
        page.TopBarSlot(new Written(WriteKey));
        if (Form == MediaPlaceForm.Row) { page.Add(new Written(WriteRow)); return; }
        if (Form == MediaPlaceForm.Heading) page.Add(new Written(WriteHeading));
        page.Add(new BottomSheet(SheetId, pageKey, new Written(WriteChoices)));
    }

    /// <summary>What the sheet shows: the tray with every medium.</summary>
    public IComponent Choices => new Written(WriteChoices);

    private MediaChoice Now => Array.Find(kinds, k => k.Current) is { TextKey: not null } now ? now : kinds[0];

    private void WriteKey(ref Html h)
    {
        MediaStyles.Use(ref h);
        h.Use("c/MediaBack.js");        // a page of media is a list a title leads back to
        var opens = Form == MediaPlaceForm.UnderName;
        h.Open(opens ? Tag.A : Tag.Div); h.Class("slot-phone"u8); h.Class("media-place"u8);
        if (opens) h.Set(Attr.Href, BottomSheet.Opener(SheetId));
        h.Open(Tag.Span); h.Class("media-place-page"u8); h.T(pageKey); h.Close(Tag.Span);
        if (opens) { h.Open(Tag.Span); h.Class("media-place-kind"u8); WriteNow(ref h); h.Close(Tag.Span); }
        h.Close(opens ? Tag.A : Tag.Div);
    }

    private void WriteNow(ref Html h)
    {
        Icon.WriteSmall(ref h, Now.IconName); h.Open(Tag.Span); h.T(Now.TextKey); h.Close(Tag.Span); Icon.WriteSmall(ref h, Ic.Down);
    }

    private void WriteHeading(ref Html h)
    {
        h.Open(Tag.A); h.Class("media-place-head"u8); h.Set(Attr.Href, BottomSheet.Opener(SheetId));
        Icon.Write(ref h, Now.IconName); h.Open(Tag.Span); h.T(Now.TextKey); h.Close(Tag.Span); Icon.WriteSmall(ref h, Ic.Down);
        h.Close(Tag.A);
    }

    private void WriteChoices(ref Html h)
    {
        var lines = Form == MediaPlaceForm.Heading;
        h.Open(Tag.Nav); h.Class("media-kinds"u8); if (lines) h.Class("lines"u8); h.AttrT(Attr.AriaLabel, "media.kinds");
        foreach (var k in kinds)
        {
            h.Open(Tag.A); h.Set(Attr.Href, k.Href); if (k.Current) h.Set(Attr.AriaCurrent, "page");
            Icon.Write(ref h, k.IconName); h.Open(Tag.Span); h.T(k.TextKey); h.Close(Tag.Span);
            if (lines && k.Current) Icon.WriteSmall(ref h, Ic.Check);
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
