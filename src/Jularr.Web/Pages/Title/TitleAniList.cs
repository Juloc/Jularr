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

/// <summary>An entry of the person's AniList list as they edit it: status, how far, the score (their own scale; null none) and whether they set it themselves instead of the average of their categories, begun and finished (ISO days), how often again, a note, their own lists, private.</summary>
internal sealed record AniListEntry(string Status, int Progress, decimal? Score, bool OwnScore = false, string Started = "", string Finished = "", int Repeats = 0, string Notes = "", bool Private = false, bool Gone = false)
{
    public static readonly string[] States = ["CURRENT", "PLANNING", "COMPLETED", "PAUSED", "DROPPED", "REPEATING"];

    /// <summary>The scores of the person's categories by their place in <see cref="TitleAniListState.Categories"/>; null: none.</summary>
    public decimal?[] Scores { get; init; } = [];

    /// <summary>The person's own lists the title stands on, by their place in <see cref="TitleAniListState.Lists"/>.</summary>
    public int[] Lists { get; init; } = [];
}

/// <summary>
/// Where the person stands with a title on AniList (<see cref="Here"/>) and when it was sent last. DRAFT: the backend knows an entry's status, progress and score but writes only the progress; what the person changes on this page is kept with their settings, so every field of the
/// preview works. The release takes it from the AniList services, with the person's own scale, categories and lists.
/// </summary>
internal sealed record TitleAniListState(WorkAniListV1 Entry, AniListEntry Here, DateTimeOffset? MetAt, bool Changed)
{
    public const decimal Max = 10, Step = 0.1m;
    public static readonly string[] Categories = ["Story", "Characters", "Visuals", "Enjoyment"];
    public static readonly string[] Lists = ["Herbst 2026", "Mit Freunden"];

    private sealed record Kept(AniListEntry Here, DateTimeOffset? MetAt);

    private static string Key(long work) => "draft.anilist2." + work.ToString(CultureInfo.InvariantCulture);
    private static string WasKey(long work) => Key(work) + ".was";

    public static async Task<TitleAniListState> ReadAsync(PageContext c, long work, WorkAniListV1 entry)
    {
        var all = await c.Request.HttpContext.RequestServices.GetRequiredService<SettingsStore>().GetAllAsync(c.Caller!.UserId, c.Ct);
        if (all.TryGetValue(Key(work), out var text) && Read(text) is { } kept) return new(entry, kept.Here, kept.MetAt, true);
        var here = new AniListEntry(entry.Status ?? "PLANNING", Math.Max(entry.Progress, entry.LocalProgress), entry.Score > 0 ? entry.Score / 10m : null);
        return new(entry, here, entry.SyncedAt is { } at ? new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)) : null, false);
    }

    private static Kept? Read(string text) { try { return JsonSerializer.Deserialize<Kept>(text); } catch (JsonException) { return null; } }

    public async Task SaveAsync(PageContext c, long work, AniListEntry here)
    {
        var settings = c.Request.HttpContext.RequestServices.GetRequiredService<SettingsStore>();
        await settings.SetAsync(c.Caller!.UserId, WasKey(work), JsonSerializer.Serialize(new Kept(Here, MetAt)), c.Ct);
        await settings.SetAsync(c.Caller!.UserId, Key(work), JsonSerializer.Serialize(new Kept(here, DateTimeOffset.UtcNow)), c.Ct);
    }

    public static async Task UndoAsync(PageContext c, long work)
    {
        var settings = c.Request.HttpContext.RequestServices.GetRequiredService<SettingsStore>();
        if ((await settings.GetAllAsync(c.Caller!.UserId, c.Ct)).TryGetValue(WasKey(work), out var was)) await settings.SetAsync(c.Caller!.UserId, Key(work), was, c.Ct);
    }
}

/// <summary>The AniList tab: the fields of the person's entry as AniList's own editor has them, saved at each change. DRAFT: three arrangements of the same fields (<c>d_form</c>): A as AniList, B two columns, C one line and the rest folded. Not connected (<c>d_konto=b</c> shows it): one invitation.</summary>
internal static class TitleAniList
{
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;
    private static readonly string[] Parts = [TitleUnits.ListPart, TitleUnits.HeadPart];

