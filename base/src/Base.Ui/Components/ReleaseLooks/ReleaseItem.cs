namespace Base.Ui;

/// <summary>
/// One release of a calendar with everything the looks of the calendar show of it (<see cref="ReleasePlate"/>, <see cref="ReleaseTile"/>, <see cref="ReleaseWindow"/>): the title and the address of its details, the pictures, the medium in words, as an icon and as its one colour, what comes out
/// ("S1 · E5"), when, whether it is there, and the keys. The words are words of the data, written escaped.
/// </summary>
public sealed record ReleaseItem(string Title, string Href)
{
    /// <summary>The name of the release on the page (a-z, 0-9, dash; at most 36 characters), the same on every load: its window and the part a request swaps are named after it.</summary>
    public required string Id { get; init; }

    /// <summary>The cover; null for the quiet ground with the icon of the medium.</summary>
    public string? Cover { get; init; }
    public MediaSource[] CoverSources { get; init; } = [];

    /// <summary>A wide picture of the title; null: a tile takes the cover, out of focus, as its ground and shows the cover itself beside the words.</summary>
    public string? Backdrop { get; init; }
    public MediaSource[] BackdropSources { get; init; } = [];

    /// <summary>The medium ("Anime"), its icon and its colour, a category colour 0 to 9 that is the same everywhere; null: no colour, the icon alone.</summary>
    public required string Kind { get; init; }
    public string KindIcon { get; init; } = Ic.Video;
    public int? Cat { get; init; }

    /// <summary>When the pictures of a tile are loaded; a tile that is seen when the page opens is <see cref="MediaLoad.Eager"/>.</summary>
    public MediaLoad Load { get; init; } = MediaLoad.Lazy;

    /// <summary>What comes out ("S1 · E5"); null for a title that comes out as a whole.</summary>
    public string? Unit { get; init; }

    /// <summary>The time ("17:30") when a source names one; null else, a time is never invented.</summary>
    public string? Time { get; init; }

    /// <summary>The day in words ("Wednesday, 23 December") for the window, which stands away from its column.</summary>
    public string? DayWords { get; init; }

    public MediaAvailability Availability { get; init; }
    public LanguageFlag[] Languages { get; init; } = [];

    /// <summary>The main key: play or read (a link) or request (a post); null for none.</summary>
    public LinkButton? Primary { get; init; }
    public PostButton? PrimaryPost { get; init; }
    public MediaHeart? Heart { get; init; }

    /// <summary>The main key and the heart, each its own form: the same two on a tile and in a window. Without a main key a tile has the details there.</summary>
    internal void WriteKeys(ref Html h, IComponent? last = null)
    {
        h.Open(Tag.Div); h.Class("rl-keys"u8);
        if (Primary is not null) Primary.Write(ref h); else if (PrimaryPost is not null) PrimaryPost.Write(ref h); else if (last is null) new LinkButton(Href, "release.details", ButtonKind.Neutral).Write(ref h);
        if (Heart is { } heart) MediaCard.WriteHeartForm(ref h, heart, Title);
        last?.Write(ref h);
        h.Close(Tag.Div);
    }

    // the medium as a small raised tile in its colour, with the word for a screen reader and as a tooltip
    internal void WriteKind(ref Html h)
    {
        h.Open(Tag.Span); h.Class("rl-kind"u8); if (Cat is { } cat) h.Class(PartWords.Category(cat)); else h.Class("plain"u8); h.Set(Attr.Title, Kind);
        Icon.Write(ref h, KindIcon); h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(Kind); h.Close(Tag.Span);
        h.Close(Tag.Span);
    }

    internal void WriteCover(ref Html h, string room)
    {
        h.Open(Tag.Span); h.Class("media-pic"u8);
        if (Cover is not null) MediaPicture.Write(ref h, Cover, Load, CoverSources, room); else Icon.Write(ref h, KindIcon, "l");
        h.Close(Tag.Span);
    }

    /// <summary>The box a form of the release posts from: the post goes in the background and this box alone is swapped (<see cref="Swap"/>), so a long view keeps its place.</summary>
    internal void BeginSwap(ref Html h, string cls) { h.Open(Tag.Div); h.Class(cls); h.Set(Swap.PartAttr, Id); Swap.Open(ref h, [Id]); }
    internal static void EndSwap(ref Html h) { h.Close(Tag.BSwap); h.Close(Tag.Div); }
}

/// <summary>The head of a day the weeks of releases show: the weekday over a large number, today filled in the accent.</summary>
internal static class ReleaseHead
{
    public static readonly string[] WeekdayKeys = ["", "fmt.weekday.1", "fmt.weekday.2", "fmt.weekday.3", "fmt.weekday.4", "fmt.weekday.5", "fmt.weekday.6", "fmt.weekday.7"];
    public static int Weekday(DateOnly day) => ((int)day.DayOfWeek + 6) % 7 + 1;

    public static void Write(ref Html h, DateOnly day, bool today)
    {
        h.Open(Tag.H2); h.Class("gd"u8); if (today) { h.Class("today"u8); h.Set(Attr.AriaCurrent, "date"); }
        h.Open(Tag.Span); h.Class("gd-w"u8); h.T(WeekdayKeys[Weekday(day)]); h.Close(Tag.Span);
        h.Open(Tag.B); h.Class("gd-n"u8); h.Number(day.Day); h.Close(Tag.B);
        h.Close(Tag.H2);
    }
}
