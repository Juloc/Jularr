using Base.Ui;
using Microsoft.AspNetCore.Http;

namespace Jularr.Web.Pages;

/// <summary>
/// DRAFT, never released: lets the owner choose between looks of a part of a page while he clicks through the preview. A page names its parts and how many looks each has:
/// <c>var draft = DraftChoice.Read(c, ("hero", "Kopf", 3), ("tabs", "Reiter", 2)); page.Add(draft.Panel()); if (draft["hero"] == 'b') …</c>.
/// The choice stands in the address (<c>?d_hero=b</c>) and is kept in a cookie of this device, so it stays from page to page. Goes when he has chosen.
/// </summary>
public sealed class DraftChoice
{
    private readonly (string Key, string Name, int Count)[] _parts;
    private readonly Dictionary<string, char> _chosen = new(StringComparer.Ordinal);
    private readonly string _path, _query;

    private DraftChoice(PageContext c, (string Key, string Name, int Count)[] parts)
    {
        _parts = parts;
        _path = c.Request.Path;
        _query = string.Join('&', c.Request.Query.Where(q => !q.Key.StartsWith("d_", StringComparison.Ordinal)).Select(q => Uri.EscapeDataString(q.Key) + "=" + Uri.EscapeDataString(q.Value.ToString())));
        foreach (var (key, _, count) in parts)
        {
            var asked = Letter(c.Request.Query["d_" + key], count);
            if (asked is { } letter)
                c.Request.HttpContext.Response.Cookies.Append("draft_" + key, letter.ToString(), new CookieOptions { Path = "/", HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = c.Request.IsHttps, MaxAge = TimeSpan.FromDays(14) });
            _chosen[key] = asked ?? Letter(c.Request.Cookies["draft_" + key], count) ?? 'a';
        }
    }

    /// <summary>The look chosen for a part: 'a', 'b', 'c' …</summary>
    public char this[string key] => _chosen[key];

    /// <summary>Whether the page has more to choose than <paramref name="key"/>.</summary>
    public bool HasMoreThan(string key) => _parts.Any(part => part.Key != key);

    public static DraftChoice Read(PageContext c, params (string Key, string Name, int Count)[] parts) => new(c, parts);

    /// <summary>The panel with one row of chips per part, folded open (or closed, <paramref name="open"/> false: only its line stands there); at the very top of the page.</summary>
    public IComponent Panel(bool open = true) => new FoldCard("draft.title", [.. _parts.Select(part => (IComponent)new Chips("draft.title",
        [.. Enumerable.Range(0, part.Count).Select(i => (char)('a' + i)).Select(letter =>
            new Chip(_path + "?" + (_query.Length > 0 ? _query + "&" : "") + "d_" + part.Key + "=" + letter, null, _chosen[part.Key] == letter, part.Name + " " + char.ToUpperInvariant(letter)))]))]) { Open = open };

    private static char? Letter(string? value, int count) => value is { Length: 1 } && value[0] >= 'a' && value[0] < 'a' + count ? value[0] : null;
}
