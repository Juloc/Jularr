using System.Globalization;
using Base.Service;
using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>
/// The line over the episodes of a title: the seasons, how large the pictures are, tiles or list. Base's <see cref="EpisodeHead"/> with the size slider beside its switch, which it has no place for.
/// The slider acts while it is dragged and keeps the size on release (<c>Assets/title-page.js</c>), on this device and with the account.
/// </summary>
internal sealed class TitleEpisodeHead(IComponent? seasons, SeasonTabs? parts, Capsule? view, int size) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/Media.css"); h.Use("c/Episodes.css");
        h.Open(Tag.Div); h.Class("episode-head"u8);
        if (seasons is not null || parts is not null) { h.Open(Tag.Div); h.Class("episode-choice"u8); seasons?.Write(ref h); parts?.Write(ref h); h.Close(Tag.Div); }
        if (view is not null) { Slider(ref h); view.Write(ref h); }
        h.Close(Tag.Div);
    }

    private void Slider(ref Html h)
    {
        h.Use("title-page.js");
        h.Open(Tag.Div); h.Class("media-view-size"u8); h.Class("episode-size"u8);
        h.Set(Attr.Data("cookie"), MediaSizes.EpisodeCookie); h.Set(Attr.Data("action"), MediaSizePage.Path);
        if (h.FormToken is { } token) { h.Set(Attr.Data("token-name"), RequestChecks.TokenField); h.Set(Attr.Data("token"), token); }
        Icon.WriteSmall(ref h, Ic.Grid, "media-view-small");
        h.Open(Tag.Input); h.Class("rng"u8); MediaSizes.Classes(ref h, size); h.Set(Attr.Type, "range"); h.AttrT(Attr.AriaLabel, "media.view.size");
        h.Set(Attr.Min, "0"); h.Set(Attr.Max, "100"); h.Set(Attr.Step, "1"); h.Set(Attr.Value, size.ToString(CultureInfo.InvariantCulture)); h.Set(Attr.Autocomplete, "off");
        h.Close(Tag.Input);
        Icon.WriteSmall(ref h, Ic.Image, "media-view-large");
        h.Close(Tag.Div);
    }
}

/// <summary>The line over a tab of cards (the similar titles): how large they are, tiles or list. The slider is base's own (<c>MediaView.js</c>), which stands only in a list page's bar there: the same markup, the same kept size.</summary>
internal sealed class TitleCardsHead(Capsule view, int size) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/Media.css"); h.Use("c/MediaView.js"); h.Use("kit.js"); h.Use("title-page.css");
        h.Open(Tag.Div); h.Class("cards-head"u8);
        h.Open(Tag.BViewSize); h.Set(Attr.Data("cookie"), MediaView.SizeCookie); h.Set(Attr.Data("old"), MediaView.OldSizeField); h.Set(Attr.Data("action"), MediaSizePage.Path);
        if (h.FormToken is { } token) { h.Set(Attr.Data("token-name"), RequestChecks.TokenField); h.Set(Attr.Data("token"), token); }
        h.Open(Tag.Div); h.Class("media-view-size"u8);
        Icon.WriteSmall(ref h, Ic.Grid, "media-view-small");
        h.Open(Tag.Input); h.Class("rng"u8); MediaSizes.Classes(ref h, size); h.Set(Attr.Type, "range"); h.Set(Attr.NameOf, MediaView.SizeField); h.AttrT(Attr.AriaLabel, "media.view.size");
        h.Set(Attr.Min, "0"); h.Set(Attr.Max, "100"); h.Set(Attr.Step, "1"); h.Set(Attr.Value, size.ToString(CultureInfo.InvariantCulture)); h.Set(Attr.Autocomplete, "off");
        h.Close(Tag.Input);
        Icon.WriteSmall(ref h, Ic.Image, "media-view-large");
        h.Close(Tag.Div);
        h.Close(Tag.BViewSize);
        view.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>The episodes in the size the person chose: the stylesheet makes the width of a tile, or of a row's picture, of the two classes, and the third says how many words have room beside it.</summary>
internal sealed class SizedEpisodes(EpisodeGrid grid, int size) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("title-page.css");
        h.Open(Tag.Div); h.Class("episode-sized"u8); MediaSizes.Classes(ref h, size); h.Class(size < 15 ? "room-0"u8 : size < 40 ? "room-1"u8 : size < 70 ? "room-2"u8 : "room-3"u8);
        grid.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>A season with whether it is here: all of it, in part, looked for, asked for, or not at all.</summary>
internal readonly record struct SeasonPlate(SeasonTab Tab, MediaAvailability State);

