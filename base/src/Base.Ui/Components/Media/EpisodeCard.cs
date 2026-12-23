namespace Base.Ui;

/// <summary>The state of an episode for the person: not seen yet, seen, or missing (not in the library).</summary>
public enum EpisodeState { New, Seen, Missing }

/// <summary>How an <see cref="EpisodeGrid"/> lays its tiles out: <see cref="Tiles"/> with a large picture on top (four to six to a row on a computer, 2 on a phone) or <see cref="List"/> with the picture at the left and the words beside it (1 to a row at every width).</summary>
public enum EpisodeLayout { Tiles, List }

/// <summary>The word for "done" of an <see cref="EpisodeCard"/>: an episode is seen, a volume read, a track heard.</summary>
public enum EpisodeWord { Seen, Read, Heard }

/// <summary>The picture at the start of a media row: the still (16:9) or the poster (2:3) as a raised plate of <see cref="MediaCard"/> (class <c>media-pic</c>), or the quiet tile with the kind's icon. Decoration: the title stands next to it.</summary>
internal sealed class MediaStill(string? image, bool backdrop, string icon) : IComponent
{
    public MediaLoad Load { get; init; }
    public MediaSource[] Sources { get; init; } = [];
    public string Room { get; init; } = "122px";

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        h.Open(Tag.Div); h.Class("media-pic"u8); if (backdrop) h.Class("backdrop"u8); h.Set(Attr.AriaHidden, "true");
        if (image is not null) MediaPicture.Write(ref h, image, Load, Sources, Room);
        else Icon.Write(ref h, icon, "l");
        h.Close(Tag.Div);
    }
}

/// <summary>
/// The keys "Seen" and "Up to here" of an <see cref="EpisodeCard"/> tile: one small post form with labelled buttons (never an empty circle). On a computer they appear while the pointer is on the tile or the keyboard focus is in it; on a touch
/// screen they are not drawn, there the same actions stand on the page behind <see cref="EpisodeCard.SheetHref"/> (a tile without one shows them under its words). An episode not seen has "Seen" (<c>seen=true</c>) and with <see cref="UpTo"/>
/// "Up to here" (<c>seen=upto</c>); a seen one has "Not seen" (<c>seen=false</c>). The given hidden fields travel with the post.
/// </summary>
public sealed record EpisodeSeen(string Action, params (string Name, string Value)[] Fields)
{
    /// <summary>The name of the posted field.</summary>
    public const string Field = "seen";

    /// <summary>Also offer "Up to here": this episode and every one before it.</summary>
    public bool UpTo { get; init; }

    /// <summary>"Seen", "Read" or "Heard".</summary>
    public EpisodeWord Word { get; init; }

    /// <summary>The parts of the page to swap in place after the post, see <see cref="Swap"/>; null for a plain post.</summary>
    public IReadOnlyList<string>? SwapParts { get; init; }

    /// <summary>What the person asked for: true to mark as seen (alone or <see cref="WantedUpTo"/>), false to take the mark away.</summary>
    public static bool Wanted(FormData form) => form.Get(Field) is "true" or "upto";

    /// <summary>Whether the person asked for "Up to here".</summary>
    public static bool WantedUpTo(FormData form) => form.Get(Field) == "upto";

    /// <summary>The text key of the word: "Seen", or with <paramref name="undo"/> "Not seen".</summary>
    public static string TextKey(EpisodeWord word, bool undo = false) => (undo ? "media.episode.un" : "media.episode.") + word switch { EpisodeWord.Read => "read", EpisodeWord.Heard => "heard", _ => "seen" };

    internal void Write(ref Html h, string name, bool seen)
    {
        var swap = Swap.Open(ref h, SwapParts);
        // the name stands on a box of its own: a form's first child is its hidden token, so nothing can be added to the form after it is begun
        h.Open(Tag.Div); h.Class("episode-keys"u8); h.Set(Attr.Role, "group"); h.Set(Attr.AriaLabel, name);
        Form.Begin(ref h, Action, "");
        foreach (var f in Fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, f.Name); h.Set(Attr.Value, f.Value); }
        if (seen) Key(ref h, TextKey(Word, undo: true), "false", Ic.X);
        else
        {
            Key(ref h, TextKey(Word), "true", Ic.Check);
            if (UpTo) Key(ref h, "media.episode.up_to", "upto", Ic.CheckCircle);
        }
        h.Close(Tag.Form);
        h.Close(Tag.Div);
        if (swap) h.Close(Tag.BSwap);
    }

    private static void Key(ref Html h, string textKey, string value, string icon)
    {
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("cmp"u8); h.Set(Attr.Type, "submit"); h.Set(Attr.NameOf, Field); h.Set(Attr.Value, value);
        Icon.WriteSmall(ref h, icon); h.Open(Tag.Span); h.T(textKey); h.Close(Tag.Span);
        h.Close(Tag.Button);
    }
}