    public static IComponent[] Show(TitleBody t)
    {
        var open = TitleHead.AniListHref(t.Work);
        if (t.AniListState is not { } state || !state.Entry.IsConnected || t.Draft["konto"] == 'b')
            return [new InviteCard(Ic.Link, "title.anilist.invite", "title.anilist.invite_text", new IComponent?[] { new LinkButton(AniListSettingsPage.Path, "title.anilist.connect", true) { IconName = Ic.Link }, open is null ? null : new LinkButton(open, "title.anilist.open", ButtonKind.Neutral) { IconName = "external", NewTab = true } }.OfType<IComponent>().ToArray())];
        if (state.Here.Gone || !state.Entry.IsOnList && !state.Changed)
            return [new InviteCard(Ic.Plus, "title.anilist.not_listed", "title.anilist.not_listed_text", new Form(TitleAniListPage.Door(t.Work.Id), new HiddenField("back", t.Href()), new HiddenField("status", "PLANNING"), Button.Primary("title.anilist.add", Ic.Plus)) { Layout = "", SwapParts = Parts })];
        return [Entry(t, state)];
    }

    private static string StatusWord(TitleBody t, string status) => MediaCards.Plain(t.Texts, "title.anilist.status." + status.ToLowerInvariant() + (t.Work.MediaTypeId == MediaType.Book && status == "CURRENT" ? "_read" : ""));

    private static EntryCard Entry(TitleBody t, TitleAniListState s)
    {
        var door = TitleAniListPage.Door(t.Work.Id);
        return new EntryCard(new Form(door, new HiddenField("back", t.Href()), new HiddenField("whole", "1"), new ScoreSet(t.Draft["form"] switch { 'b' => TwoColumns(t, s), 'c' => OneLine(t, s), _ => AsAniList(t, s) })) { Autosave = true })
        { Behind = new Form(door, new HiddenField("back", t.Href()), new HiddenField("gone", "1")) { Layout = "", Id = GoneForm, SwapParts = Parts } };
    }

    private const string GoneForm = "anilist-gone";

    private static EntryFoot Foot(TitleBody t, TitleAniListState s, params IComponent[] first)
    {
        var words = new Compose((ref Html h) => { h.T("title.anilist.by_itself"); if (s.MetAt is { } at) { h.Text(" "); h.T("title.anilist.met"); h.Text(" "); h.Ago(at); h.Text("."); } });
        var keys = new List<IComponent>(first);
        if (TitleHead.AniListHref(t.Work) is { } href) keys.Add(new LinkButton(href, "title.anilist.open", ButtonKind.Neutral) { IconName = "external", NewTab = true });
        keys.Add(new Button("title.anilist.remove", ButtonKind.Neutral) { IconName = Ic.Trash, FormId = GoneForm });
        return new EntryFoot(words, [.. keys]);
    }

    // ---- the fields, the same in every arrangement ----

    private static FormSelect Status(TitleBody t, TitleAniListState s) => new("status", "title.anilist.f.status", FormState.Empty, [.. AniListEntry.States.Select(x => new Choice(x, "", Text: StatusWord(t, x)))], s.Here.Status);

    private static FormStepper Progress(TitleBody t, TitleAniListState s) => new("progress", t.Work.MediaTypeId != MediaType.Book ? "title.tab.episodes" : s.Entry.IsVolume ? "title.tab.volumes" : "title.tab.chapters", FormState.Empty, 0, s.Entry.Total ?? 9999, s.Here.Progress)
        { After = s.Entry.Total is { } total ? MediaCards.Fill(t.Texts, "title.anilist.total", total) : null };

    private static ScoreField Total(TitleAniListState s, bool row = false, bool numberOnly = false) => new("score", "title.anilist.f.score", FormState.Empty, TitleAniListState.Max, TitleAniListState.Step, s.Here.Score) { OwnName = "own", Own = s.Here.OwnScore, Row = row, NumberOnly = numberOnly, Pull = 0.5m };

    private static IComponent[] Categories(TitleAniListState s, bool row = false) => [.. TitleAniListState.Categories.Select((name, i) => (IComponent)new ScoreField("score" + i.ToString(Plain), "", FormState.Empty, TitleAniListState.Max, TitleAniListState.Step, s.Here.Scores.ElementAtOrDefault(i)) { Label = name, Row = row, Pull = 0.5m })];

