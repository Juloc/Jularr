using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// The question before a thing with an id and a version is deleted (DIALOG-01): the id of the address, the thing read for the question, and on the post the version it was asked with.
/// A page names what is not there, reads, removes and writes its question.
/// </summary>
public abstract class DeletePage<T>(BaseSessionBridge bridge) : JularrPage(bridge) where T : class
{
    /// <summary>The thing the question is about; set before <c>Define</c> runs.</summary>
    protected T Item { get; private set; } = null!;

    protected abstract Error NotThere { get; }

    protected virtual Refusals Reading => new() { Missing = NotThere };

    protected virtual Refusals Removing => new();

    /// <summary>Reads the thing; null when this page does not delete it (then it is not there).</summary>
    protected abstract ValueTask<T?> Read(PageContext c, long id);

    protected abstract ValueTask<PageResult> Remove(PageContext c, long id, long version);

    public sealed override async ValueTask Load(PageContext c)
    {
        if (Id(c) is not { } id) { c.Fail(NotThere); return; }
        await Loading(c, async () =>
        {
            if (await Read(c, id) is { } item) Item = item;
            else c.Fail(NotThere);
        }, Reading);
    }

    public sealed override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (Id(c) is not { } id) return PageResult.Fail(NotThere);
        if (Version(form) is not { } version) return Unreadable();
        return await Posting(c, () => Remove(c, id, version), Removing);
    }

    /// <summary>"{name} löschen?" over the page, with the version in the form and the way back to the thing.</summary>
    protected void Ask(PageBody page, string title, IComponent question, string button, string address, string back, long version, string name, string questionTitle = "ask.delete_named") =>
        page.Title(title).AddDialog(new ConfirmDialog(questionTitle, [question], button, address, back, icon: Ic.Trash, problem: Form.Problem)
        {
            Fields = [new HiddenField("version", version.ToString(CultureInfo.InvariantCulture))],
            TitleValues = [("name", name)],
        });
}

/// <summary>
/// The form for a thing that is new (<c>…/new</c>) or has an id (<c>…/{id}</c>): the key of the address is read once, for the page and for its post.
/// </summary>
public abstract class EditPage<T>(BaseSessionBridge bridge) : JularrPage(bridge) where T : class
{
    protected bool IsNew { get; private set; }

    /// <summary>The id of the address; 0 for a new thing.</summary>
    protected long Key { get; private set; }

    /// <summary>The thing as it is stored; null for a new one.</summary>
    protected T? Item { get; set; }

    protected abstract Error NotThere { get; }

    protected virtual Refusals Reading => new() { Missing = NotThere };

    /// <summary>What else the address must say, before the account is entered. False when the page has refused.</summary>
    protected virtual bool Addressed(PageContext c) => true;

    /// <summary>Reads what the form needs, inside the account. A new thing has nothing to read unless a page says so.</summary>
    protected abstract ValueTask Read(PageContext c);

    protected abstract ValueTask<PageResult> Save(PageContext c, FormData form);

    public sealed override async ValueTask Load(PageContext c)
    {
        if (!TryKey(c)) { c.Fail(NotThere); return; }
        if (!Addressed(c)) return;
        await Loading(c, () => Read(c), Reading);
    }

    public sealed override ValueTask<PageResult> Post(PageContext c, FormData form) => TryKey(c) ? Save(c, form) : ValueTask.FromResult(PageResult.Fail(NotThere));

    private bool TryKey(PageContext c)
    {
        var key = c.Route("id");
        IsNew = key == "new";
        Key = IsNew ? 0 : Id(c) ?? 0;
        return IsNew || Key > 0;
    }
}
