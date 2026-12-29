using Base.Service;
using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>
/// What a right click on the empty ground of a page offers (<c>Assets/context.js</c>): load it anew, open it in a new tab, and what the page itself has: the other view of its list (<c>view</c>) and choosing several (<c>select</c>). The addresses come from the page's own keys.
/// </summary>
[Part(Route, Base.Service.Permissions.Session)]
public sealed class PageMenu : Part
{
    public const string Route = "/page-menu";

    private readonly List<MenuItem> _lines = [];

    public override ValueTask Load(PageContext c)
    {
        var here = RequestChecks.LocalOrNull(c.Query("back")) ?? "/";
        if (RequestChecks.LocalOrNull(c.Query("view")) is { } view)
            _lines.Add(view.Contains("view=liste", StringComparison.Ordinal) ? MenuItem.Link("page.menu.list", view, Ic.List) : MenuItem.Link("page.menu.tiles", view, Ic.Grid));
        if (RequestChecks.LocalOrNull(c.Query("select")) is { } select) _lines.Add(MenuItem.Link("page.menu.select", select, Ic.Check));
        if (_lines.Count > 0) _lines.Add(MenuItem.Separator());
        _lines.Add(MenuItem.Link("page.menu.reload", here, Ic.Refresh));
        _lines.Add(MenuItem.Link("title.menu.tab", here, "external") with { NewTab = true });
        return ValueTask.CompletedTask;
    }

    public override IComponent Define() => new Menu("media.more", [.. _lines]);
}
