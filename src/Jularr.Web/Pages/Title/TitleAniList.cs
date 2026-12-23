using System.Globalization;
using System.Text.Json;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web;
using Base.Web.Settings;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.AniList.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Media.V1;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Pages;

/// <summary>An entry of the person's AniList list as they edit it: status, how far, score (0 to 10, 0 none), begun and finished (ISO days), how often again, a note.</summary>
internal sealed record AniListEntry(string Status, int Progress, int Score, string Started = "", string Finished = "", int Repeats = 0, string Notes = "")
{
    public static readonly string[] States = ["CURRENT", "PLANNING", "COMPLETED", "PAUSED", "DROPPED", "REPEATING"];

    /// <summary>What of this differs from the other entry, by the text key of its name.</summary>
    public IEnumerable<string> Differs(AniListEntry other)
    {
        if (Status != other.Status) yield return "title.anilist.f.status";
        if (Progress != other.Progress) yield return "title.anilist.f.progress";
        if (Score != other.Score) yield return "title.anilist.f.score";
        if (Started != other.Started) yield return "title.anilist.f.started";
        if (Finished != other.Finished) yield return "title.anilist.f.finished";
        if (Repeats != other.Repeats) yield return "title.anilist.f.repeats";
        if (Notes != other.Notes) yield return "title.anilist.f.notes";
    }
}

/// <summary>
/// Where the person stands with a title on AniList: what they say here (<see cref="Here"/>), what AniList has (<see cref="There"/>) and when both met last. DRAFT: the backend knows an entry's status, progress and score but writes only the progress; what the person changes on this page is kept with
/// their settings and "sent" there too, so every key of the preview works. The release takes it from the AniList services.
/// </summary>
internal sealed record TitleAniListState(WorkAniListV1 Entry, AniListEntry Here, AniListEntry There, DateTimeOffset? MetAt, bool Changed)
{
    private sealed record Kept(AniListEntry Here, AniListEntry There, DateTimeOffset? MetAt);

    private static string Key(long work) => "draft.anilist." + work.ToString(CultureInfo.InvariantCulture);
    private static string WasKey(long work) => Key(work) + ".was";

    public static async Task<TitleAniListState> ReadAsync(PageContext c, long work, WorkAniListV1 entry)
    {
        var all = await c.Request.HttpContext.RequestServices.GetRequiredService<SettingsStore>().GetAllAsync(c.Caller!.UserId, c.Ct);
        var there = new AniListEntry(entry.Status ?? "PLANNING", entry.Progress, (int)Math.Round(entry.Score / 10m, MidpointRounding.AwayFromZero));
        var here = there with { Progress = Math.Max(entry.Progress, entry.LocalProgress) };
        if (all.TryGetValue(Key(work), out var text) && Read(text) is { } kept) return new(entry, kept.Here, kept.There, kept.MetAt, true);
        return new(entry, here, there, entry.SyncedAt is { } at ? new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)) : null, false);
    }

    private static Kept? Read(string text) { try { return JsonSerializer.Deserialize<Kept>(text); } catch (JsonException) { return null; } }

    public async Task SaveAsync(PageContext c, long work, AniListEntry here, bool send)
    {
        var settings = c.Request.HttpContext.RequestServices.GetRequiredService<SettingsStore>();
        await settings.SetAsync(c.Caller!.UserId, WasKey(work), JsonSerializer.Serialize(new Kept(Here, There, MetAt)), c.Ct);
        await settings.SetAsync(c.Caller!.UserId, Key(work), JsonSerializer.Serialize(send ? new Kept(here, here, DateTimeOffset.UtcNow) : new Kept(here, There, MetAt)), c.Ct);
    }

    public static async Task UndoAsync(PageContext c, long work)
    {
        var settings = c.Request.HttpContext.RequestServices.GetRequiredService<SettingsStore>();
        if ((await settings.GetAllAsync(c.Caller!.UserId, c.Ct)).TryGetValue(WasKey(work), out var was)) await settings.SetAsync(c.Caller!.UserId, Key(work), was, c.Ct);
    }
}

/// <summary>The AniList tab, two looks to choose from (DRAFT, <c>d_ani</c>): A one form for the entry with one key to save, the sync beside it; B three plates (status, progress, score) where every press counts at once, and under them the two places beside each other. Not connected: one invitation.</summary>
internal static class TitleAniList
{
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;
    private static readonly string[] Parts = [TitleUnits.ListPart, TitleUnits.HeadPart];