    private static FormControl Started(TitleAniListState s) => new("started", "title.anilist.f.started", FormState.Empty, ControlKind.Date, start: s.Here.Started);
    private static FormControl Finished(TitleAniListState s) => new("finished", "title.anilist.f.finished", FormState.Empty, ControlKind.Date, start: s.Here.Finished);
    private static FormStepper Repeats(TitleBody t, TitleAniListState s) => new("repeats", t.Work.MediaTypeId == MediaType.Book ? "title.anilist.f.repeats_read" : "title.anilist.f.repeats", FormState.Empty, 0, 99, s.Here.Repeats);
    private static FormControl Notes(TitleAniListState s) => new("notes", "title.anilist.f.notes", FormState.Empty, ControlKind.Multiline, 500, s.Here.Notes);
    private static IComponent[] Lists(TitleAniListState s) => [.. TitleAniListState.Lists.Select((name, i) => (IComponent)new FormCheck("list" + i.ToString(Plain), "", FormState.Empty, s.Here.Lists.Contains(i)) { PlainLabel = name })];
    private static FormSelect ListPick(TitleAniListState s) => new("lists", "title.anilist.f.lists", FormState.Empty, [.. TitleAniListState.Lists.Select((name, i) => new Choice(i.ToString(Plain), "", Text: name))]) { Multiple = true, Dropdown = true, Chosen = [.. s.Here.Lists.Select(i => i.ToString(Plain))] };
    private static FormCheck Private(TitleAniListState s) => new("private", "title.anilist.f.private", FormState.Empty, s.Here.Private);

    // ---- the three arrangements ----

    private static IComponent[] AsAniList(TitleBody t, TitleAniListState s) =>
        [new PanelCols([new EntryGrid(Status(t, s), Total(s, numberOnly: true), Progress(t, s), Started(s), Finished(s), Repeats(t, s)), Notes(s), new EntryGrid(Categories(s)) { Columns = 4 }], [new EntryChecks("title.anilist.f.lists", [.. Lists(s), Private(s)]), Foot(t, s)])];

    private static IComponent[] TwoColumns(TitleBody t, TitleAniListState s) =>
        [new PanelCols([new EntryGrid(Status(t, s), Progress(t, s), Started(s), Finished(s), Repeats(t, s), ListPick(s)) { Columns = 2 }], [new EntryGrid([Total(s, row: true), .. Categories(s, row: true)]) { Columns = 1 }]) { Even = true }, Notes(s), Foot(t, s, Private(s))];

    private static IComponent[] OneLine(TitleBody t, TitleAniListState s)
    {
        // the words of a closed row, the same the row writes itself while one changes its fields
        string Row(params string?[] words) => string.Join(" \u00b7 ", words.Where(x => !string.IsNullOrEmpty(x)));
        string Score(decimal score) => score == decimal.Truncate(score) ? score.ToString("0", Plain) : MediaCards.OneDecimal(t.Texts, score);
        string? Date(string iso) => DateOnly.TryParseExact(iso, "yyyy-MM-dd", Plain, DateTimeStyles.None, out var day) ? t.Day(day) : null;
        var again = s.Here.Repeats == 0 ? null : MediaCards.Plain(t.Texts, t.Work.MediaTypeId == MediaType.Book ? "title.anilist.f.repeats_read" : "title.anilist.f.repeats") + " " + s.Here.Repeats.ToString(Plain);
        return [new EntryGrid(Status(t, s), Progress(t, s), Total(s, numberOnly: true)),
            new FoldRows(
                new FoldRow("title.anilist.categories", new EntryGrid(Categories(s)) { Columns = 4 }) { Icon = Ic.Star, Live = true, EmptyKey = "title.anilist.none", Value = Row([.. TitleAniListState.Categories.Select((name, i) => s.Here.Scores.ElementAtOrDefault(i) is { } score ? name + " " + Score(score) : null)]) },
                new FoldRow("title.anilist.more", new EntryGrid(Started(s), Finished(s), Repeats(t, s)), Notes(s)) { Icon = Ic.Calendar, Live = true, EmptyKey = "title.anilist.none", Value = Row(Date(s.Here.Started), Date(s.Here.Finished), again, s.Here.Notes) },
                new FoldRow("title.anilist.f.lists", [.. Lists(s), Private(s)]) { Icon = Ic.List, Live = true, EmptyKey = "title.anilist.none", Value = Row([.. s.Here.Lists.Select(i => TitleAniListState.Lists[i]), s.Here.Private ? MediaCards.Plain(t.Texts, "title.anilist.f.private") : null]) }),
            Foot(t, s)];
    }
}