/// <summary>
/// One episode as a line of a <see cref="RowList"/>: the kit's <see cref="ListRow"/> with the still as its lead, "S1 · F7 · title" as its name, the facts (length, air date: words of the page) as its second line, the state as a <see cref="Badge"/>
/// at the end and the progress as the kit's <see cref="Meter"/> under the facts. With <see cref="PlayHref"/> the whole row is the one link (it plays, or resumes at <see cref="ResumeAt"/>, which shows as words under the facts); without it
/// (a missing episode) the row is no link. Words of the data are written escaped.
/// </summary>
/// <param name="label">The number as the page writes it ("S1 · F7").</param>
/// <param name="title">The episode's title.</param>
public sealed class EpisodeCard(string label, string title) : IComponent
{
    public string? Image { get; init; }

    /// <summary>The line under the title ("42 min · 12 Dec 2026").</summary>
    public string? Facts { get; init; }
    public EpisodeState State { get; init; } = EpisodeState.New;

    /// <summary>Whole percent 0 to 100 of the bar under the facts; null for none (a bar is only for an episode that was started).</summary>
    public int? Progress { get; init; }

    /// <summary>Where the row leads: the player. Null for a row that leads nowhere.</summary>
    public string? PlayHref { get; init; }

    /// <summary>The place to resume at ("12:30"); the row then says "Resume 12:30", else "Play" when there is a <see cref="PlayHref"/>.</summary>
    public string? ResumeAt { get; init; }

    /// <summary>"S1 · F7 · title": the separator stands only between two words that are there (a book has no number: "Band 1" or the title alone, never "Band 1 ·").</summary>
    public string FullName => label.Length > 0 && title.Length > 0 ? label + " \u00b7 " + title : label.Length > 0 ? label : title;

    /// <summary>The tile form (in an <see cref="EpisodeGrid"/>): the labelled keys "Seen" and "Up to here"; null for none.</summary>
    public EpisodeSeen? SeenPost { get; init; }

    /// <summary>The tile form on a touch screen: the page about this episode (what it is about, its actions), opened as a sheet over the page. The picture still plays, the words lead here; a computer does not draw the link, the tile has the words and the keys there.</summary>
    public string? SheetHref { get; init; }

    /// <summary>The tile form: the episode the person is at. The words of the page ("15 min left"), written in the accent in the place of <see cref="Facts"/>; the tile gets an accent outline.</summary>
    public string? HereText { get; init; }

    /// <summary>What the episode is about, in a few sentences: two lines in a tile, three in a row; a phone does not show it (it stands on the page of <see cref="SheetHref"/>).</summary>
    public string? Summary { get; init; }

    /// <summary>The air date as the page writes it ("12 Dec 2026"), after the facts; a phone does not show it.</summary>
    public string? Aired { get; init; }

    /// <summary>The id of the tile, so an address can lead to it (<c>#e12</c>); null for none.</summary>
    public string? Id { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        if (Progress is { } p && (p < 0 || p > 100)) throw new ArgumentOutOfRangeException(nameof(Progress), "A progress is a whole percent from 0 to 100.");
        var state = State switch { EpisodeState.Seen => Badge.Ok("media.episode.seen"), EpisodeState.Missing => Badge.Gone("media.episode.missing"), _ => Badge.Info("media.episode.new") };
        new ListRow(new MediaStill(Image, true, Ic.Film), new Text(FullName), Facts is null ? null : new Text(Facts), state)
        {
            Href = PlayHref,
            Extra = [.. Progress is { } v ? new IComponent[] { new Meter(v, 100) { Bare = true, LabelKey = "media.progress" } } : [], new PlayWords(PlayHref is not null, ResumeAt)],
        }.Write(ref h);
    }