/// <summary>
/// The seasons of a title as base's <see cref="SeasonTabs"/> writes them, each with the sign of what is here of it, which base has no place for: with many seasons the number has it at its corner. A season that is not here is faint.
/// The markup is base's, so its style and its scripts hold.
/// </summary>
internal sealed class SeasonPlates(EpisodeWord word, SeasonPlate[] items) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/Media.css"); h.Use("c/Episodes.css"); h.Use("c/Swipe.js"); h.Use("c/SeasonTabs.js"); h.Use("title-page.css");
        var many = items.Length > SeasonTabs.Many;
        h.Open(Tag.Div); h.Class("season-row"u8); if (many) h.Class("many"u8);
        if (many) { h.Open(Tag.Span); h.Class("season-word"u8); h.Set(Attr.AriaHidden, "true"); h.T("title.seasons"); h.Close(Tag.Span); }
        h.Open(Tag.Div); h.Class("season-track"u8);
        h.Open(Tag.Nav); h.Class("season-tabs"u8); h.Class("swipe"u8); if (many) h.Class("many"u8); h.AttrT(Attr.AriaLabel, "title.seasons");
        foreach (var item in items) Plate(ref h, item, many);
        h.Open(Tag.BSwipe); h.Close(Tag.BSwipe);
        h.Close(Tag.Nav);
        Arrow(ref h, "media.row.previous", Ic.Left, "-1");
        Arrow(ref h, "media.row.next", Ic.Right, "1");
        h.Open(Tag.BSeasons); h.Close(Tag.BSeasons);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private void Plate(ref Html h, SeasonPlate item, bool many)
    {
        var x = item.Tab;
        var done = x.Of > 0 && x.Done == x.Of;
        var begun = !done && x.Done > 0;
        var (sign, say) = item.State switch
        {
            MediaAvailability.Have => ("have", "media.state.have"),
            MediaAvailability.Partial => ("partial", "title.season.partial"),
            MediaAvailability.Searching => ("searching", "media.state.searching"),
            MediaAvailability.Requested => ("asked", "media.state.requested"),
            _ => (null, (string?)null),
        };
        h.Open(Tag.A); h.Class("season-tab"u8); if (done) h.Class("done"u8); if (begun) h.Class("begun"u8); if (sign is null) h.Class("gone"u8);
        h.Set(Attr.Href, x.Href); if (x.Current) h.Set(Attr.AriaCurrent, "true"); if (many) h.Set(Attr.Title, x.Name);
        h.Open(Tag.Strong);
        if (many) { h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(x.Name); h.Close(Tag.Span); h.Open(Tag.Span); h.Set(Attr.AriaHidden, "true"); h.Text(x.Short!); h.Close(Tag.Span); }
        else h.Text(x.Name);
        h.Close(Tag.Strong);
        if (sign is not null)
        {
            h.Open(Tag.Span); h.Class("season-mark"u8); h.Class(sign); h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, say!); h.AttrT(Attr.Title, say!);
            if (item.State != MediaAvailability.Partial) Icon.WriteSmall(ref h, item.State switch { MediaAvailability.Have => Ic.Check, MediaAvailability.Searching => Ic.Search, _ => Ic.Clock });
            h.Close(Tag.Span);
        }
        h.Open(Tag.Span); h.Class("season-state"u8);
        if (done)
        {
            h.Open(Tag.Span); h.Class("seen-sign"u8); h.Class("small"u8); h.Set(Attr.AriaHidden, "true"); Icon.WriteSmall(ref h, Ic.Check); h.Close(Tag.Span);
            h.Open(Tag.Span); if (many) h.Class("sr-only"u8); h.T(EpisodeSeen.TextKey(word)); h.Close(Tag.Span);
        }
        else if (begun)
        {
            h.Open(Tag.Span); if (many) h.Class("sr-only"u8); h.Number(x.Done); h.Text(" / "); h.Number(x.Of); h.Close(Tag.Span);
            new Meter(x.Done, x.Of) { Bare = true, Form = PartForm.A, LabelKey = "media.progress" }.Write(ref h);
        }
        else { h.Open(Tag.Span); if (many) h.Class("sr-only"u8); h.Text(x.Note ?? ""); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        h.Close(Tag.A);
    }

    // shown by the script where more follows
    private static void Arrow(ref Html h, string key, string icon, string step)
    {
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class("media-arrow"u8); h.Set(Attr.Type, "button"); if (step == "-1") h.Flag(Attr.Disabled); h.Flag(Attr.Hidden);
        h.AttrT(Attr.AriaLabel, key); h.AttrT(Attr.Title, key); h.Set(Attr.Data("step"), step);
        Icon.WriteSmall(ref h, icon);
        h.Close(Tag.Button);
    }
}
