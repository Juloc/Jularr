using Base.Ui;

namespace Jularr.Web.Pages.Preview;

/// <summary>Preview only, never pushed: the player and the reader live in the old host, so a play click shows where it would start.</summary>
[Page("/Player/{id}", Base.Service.Permissions.Session)]
public sealed class PlayerStub : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;
    public override void Define(PageBody page) { page.TitleOf("Player"); page.Add(new EmptyState("play", "preview.player", "preview.player_text", CalendarPage.Path, "calendar.title", Ic.Left)); }
}

[Page("/Read/{id}", Base.Service.Permissions.Session)]
public sealed class ReaderStub : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;
    public override void Define(PageBody page) { page.TitleOf("Reader"); page.Add(new EmptyState(Ic.Book, "preview.reader", "preview.player_text", CalendarPage.Path, "calendar.title", Ic.Left)); }
}
