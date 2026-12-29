using System.Collections.Concurrent;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Base.Ui;
using Attr = Base.Ui.Attr;

namespace Jularr.Web.Pages;

/// <summary>
/// The markup of a chapter, which the reading service has cleaned, written element by element: only the elements a text consists of (<see cref="Tag.OfText"/>) with the few attributes below, every text and every address checked again on the way (SEC-02).
/// </summary>
internal static class BookText
{
    private static readonly HashSet<string> Kept = new(["id", "lang", "dir", "title", "alt", "colspan", "rowspan", "scope", "start", "value", "datetime", "href", "src", "loading", "rel"], StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Attr> Attributes = new(StringComparer.Ordinal);

    public static void Write(ref Html h, string markup)
    {
        var document = new HtmlParser().ParseDocument("");
        foreach (var node in new HtmlParser().ParseFragment(markup, document.Body!)) Node(ref h, node);
    }

    private static void Node(ref Html h, INode node)
    {
        if (node is IText text) { h.Text(text.Data); return; }
        if (node is not IElement element) return;
        var tag = Tag.OfText(element.LocalName);
        if (tag is not null)
        {
            h.Open(tag);
            foreach (var attribute in element.Attributes) Attribute(ref h, attribute.Name, attribute.Value);
        }

        foreach (var child in element.ChildNodes) Node(ref h, child);
        if (tag is not null) h.Close(tag);
    }

    private static void Attribute(ref Html h, string name, string value)
    {
        var data = name.StartsWith("data-", StringComparison.Ordinal);
        if (!data && !Kept.Contains(name) || name.Any(c => c is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'))) return;
        var isUrl = name is "href" or "src";
        if (isUrl && !Html.IsSafeUrl(value)) return;
        h.Set(Attributes.GetOrAdd(name, static n => n is "href" or "src" ? Attr.UrlOf(n) : Attr.Of(n)), value);
    }
}