    /// <summary>The tile form for a grid: the still (16:9; the cover, upright, when <paramref name="poster"/>), number and title (the one link when there is a <see cref="PlayHref"/>, stretched over the tile), the facts with the air date (<see cref="HereText"/> in the accent for the
    /// current one), what it is about, and the bar of a started one: over the whole width under the picture, or in the column of the words in a row (<paramref name="side"/>). A seen one is quiet: a dimmed picture with a small tick. The keys of <see cref="SeenPost"/> come last.</summary>
    internal void WriteTile(ref Html h, bool poster = false, bool side = false)
    {
        MediaStyles.Use(ref h); h.Use("c/Episodes.css");
        if (Progress is { } p && (p < 0 || p > 100)) throw new ArgumentOutOfRangeException(nameof(Progress), "A progress is a whole percent from 0 to 100.");
        var seen = State == EpisodeState.Seen;
        h.Open(Tag.Div); h.Class("episode-tile"u8); if (HereText is not null) h.Class("current"u8); if (seen) h.Class("seen"u8); if (State == EpisodeState.Missing) h.Class("missing"u8);
        if (Id is not null) h.Set(Attr.Id, Id);
        h.Open(Tag.Div); h.Class("episode-pic"u8);
        new MediaStill(Image, !poster, poster ? Ic.Book : Ic.Film).Write(ref h);
        if (seen) { h.Open(Tag.Span); h.Class("episode-tick"u8); h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, EpisodeSeen.TextKey(SeenPost?.Word ?? default)); Icon.WriteSmall(ref h, Ic.Check); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        if (!side) Bar(ref h);
        h.Open(Tag.Div); h.Class("episode-text"u8);
        h.Open(Tag.Strong);
        if (PlayHref is not null) { h.Open(Tag.A); h.Class("episode-link"u8); h.Set(Attr.Href, PlayHref); h.Text(FullName); h.Close(Tag.A); }
        else h.Text(FullName);
        h.Close(Tag.Strong);
        if (HereText is not null || Facts is not null || Aired is not null)
        {
            h.Open(Tag.Span); h.Class("episode-facts"u8);
            if (HereText is not null) { h.Open(Tag.B); h.Class("episode-here"u8); h.Text(HereText); h.Close(Tag.B); }
            else if (Facts is not null) { h.Open(Tag.Span); h.Text(Facts); h.Close(Tag.Span); }
            if (Aired is not null) { h.Open(Tag.Span); h.Class("episode-date"u8); h.Text(Aired); h.Close(Tag.Span); }
            h.Close(Tag.Span);
        }
        if (Summary is not null) { h.Open(Tag.P); h.Class("episode-about"u8); h.Text(Summary); h.Close(Tag.P); }
        if (side) Bar(ref h);
        if (SheetHref is not null)
        {
            h.Use("c/DialogHost.js");
            h.Open(Tag.A); h.Class("episode-more"u8); h.Set(Attr.Href, SheetHref); h.Flag(Attr.DataDialog); h.AttrT(Attr.AriaLabel, "media.episode.about", ("title", FullName)); Icon.WriteSmall(ref h, Ic.More); h.Close(Tag.A);
        }
        h.Close(Tag.Div);
        SeenPost?.Write(ref h, FullName, seen);
        h.Close(Tag.Div);
    }

    private void Bar(ref Html h)
    {
        if (Progress is not { } p) return;
        h.Open(Tag.Div); h.Class("episode-bar"u8); new Meter(p, 100) { Bare = true, LabelKey = "media.progress" }.Write(ref h); h.Close(Tag.Div);
    }
}

/// <summary>
/// A grid of <see cref="EpisodeCard"/> tiles. <see cref="EpisodeLayout.Tiles"/>: a large picture on top (four to six to a row on a computer, 2 on a phone), under it number and title, length and date, two lines of what it is about; <see cref="EpisodeLayout.List"/>: the picture (220 px) at the left,
/// 1 to a row at every width, with three lines of it. The tiles of one row are equally high. With <see cref="Poster"/> (volumes, books, albums) the tiles are upright covers, 3 to a row on a phone up to 8 wide.
/// The same cards as in a <see cref="RowList"/> (the list form stays for other pages); here each is the tile form with its keys, and the current one (<see cref="EpisodeCard.HereText"/>) has an accent outline.
/// </summary>
public sealed class EpisodeGrid(params EpisodeCard[] cards) : IComponent
{
    /// <summary>Where the picture stands: on top (the default) or at the left. The page offers the switch (its own words, a query value).</summary>
    public EpisodeLayout Layout { get; init; }

