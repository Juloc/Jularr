namespace Base.Ui;

/// <summary>
/// The one way a media part writes a picture: the ground first (the picture's own colour when the app knows it, else the calm surface of the stylesheet), the picture over it, and <c>&lt;b-picture&gt;</c> (<c>MediaPicture.js</c>),
/// which lets a picture that is still loading fade in. So a cover is never white, and a picture that is there already does not fade. The colour is an attribute of a small drawing, not a style (SEC-02).
/// </summary>
internal static class MediaPicture
{
    private static readonly Attr Loading = Attr.Of("loading"), Decoding = Attr.Of("decoding");

    /// <param name="lazy">Loaded when it comes near the window (a card); false for the picture of a banner, which is seen at once.</param>
    public static void Write(ref Html h, string src, string? color, bool lazy = true)
    {
        Ground(ref h, color);
        h.Use("c/MediaPicture.js");
        h.Open(Tag.Img); h.Set(Attr.Src, src); h.Set(Attr.Alt, ""); if (lazy) h.Set(Loading, "lazy"); h.Set(Decoding, "async"); h.Close(Tag.Img);
        h.Open(Tag.BPicture); h.Close(Tag.BPicture);
    }

    private static void Ground(ref Html h, string? color)
    {
        if (color is null) return;
        if (color.Length != 7 || color[0] != '#' || !color.AsSpan(1).ContainsOnlyHex()) throw new ArgumentException("A picture's colour is written #rrggbb.", nameof(color));
        h.Raw(System.Text.Encoding.ASCII.GetBytes("<svg class=\"media-ground\" viewBox=\"0 0 1 1\" preserveAspectRatio=\"none\" aria-hidden=\"true\" focusable=\"false\"><rect width=\"1\" height=\"1\" fill=\"" + color + "\"/></svg>"));
    }

    private static bool ContainsOnlyHex(this ReadOnlySpan<char> text)
    {
        foreach (var c in text) if (!char.IsAsciiHexDigit(c)) return false;
        return true;
    }
}
