using Base.Core;
using Base.Ui;

namespace Jularr.Web.Pages.Preview;

/// <summary>
/// Preview (throwaway) of the person's AniList settings on base parts, every state from <c>?state=</c>: new (three steps and the code), ok (who, when last,
/// how many titles, the switch for sending), expired (the steps again to reconnect), down (AniList not reachable), notsetup. Made-up data; posting only moves the state on.
/// </summary>
[Page(Path, Base.Service.Permissions.Session, MaxBody = 8192)]
public sealed class AniListSettingsPreview : Page
{
    public const string Path = "/settings/anilist";
    private string _state = "ok";

    public override ValueTask Load(PageContext c)
    {
        _state = c.Query("state") is "new" or "ok" or "expired" or "down" or "notsetup" or "off" ? c.Query("state")! : "ok";
        return ValueTask.CompletedTask;
    }

    public override ValueTask<PageResult> Post(PageContext c, FormData form) => ValueTask.FromResult(form.Get("do") switch
    {
        "connect" => PageResult.Redirect(Path + "?state=ok", "preview.al.hint_connected"),
        "sync" => PageResult.Redirect(Path + "?state=ok", "preview.al.hint_synced"),
        _ => PageResult.Redirect(Path + (form.Get("push") == "1" ? "?state=ok" : "?state=off"), "preview.al.hint_saved"),
    });

    public override void Define(PageBody page)
    {
        page.Title("preview.anilist").Back("/settings").Layout("narrow stack");
        if (_state == "notsetup") { page.Add(new EmptyState(Ic.Link, "preview.al.not_set_up", "preview.al.not_set_up_text")); return; }

        if (_state is "new" or "expired")
        {
            // the way out to AniList is the page's action (the pill on a wide screen, the bar on a phone), never a loose button in the content
            page.Action(new LinkButton("https://anilist.co/", "preview.al.open", ButtonKind.Primary) { IconName = Ic.External, NewTab = true });
            var steps = new List<IComponent>();
            if (_state == "expired") steps.Add(new El(Tag.Div, Badge.OfText("Anmeldung abgelaufen", BadgeKind.Gone), new Muted(new Text("Verbinde neu; deine Einstellungen und dein Fortschritt bleiben.")) { Inline = true }).Class("cluster"));
            else steps.Add(new El(Tag.P, new Text("Verbinde dein AniList-Konto. Jularr übernimmt dann, was du dort gesehen oder gelesen hast, und schickt deinen Fortschritt hin.")));
            steps.Add(new TextSteps(
                new Text("Tippe auf „AniList öffnen“ und melde dich dort an."),
                new Text("AniList zeigt dir danach einen langen Code. Kopiere ihn."),
                new Text("Füge den Code hier ein und tippe auf Verbinden.")));
            steps.Add(new Form(Path,
                new HiddenField("do", "connect"),
                new FormControl("code", "preview.al.code", Form, ControlKind.Password, 4096).Required().Hints("off").NoEcho(),
                new FormSwitch("push", "preview.al.push", Form, true, "preview.al.push_hint"),
                new ActionBar(null, null, new Button(_state == "expired" ? "preview.al.reconnect" : "preview.al.connect", ButtonKind.Primary) { IconName = Ic.Link })));
            page.Add(new Card(null, [.. steps]));
            page.Add(Rules());
            return;
        }

        var items = new List<IComponent>
        {
            new El(Tag.Div, new Avatar("Juloc"), new El(Tag.Div, new El(Tag.Strong, new Text("Verbunden als Juloc")), new Muted(new Text("seit 12. Dezember 2026")))).Class("cluster"),
        };
        if (_state == "down") items.Add(new El(Tag.Div, Badge.OfText("Nicht erreichbar", BadgeKind.Gone), new Muted(new Text("Beim letzten Abgleich war AniList nicht erreichbar. Jularr versucht es alle 5 Minuten von selbst wieder.")) { Inline = true }).Class("cluster"));
        items.Add(new RowList(
            new ListRow(null, new Text("Letzter Abgleich"), new Muted(new Text("von selbst alle 5 Minuten")) { Inline = true }, new Text(_state == "down" ? "vor 2 Std." : "vor 3 Min.")),
            new ListRow(null, new Text("Auf deiner AniList"), null, new Text("84 Titel")),
            new ListRow(null, new Text("Davon in Jularr"), null, new Text("23 Titel"))));
        items.Add(new Form(Path,
            new HiddenField("do", "push"),
            new FormSwitch("push", "preview.al.push", Form, _state != "off", "preview.al.push_hint"),
            new ActionBar(null, null, new Button("common.save", ButtonKind.Primary))));
        page.Add(new Card(null, [.. items]));
        // the page's actions: sync now (a button a person presses is never held back by the 5-minute rhythm), then disconnect, which asks first
        page.Action(new PostButton(Path, "preview.al.sync_now") { Kind = ButtonKind.Neutral, IconName = Ic.Refresh, Fields = [("do", "sync")], Mini = false });
        page.Action(new LinkButton(Path + "?state=new", "preview.al.disconnect", ButtonKind.QuietDanger) { IconName = Ic.X });
        page.Add(Rules());
    }

    /// <summary>How the two sides meet, in four plain lines (the rules of the backend's AniListSyncRules).</summary>
    private static IComponent Rules() => new Card("preview.al.how", new TextSteps(
        new Text("Was du auf AniList gesehen oder gelesen hast, markiert Jularr hier als gesehen. Jularr nimmt dabei nie etwas zurück."),
        new Text("Was du in Jularr fertig schaust, geht an AniList, auch die letzte Folge. Dann steht der Titel dort auf „Abgeschlossen“."),
        new Text("Titel, die nicht auf deiner AniList stehen, setzt Jularr nur dazu, wenn du es auf der Titelseite sagst."),
        new Text("Deine Bewertungen auf AniList ändert Jularr nicht.")));
}