    public static IComponent[] Show(TitleBody t)
    {
        var open = TitleHead.AniListHref(t.Work);
        if (t.AniListState is not { } state || !state.Entry.IsConnected || t.Draft["konto"] == 'b')
            return [new InviteCard(Ic.Link, "title.anilist.invite", "title.anilist.invite_text", new IComponent?[] { new LinkButton(AniListSettingsPage.Path, "title.anilist.connect", true) { IconName = Ic.Link }, open is null ? null : new LinkButton(open, "title.anilist.open", ButtonKind.Neutral) { IconName = "external", NewTab = true } }.OfType<IComponent>().ToArray())];
        if (!state.Entry.IsOnList && !state.Changed)
            return [new InviteCard(Ic.Plus, "title.anilist.not_listed", "title.anilist.not_listed_text", new Form(TitleAniListPage.Door(t.Work.Id), new HiddenField("back", t.Href()), new HiddenField("status", "PLANNING"), Button.Primary("title.anilist.add", Ic.Plus)) { Layout = "", SwapParts = Parts })];
        return t.Draft["ani"] == 'b' ? Plates(t, state) : OneForm(t, state);
    }

    private static string StatusWord(TitleBody t, string status) => MediaCards.Plain(t.Texts, "title.anilist.status." + status.ToLowerInvariant() + (t.Work.MediaTypeId == MediaType.Book && status == "CURRENT" ? "_read" : ""));

    private static string UnitWord(TitleBody t, TitleAniListState s) => MediaCards.Plain(t.Texts, s.Entry.IsVolume ? "title.tab.volumes" : t.Work.MediaTypeId == MediaType.Book ? "title.tab.chapters" : "title.tab.episodes");

    // the one sentence a person wants: do both agree, and what goes over next
    private static SyncLine Agree(TitleBody t, TitleAniListState s, bool withOpen)
    {
        var differs = s.Here.Differs(s.There).ToArray();
        var when = new Compose((ref Html h) => { if (s.MetAt is { } at) { h.T("title.anilist.met"); h.Text(" "); h.Ago(at); } else h.T("title.anilist.met_never"); });
        var keys = new List<IComponent>(2);
        if (differs.Length > 0) keys.Add(new Form(TitleAniListPage.Door(t.Work.Id), new HiddenField("back", t.Href()), new HiddenField("send", "1"), Button.Primary("title.anilist.send_now", Ic.Send)) { Layout = "", SwapParts = Parts });
        if (withOpen && TitleHead.AniListHref(t.Work) is { } href) keys.Add(new LinkButton(href, "title.anilist.open", ButtonKind.Neutral) { IconName = "external", NewTab = true });
        if (differs.Length == 0) return new SyncLine(SyncMood.InStep, new T("title.anilist.in_step"), when, [.. keys]);
        var next = new Compose((ref Html h) => { h.T("title.anilist.next"); h.Text(" "); for (var i = 0; i < differs.Length; i++) { if (i > 0) h.Text(", "); h.T(differs[i]); } h.Text(" \u00b7 "); when.Write(ref h); });
        return new SyncLine(SyncMood.OnItsWay, new Say(differs.Length == 1 ? "title.anilist.one_change" : "title.anilist.changes", ("n", differs.Length.ToString(Plain))), next, [.. keys]);
    }

    private static SyncTable Compare(TitleBody t, TitleAniListState s, bool all)
    {
        string Score(int score) => score == 0 ? "\u2013" : score.ToString(Plain) + " / 10";
        string Date(string day) => DateOnly.TryParseExact(day, "yyyy-MM-dd", Plain, DateTimeStyles.None, out var date) ? t.Day(date) : "\u2013";
        string Progress(int progress) => s.Entry.Total is { } total ? MediaCards.Fill(t.Texts, "title.anilist.of", progress, total) : progress.ToString(Plain);
        var rows = new List<SyncRow>
        {
            new("title.anilist.f.status", StatusWord(t, s.Here.Status), StatusWord(t, s.There.Status), s.Here.Status == s.There.Status),
            new("title.anilist.f.progress", Progress(s.Here.Progress), Progress(s.There.Progress), s.Here.Progress == s.There.Progress),
            new("title.anilist.f.score", Score(s.Here.Score), Score(s.There.Score), s.Here.Score == s.There.Score),
        };
        if (all)
        {
            rows.Add(new("title.anilist.f.started", Date(s.Here.Started), Date(s.There.Started), s.Here.Started == s.There.Started));
            rows.Add(new("title.anilist.f.finished", Date(s.Here.Finished), Date(s.There.Finished), s.Here.Finished == s.There.Finished));
            rows.Add(new("title.anilist.f.repeats", s.Here.Repeats.ToString(Plain), s.There.Repeats.ToString(Plain), s.Here.Repeats == s.There.Repeats));
        }
        return new SyncTable("Jularr", "AniList", [.. rows]);
    }