    /// <summary>The picture is the upright cover (2:3) instead of the still (16:9): volumes, books, albums.</summary>
    public bool Poster { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        h.Open(Tag.Div); h.Class("episode-wrap"u8);      // the columns follow the room the grid has (a container), not the window
        h.Open(Tag.Ul); h.Class("episode-grid"u8); h.Class(Poster ? "posters"u8 : Layout == EpisodeLayout.List ? "pic-side"u8 : "pic-top"u8);     // own words: the kit has .tiles and .list
        foreach (var c in cards) { h.Open(Tag.Li); c.WriteTile(ref h, Poster, !Poster && Layout == EpisodeLayout.List); h.Close(Tag.Li); }
        h.Close(Tag.Ul);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// The head of a long <see cref="EpisodeGrid"/>: the choice of the season (<see cref="Chips"/>) at the left and the switch of the view (a <see cref="Capsule"/>: tiles or list) at the right, in one row on a computer. It stays at the top of the window while the list scrolls under it.
/// </summary>
/// <param name="choice">The seasons, or the blocks of a very long one; null for none.</param>
/// <param name="view">The switch of the view; null for none (covers have one form).</param>
public sealed class EpisodeHead(Chips? choice, Capsule? view) : IComponent
{
    /// <summary>A second choice under the first (the hundreds of a long season); null for none.</summary>
    public Chips? Blocks { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h); h.Use("c/Episodes.css");
        if (choice is null && view is null && Blocks is null) return;
        h.Open(Tag.Div); h.Class("episode-head"u8);
        if (choice is not null || Blocks is not null) { h.Open(Tag.Div); h.Class("episode-choice"u8); choice?.Write(ref h); Blocks?.Write(ref h); h.Close(Tag.Div); }
        view?.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>"Play" or "Resume 12:30" with the play icon, in the quiet words of a media card's kind line (the classes of <see cref="MediaCard"/>); nothing when the row leads nowhere.</summary>
internal sealed class PlayWords(bool on, string? at) : IComponent
{
    public void Write(ref Html h)
    {
        if (!on) return;
        h.Open(Tag.Span); h.Class("media-meta"u8); h.Open(Tag.Span); h.Class("media-kind"u8);
        Icon.WriteSmall(ref h, "play");
        h.Open(Tag.Span); if (at is null) h.T("media.play"); else h.T("media.resume", ("at", at)); h.Close(Tag.Span);
        h.Close(Tag.Span); h.Close(Tag.Span);
    }
}

/// <summary>
/// The way back to what a person was in the middle of (a book, a series) as a line of a <see cref="RowList"/>: the kit's <see cref="ListRow"/> with the poster as its lead, the title, the unit ("Band 16", "S3 F1") as its second line,
/// the progress as the kit's <see cref="Meter"/>, the one link "Continue" under them (the row itself is no link, so the small menu beside it is a separate control) and the kit's <see cref="Menu"/> ("Mark as read", "Remove from the row").
/// </summary>
public sealed class ContinueReading(string title, string href) : IComponent
{
    public string? Image { get; init; }
    public string KindIcon { get; init; } = Ic.Book;

    /// <summary>Where the person is: "Band 16", "S3 F1".</summary>
    public string? Unit { get; init; }

    /// <summary>Whole percent 0 to 100; null for no bar.</summary>
    public int? Progress { get; init; }

    /// <summary>The lines of the small menu; null for none.</summary>
    public MenuItem[]? MenuItems { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        if (Progress is { } p && (p < 0 || p > 100)) throw new ArgumentOutOfRangeException(nameof(Progress), "A progress is a whole percent from 0 to 100.");
        var go = new LinkButton(href, "media.continue", true) { IconName = "play", Mini = true };
        IComponent[] end = MenuItems is { } items ? [new Menu("media.menu", items)] : [];
        new ListRow(new MediaStill(Image, false, KindIcon), new Text(title), Unit is null ? null : new Text(Unit), end)
        {
            Extra = [.. Progress is { } v ? new IComponent[] { new Meter(v, 100) { Bare = true, LabelKey = "media.progress" } } : [], go],
        }.Write(ref h);
    }
}
