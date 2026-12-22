namespace Base.Ui;

/// <summary>
/// The head of a page about one thing that has a picture: an album, an audiobook, a film. The picture itself, blurred and dimmed, is the ground (<see cref="CoverBackdrop"/>); on it stand the way back, the picture,
/// the name, a second line, short tags, on a wide screen a few lines of text, and the actions. On a phone the actions stand under the picture's ground on the page; from 900 px they stand on it, beside the picture.
/// Write the page <c>WithoutHead()</c>: this head carries the only heading of the page.
/// </summary>
/// <param name="picture">The address of the picture (this server's own), or null: the ground is then a plain dark field.</param>
/// <param name="title">The name, as plain text.</param>
public sealed class CoverHead(string? picture, string title) : IComponent
{
    /// <summary>Where "Back" leads; null: no way back is written.</summary>
    public string? BackHref { get; init; }

    /// <summary>The second line (authors, readers), plain text.</summary>
    public string? Sub { get; init; }

    /// <summary>More of the second line that only a wide screen has room for (a phone shows <see cref="Sub"/> alone), plain text with its own separator.</summary>
    public string? SubWide { get; init; }

    /// <summary>Short words about the thing (kind, year, language, length), plain text.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>Those of <see cref="Tags"/> that only a wide screen shows (a phone keeps its one line of tags short).</summary>
    public IReadOnlyList<string> WideTags { get; init; } = [];

    /// <summary>A few lines of text, shown from 900 px only (a phone shows it in a section of its own).</summary>
    public string? Text { get; init; }

    /// <summary>The actions; the first one is the main one and takes the free room on a phone.</summary>
    public IReadOnlyList<IComponent> Actions { get; init; } = [];

    public void Write(ref Html h)
    {
        h.Use("c/CoverHead.css");
        h.Open(Tag.Div); h.Class("cover-head"u8);
        CoverBackdrop.Write(ref h, picture);
        if (BackHref is { } back) { h.Open(Tag.Div); h.Class("cover-head-back"u8); new BackLink(back).Write(ref h); h.Close(Tag.Div); }
        h.Open(Tag.Div); h.Class("cover-head-picture"u8);
        if (picture is not null) { h.Open(Tag.Img); h.Set(Attr.Src, picture); h.Set(Attr.Alt, ""); h.Close(Tag.Img); }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("cover-head-names"u8);
        h.Open(Tag.H1); h.Class("cover-head-title"u8); h.Text(title); h.Close(Tag.H1);
        if (Sub is { Length: > 0 } || SubWide is { Length: > 0 })
        {
            h.Open(Tag.P); h.Class("cover-head-sub"u8); h.Text(Sub ?? "");
            if (SubWide is { Length: > 0 }) { h.Open(Tag.Span); h.Class("cover-head-wide"u8); h.Text(SubWide); h.Close(Tag.Span); }
            h.Close(Tag.P);
        }
        h.Close(Tag.Div);
        if (Tags.Count > 0)
        {
            h.Open(Tag.Ul); h.Class("cover-head-tags"u8);
            foreach (var tag in Tags) { h.Open(Tag.Li); if (WideTags.Contains(tag)) h.Class("cover-head-wide"u8); h.Text(tag); h.Close(Tag.Li); }
            h.Close(Tag.Ul);
        }
        if (Text is { Length: > 0 }) { h.Open(Tag.P); h.Class("cover-head-text"u8); h.Text(Text); h.Close(Tag.P); }
        if (Actions.Count > 0)
        {
            h.Open(Tag.Div); h.Class("cover-head-actions"u8);
            foreach (var action in Actions) action.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }
}

/// <summary>A picture blown up, blurred and dimmed as the ground of what stands on it (a head, a full-screen player). It fills the nearest placed ancestor; the text on it uses <c>--picture-ink</c>.</summary>
public sealed class CoverBackdrop(string? picture, string? id = null) : IComponent
{
    public void Write(ref Html h) => Write(ref h, picture, id);

    internal static void Write(ref Html h, string? picture, string? id = null)
    {
        h.Use("c/CoverHead.css");
        h.Open(Tag.Div); h.Class("cover-backdrop"u8); h.Set(Attr.AriaHidden, "true"); if (id is not null) h.Set(Attr.Id, id);
        h.Open(Tag.Img); if (picture is not null) h.Set(Attr.Src, picture); else h.Flag(Attr.Hidden); h.Set(Attr.Alt, ""); h.Close(Tag.Img);
        h.Close(Tag.Div);
    }
}