    // A: the entry as one form with one key; beside it whether both agree
    private static IComponent[] OneForm(TitleBody t, TitleAniListState s)
    {
        var state = FormState.Empty; var most = s.Entry.Total ?? 9999;
        var form = new Form(TitleAniListPage.Door(t.Work.Id), new HiddenField("back", t.Href()),
            new FormPick("status", "title.anilist.f.status", state, [.. AniListEntry.States.Select(x => (x, StatusWord(t, x)))], s.Here.Status),
            new El(Tag.Div, new FormStepper("progress", "title.anilist.f.progress", state, 0, most, s.Here.Progress) { After = s.Entry.Total is { } total ? MediaCards.Fill(t.Texts, "title.anilist.total", total, UnitWord(t, s)) : UnitWord(t, s) }, new FormStepper("repeats", "title.anilist.f.repeats", state, 0, 99, s.Here.Repeats) { After = MediaCards.Plain(t.Texts, "title.anilist.times") }).Class("panel-keys fields"),
            new FormSlider("score", "title.anilist.f.score", state, 0, 10, s.Here.Score),
            new FieldPair(new FormControl("started", "title.anilist.f.started", state, ControlKind.Date, start: s.Here.Started), new FormControl("finished", "title.anilist.f.finished", state, ControlKind.Date, start: s.Here.Finished)),
            new FormControl("notes", "title.anilist.f.notes", state, ControlKind.Multiline, 500, s.Here.Notes),
            new El(Tag.Div, Button.Primary("title.anilist.save", Ic.Check)).Class("panel-keys")) { SwapParts = Parts };
        return [new PanelCols([new PanelPart("title.anilist.own", new PanelCard(form))], [new PanelPart("title.anilist.sync", Agree(t, s, true), new PanelCard(Compare(t, s, false)))]) { Even = true }];
    }

    // B: three plates where a press counts at once; under them the two places beside each other
    private static IComponent[] Plates(TitleBody t, TitleAniListState s)
    {
        IComponent Post(params IComponent[] keys) => new Form(TitleAniListPage.Door(t.Work.Id), [new HiddenField("back", t.Href()), .. keys]) { SwapParts = Parts };
        var step = new OwnValue(s.Here.Progress.ToString(Plain), s.Entry.Total is { } total ? MediaCards.Fill(t.Texts, "title.anilist.total", total, UnitWord(t, s)) : UnitWord(t, s), s.Entry.Total is { } of ? (s.Here.Progress, of) : null);
        var keys = new List<IComponent>(2);
        if (s.Entry.Total is not { } last || s.Here.Progress < last) keys.Add(new Button("title.anilist.one_more", ButtonKind.Primary) { Name = "progress", Value = (s.Here.Progress + 1).ToString(Plain), IconName = Ic.Plus });
        if (s.Here.Progress > 0) keys.Add(new Button("title.anilist.one_less", ButtonKind.Neutral) { Name = "progress", Value = (s.Here.Progress - 1).ToString(Plain), IconName = Ic.Minus });
        var score = new OwnValue(s.Here.Score == 0 ? "\u2013" : s.Here.Score.ToString(Plain), MediaCards.Plain(t.Texts, s.Here.Score == 0 ? "title.anilist.no_score" : "title.anilist.of_ten"));
        var tiles = new OwnTiles(
            new OwnTile(Ic.Flag, "title.anilist.f.status", new OwnValue(StatusWord(t, s.Here.Status)), Post(new PressRow("status", "title.anilist.f.status", s.Here.Status, [.. AniListEntry.States.Select(x => (x, StatusWord(t, x)))]))),
            new OwnTile(Ic.Check, "title.anilist.f.progress", step, Post(new El(Tag.Div, [.. keys]).Class("panel-keys"))),
            new OwnTile(Ic.Star, "title.anilist.f.score", score, Post(new PressRow("score", "title.anilist.f.score", s.Here.Score.ToString(Plain), [.. Enumerable.Range(1, 10).Select(x => (x.ToString(Plain), x.ToString(Plain)))]) { Narrow = true })));
        var state = FormState.Empty;
        var more = Post(new FieldPair(new FormControl("started", "title.anilist.f.started", state, ControlKind.Date, start: s.Here.Started), new FormControl("finished", "title.anilist.f.finished", state, ControlKind.Date, start: s.Here.Finished)),
            new FormStepper("repeats", "title.anilist.f.repeats", state, 0, 99, s.Here.Repeats) { After = MediaCards.Plain(t.Texts, "title.anilist.times") },
            new FormControl("notes", "title.anilist.f.notes", state, ControlKind.Multiline, 500, s.Here.Notes), new El(Tag.Div, Button.Neutral("title.anilist.save", Ic.Check)).Class("panel-keys"));
        return [Agree(t, s, true), tiles, new PanelCols([new PanelPart("title.anilist.compare", new PanelCard(Compare(t, s, true)))], [new PanelPart("title.anilist.more", new PanelCard(more))]) { Even = true }];
    }
}