/// <summary>DRAFT: the one post door of a title's AniList entry: the fields that are sent change, the others stay; <c>gone</c> takes the title off the list; the hint takes the last change back.</summary>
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
            var here = state.Here with { Gone = false }; var most = state.Entry.Total ?? 9999;
            if (form.Get("gone") == "1") { await state.SaveAsync(c, id, here with { Gone = true }); return Taken("title.anilist.hint_removed"); }
            // a field that was not sent stays; a wrong one is refused as a whole
            bool Sent(string name) => form.GetAll(name).Count > 0;
            int? Whole(string name, int max) => int.TryParse(form.Get(name), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number <= max ? number : null;
            bool Score(string name, out decimal? score)
            {
                score = null;
                if (form.Get(name) is { Length: 0 }) return true;
                if (!decimal.TryParse(form.Get(name), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) || number > TitleAniListState.Max || number % TitleAniListState.Step != 0) return false;
                score = number == 0 ? null : number; return true;
            }
            string? Day(string name) => form.Get(name) is { Length: 0 } ? "" : DateOnly.TryParseExact(form.Get(name), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? form.Get(name) : null;
            if (Sent("status")) { if (!AniListEntry.States.Contains(form.Get("status"))) return Refused(); here = here with { Status = form.Get("status") }; }
            if (Sent("progress")) { if (Whole("progress", most) is not { } progress) return Refused(); here = here with { Progress = progress }; }
            var scores = TitleAniListState.Categories.Select((_, i) => here.Scores.ElementAtOrDefault(i)).ToArray();
            for (var i = 0; i < scores.Length; i++)
                if (Sent("score" + i.ToString(CultureInfo.InvariantCulture))) { if (!Score("score" + i.ToString(CultureInfo.InvariantCulture), out var one)) return Refused(); scores[i] = one; }
            here = here with { Scores = scores };
            if (Sent("own")) here = here with { OwnScore = form.Get("own") == "1" };
            if (Sent("score")) { if (!Score("score", out var score)) return Refused(); here = here with { Score = score }; }
            // the total is the average of the categories until the person sets it: the page's sum is only for the eye
            if (!here.OwnScore && ScoreField.Average(here.Scores, TitleAniListState.Step) is { } mean) here = here with { Score = mean };
            if (Sent("repeats")) { if (Whole("repeats", 99) is not { } repeats) return Refused(); here = here with { Repeats = repeats }; }
            if (Sent("started")) { if (Day("started") is not { } started) return Refused(); here = here with { Started = started }; }
            if (Sent("finished")) { if (Day("finished") is not { } finished) return Refused(); here = here with { Finished = finished }; }
            if (Sent("notes")) { if (form.Get("notes").Length > 500) return Refused(); here = here with { Notes = form.Get("notes").Trim() }; }
            // a box that is not ticked is not sent, so the boxes count only when the whole entry was sent
            if (form.Get("whole") == "1") here = here with { Private = form.Get("private") == "1", Lists = [.. Enumerable.Range(0, TitleAniListState.Lists.Length).Where(i => form.Get("list" + i.ToString(CultureInfo.InvariantCulture)) == "1" || form.GetAll("lists").Contains(i.ToString(CultureInfo.InvariantCulture)))] };
            await state.SaveAsync(c, id, here);
            return Taken("title.anilist.hint_saved");

            Base.Ui.PageResult Taken(string said) => Base.Ui.PageResult.Redirect(back, said, null, new HintAction(Door(id) + "?undo=1&back=" + Uri.EscapeDataString(back), "title.hint.undo", Post: true));
        }
        catch (KeyNotFoundException) { return Base.Ui.PageResult.Fail(Error.NotFound("title_not_found", "No such title.")); }
        catch (System.Security.SecurityException) { return Base.Ui.PageResult.Fail(Error.Forbidden("module_off", "AniList is off.")); }
        catch (UnauthorizedAccessException) { return Base.Ui.PageResult.Fail(Error.Forbidden("no_account")); }

        static Base.Ui.PageResult Refused() => Base.Ui.PageResult.Fail(Error.Invalid("invalid", "The entry could not be read."));
    }

    public override void Define(PageBody page) { }
}
