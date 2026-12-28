using System.Globalization;
using Base.Service;
using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>
/// The line over the episodes of a title: the seasons, how large the pictures are, tiles or list. Base's <see cref="EpisodeHead"/> with the size slider beside its switch, which it has no place for.
/// The slider acts while it is dragged and keeps the size on release (<c>Assets/title-page.js</c>), on this device and with the account.
/// </summary>
internal sealed class TitleEpisodeHead(SeasonTabs? seasons, SeasonTabs? parts, Capsule? view, int size) : IComponent
{
    /// <summary>The key that asks for the season that is shown; null when there is nothing of it to ask for.</summary>
    public PostButton? Ask { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/Media.css"); h.Use("c/Episodes.css");
        h.Open(Tag.Div); h.Class("episode-head"u8);
        if (seasons is not null || parts is not null) { h.Open(Tag.Div); h.Class("episode-choice"u8); seasons?.Write(ref h); parts?.Write(ref h); h.Close(Tag.Div); }
        if (Ask is not null) { h.Use("title-page.css"); h.Open(Tag.Div); h.Class("season-ask"u8); Ask.Write(ref h); h.Close(Tag.Div); }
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
internal sealed class TitleCardsHead(Capsule view, int size, Capsule? drafts = null) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/Media.css"); h.Use("c/MediaView.js"); h.Use("kit.js"); h.Use("title-page.css");
        h.Open(Tag.Div); h.Class("cards-head"u8);
        if (drafts is not null) { h.Open(Tag.Div); h.Class("drafts"u8); drafts.Write(ref h); h.Close(Tag.Div); }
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