/// <summary>DRAFT: the one post door of a title's AniList entry: the fields that are sent change, the others stay; <c>send</c> makes both places the same; the hint takes the last change back.</summary>
[Page(Start + "{id}" + End, Base.Service.Permissions.Session, MaxBody = 4096, PostOnly = true), Budget(Calls = 3, Trips = 12)]
public sealed class TitleAniListPage(BaseSessionBridge bridge, Jularr.Backend.Service.User.AniList.V1.ReadWorkAniListV1 read) : Page
{
    private const string Start = TitlePage.Path, End = "/anilist";
    private const int MaxBack = 200;

    public static string Door(long work) => Start + work.ToString(CultureInfo.InvariantCulture) + End;

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<Base.Ui.PageResult> Post(PageContext c, FormData form)
    {
        if (!TitlePage.TryId(c.Route("id"), out var id)) return Base.Ui.PageResult.Fail(Error.NotFound("title_not_found", "No such title."));
        var back = RequestChecks.LocalOrNull(form.Get("back") is { Length: > 0 } sent ? sent : c.Query("back")) is { Length: <= MaxBack } local ? local : TitlePage.AddressOf(id) + "?tab=" + TitleBody.AniList;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return Base.Ui.PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            if (c.Query("undo") == "1") { await TitleAniListState.UndoAsync(c, id); return Base.Ui.PageResult.Redirect(back, "title.hint.undone"); }
            var state = await TitleAniListState.ReadAsync(c, id, await read.ExecuteAsync<WorkAniListV1>(new WorkParametersV1(id), c.Ct));
            var here = state.Here; var most = state.Entry.Total ?? 9999;
            // a field that was not sent stays; a wrong one is refused as a whole
            int? Whole(string name, int max) => int.TryParse(form.Get(name), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number <= max ? number : null;
            string? Day(string name) => form.Get(name) is { Length: 0 } ? "" : DateOnly.TryParseExact(form.Get(name), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? form.Get(name) : null;
            if (form.GetAll("status").Count > 0) { if (!AniListEntry.States.Contains(form.Get("status"))) return Refused(); here = here with { Status = form.Get("status") }; }
            if (form.GetAll("progress").Count > 0) { if (Whole("progress", most) is not { } progress) return Refused(); here = here with { Progress = progress }; }
            if (form.GetAll("score").Count > 0) { if (Whole("score", 10) is not { } score) return Refused(); here = here with { Score = score }; }
            if (form.GetAll("repeats").Count > 0) { if (Whole("repeats", 99) is not { } repeats) return Refused(); here = here with { Repeats = repeats }; }
            if (form.GetAll("started").Count > 0) { if (Day("started") is not { } started) return Refused(); here = here with { Started = started }; }
            if (form.GetAll("finished").Count > 0) { if (Day("finished") is not { } finished) return Refused(); here = here with { Finished = finished }; }
            if (form.GetAll("notes").Count > 0) { if (form.Get("notes").Length > 500) return Refused(); here = here with { Notes = form.Get("notes").Trim() }; }
            // the last episode ends the title, as AniList does it itself
            if ((form.GetAll("progress").Count > 0) && !(form.GetAll("status").Count > 0) && here.Progress == state.Entry.Total && here.Status == "CURRENT") here = here with { Status = "COMPLETED" };
            var send = form.Get("send") == "1";
            await state.SaveAsync(c, id, here, send);
            return Base.Ui.PageResult.Redirect(back, send ? "title.anilist.hint_sent" : "title.anilist.hint_saved", null, new HintAction(Door(id) + "?undo=1&back=" + Uri.EscapeDataString(back), "title.hint.undo", Post: true));
        }
        catch (KeyNotFoundException) { return Base.Ui.PageResult.Fail(Error.NotFound("title_not_found", "No such title.")); }
        catch (System.Security.SecurityException) { return Base.Ui.PageResult.Fail(Error.Forbidden("module_off", "AniList is off.")); }
        catch (UnauthorizedAccessException) { return Base.Ui.PageResult.Fail(Error.Forbidden("no_account")); }

        static Base.Ui.PageResult Refused() => Base.Ui.PageResult.Fail(Error.Invalid("invalid", "The entry could not be read."));
    }

    public override void Define(PageBody page) { }
}
