using Base.Ui;
using Jularr.Web.Components;

namespace Jularr.Web.Pages;

/// <summary>
/// The big player, at an address of its own: over the whole window, without the menu. It reads nothing on the server: the program of the bar (which plays on when the page changes by script, base's way for a bar of sound) fills it with the
/// person's queue, also after a reload or in a second tab.
/// </summary>
[Page(Path, Base.Service.Permissions.Session), Budget(Calls = 0, Trips = 4)]
public sealed class ListenPage : Page
{
    public const string Path = "/listen";

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override void Define(PageBody page) => page.Title("listen.title").WithoutHead().Add(new ListenPlayer.Stage());
}
