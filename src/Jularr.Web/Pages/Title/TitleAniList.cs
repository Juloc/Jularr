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
using Jularr.Backend.Service.User.AniList.V1;
using Jularr.Backend.Service.User.Media.V1;
using Microsoft.Extensions.DependencyInjection;

namespace Jularr.Web.Pages;

/// <summary>A person's own scale of scores: the highest one, the smallest difference and how far one move of the slider goes. AniList keeps every score out of a hundred.</summary>
internal sealed record AniListScale(decimal Max, decimal Step, decimal? Pull)
{
    // three faces: AniList's own points for each
    private static readonly int[] Faces = [0, 35, 60, 85];

    public static AniListScale Of(string? format) => format switch
    {
        "POINT_100" => new(100, 1, null), "POINT_10" => new(10, 1, null), "POINT_5" => new(5, 1, null), "POINT_3" => new(3, 1, null), _ => new(10, 0.1m, 0.5m),
    };

    public decimal? Show(int points) => points <= 0 ? null : Max == 3 ? points <= 35 ? 1 : points <= 60 ? 2 : 3 : Math.Max(Step, Math.Round(points * Max / 100 / Step, MidpointRounding.AwayFromZero) * Step);

    public int Points(decimal? score) => score is not { } given ? 0 : Max == 3 ? Faces[(int)given] : (int)Math.Round(given * 100 / Max, MidpointRounding.AwayFromZero);
}

/// <summary>An entry of the person's AniList list as they edit it: status, how far, the score in their own scale (null none), begun and finished (ISO days), how often again, a note, private; <paramref name="Gone"/>: not on the list.</summary>
internal sealed record AniListFields(string Status, int Progress, decimal? Score, string Started = "", string Finished = "", int Repeats = 0, string Notes = "", bool Private = false, bool Gone = false)
{
    public static readonly string[] States = ["CURRENT", "PLANNING", "COMPLETED", "PAUSED", "DROPPED", "REPEATING"];

    /// <summary>The scores of the person's categories, in their order; null: none.</summary>
    public decimal?[] Scores { get; init; } = [];

    /// <summary>The person's own lists the title stands on.</summary>
    public string[] Lists { get; init; } = [];
}

/// <summary>Where the person stands with a title on AniList, in the scale, the categories and the lists they have there. Every change goes to AniList at once; what stood there before the last one is kept with their settings, so it can be taken back.</summary>
internal sealed record TitleAniListState(WorkAniListV1 Entry, AniListScale Scale, AniListFields Here)
{
    /// <summary>There is a last change of this title to take back.</summary>
    public bool CanUndo { get; init; }

    /// <summary>This Jularr is a preview: nothing goes to AniList.</summary>
    public bool IsPreview { get; init; }

    public const int LongestNote = 8000;
    private const string WasKey = "anilist.was";

    private sealed record Kept(long Work, AniListFields Was);

    public IReadOnlyList<AniListCategoryV1> Categories => Entry.Details?.Categories ?? [];
    public IReadOnlyList<AniListOwnListV1> Lists => Entry.Details?.Lists ?? [];

    /// <summary>The person set the total themselves: it is not the average of their categories.</summary>
    public bool OwnScore => Here.Score is not null && ScoreField.Average(Here.Scores, Scale.Step) is { } mean && mean != Here.Score;

    public static TitleAniListState Of(WorkAniListV1 entry)
    {
        var scale = AniListScale.Of(entry.ScoreFormat);
        var here = new AniListFields(entry.Status ?? "PLANNING", entry.Progress, scale.Show(entry.Score), Gone: !entry.IsOnList);
        if (entry.Details is { } more)
            here = here with { Started = more.Started, Finished = more.Finished, Repeats = more.Repeats, Notes = more.Notes, Private = more.IsPrivate, Scores = [.. more.Categories.Select(x => x.Score)], Lists = [.. more.Lists.Where(x => x.HasTitle).Select(x => x.Name)] };
        return new(entry, scale, here);
    }

    /// <summary>What goes to AniList: everything the page knows of the entry (it writes only what is different); what was never read is left out, so nothing there is emptied.</summary>
    public SaveWorkAniListEntryDataV1 Wanted(AniListFields here)
    {
        var points = here.Score == Here.Score && !Here.Gone ? (int?)null : Scale.Points(here.Score);
        if (Entry.Details is null && !Here.Gone) return new(here.Status, here.Progress, points);
        return new(here.Status, here.Progress, points, Categories.Count == 0 && !Here.Gone ? null : [.. here.Scores.Select(x => x?.ToString(CultureInfo.InvariantCulture) ?? "")], here.Started, here.Finished, here.Repeats, here.Notes, here.Private, here.Lists);
    }

    /// <summary>Keeps what stood there before a change, or (after it was taken back) nothing.</summary>
    public static Task KeepAsync(PageContext c, long work, AniListFields? was) =>
        c.Request.HttpContext.RequestServices.GetRequiredService<SettingsStore>().SetAsync(c.Caller!.UserId, WasKey, JsonSerializer.Serialize(was is null ? null : new Kept(work, was)), c.Ct);

    /// <summary>What stood there before the last change, when that was one of this title.</summary>
    public static async Task<AniListFields?> WasAsync(PageContext c, long work)
    {
        var all = await c.Request.HttpContext.RequestServices.GetRequiredService<SettingsStore>().GetAllAsync(c.Caller!.UserId, c.Ct);
        if (!all.TryGetValue(WasKey, out var text)) return null;
        try { return JsonSerializer.Deserialize<Kept>(text) is { } kept && kept.Work == work ? kept.Was : null; } catch (JsonException) { return null; }
    }
}

/// <summary>The AniList tab: the fields of the person's entry as AniList's own editor has them, saved at each change. Not connected: one invitation.</summary>
internal static class TitleAniList
{
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;
    private static readonly string[] Parts = [TitleUnits.ListPart, TitleUnits.HeadPart];

    public static IComponent[] Show(TitleBody t)
    {
        var open = TitleHead.AniListHref(t.Work);
        if (t.AniListState is not { } state || !state.Entry.IsConnected)
            return [new InviteCard(Ic.Link, "title.anilist.invite", "title.anilist.invite_text", new IComponent?[] { new LinkButton(AniListSettingsPage.Path, "title.anilist.connect", true) { IconName = Ic.Link }, open is null ? null : new LinkButton(open, "title.anilist.open", ButtonKind.Neutral) { IconName = "external", NewTab = true } }.OfType<IComponent>().ToArray())];
        if (state.Here.Gone)
            return [state.Entry.MediaId is null ? new InviteCard(Ic.Link, "title.anilist.not_listed", "title.anilist.unmatched_text")
                : new InviteCard(Ic.Plus, "title.anilist.not_listed", "title.anilist.not_listed_text", new Form(TitleAniListPage.Door(t.Work.Id), new HiddenField("back", t.Href()), new HiddenField("status", "PLANNING"), Button.Primary("title.anilist.add", Ic.Plus)) { Layout = "", SwapParts = Parts })];
        // the forms of "take off the list" and "take back" cannot stand inside the entry's own, which saves itself; their keys name them
        return [Entry(t, state), new El(Tag.Div, new Form(TitleAniListPage.Door(t.Work.Id), new HiddenField("back", t.Href()), new HiddenField("gone", "1")) { Layout = "", Id = GoneForm, SwapParts = Parts }, new Form(TitleAniListPage.Door(t.Work.Id) + "?undo=1", new HiddenField("back", t.Href())) { Layout = "", Id = UndoForm, SwapParts = Parts }, new Compose((ref Html h) => h.Use("anilist-entry.js"))).Class("sr-only")];
    }

    private static string StatusWord(TitleBody t, string status) => MediaCards.Plain(t.Texts, "title.anilist.status." + status.ToLowerInvariant() + (t.Work.MediaTypeId == MediaType.Book && status == "CURRENT" ? "_read" : ""));

    private static PanelCard Entry(TitleBody t, TitleAniListState s)
    {
        var door = TitleAniListPage.Door(t.Work.Id);
        IComponent inner;
        // before the first pass has read the whole entry, only what is known can be changed
        if (s.Entry.Details is null) inner = new El(Tag.Div, new EntryGrid(Status(t, s), Total(s), Progress(t, s)), Foot(t, s)).Class("stack");
        else
        {
            // short fields that belong together stand beside each other on a phone: status and score, how far and how often again, begun and finished
            var fields = new EntryGrid(Status(t, s), Total(s), Progress(t, s), Started(s), Finished(s), Repeats(t, s)) { OnPhone = [0, 1, 2, 5, 3, 4] };
            inner = new ScoreSet(new EntryLayout(fields, Notes(s), s.Categories.Count == 0 ? new Compose((ref Html h) => { }) : new EntryGrid(Categories(s)) { Columns = 4 }, new EntryChecks("title.anilist.f.lists", [.. Lists(s), Private(s)]), Foot(t, s)));
        }
        // what the fields that move each other showed: only one the person changed counts, so a save that follows at once does not take back what the last one moved
        return new PanelCard(new Form(door, new HiddenField("back", t.Href()), new HiddenField("whole", s.Entry.Details is null ? "0" : "1"), new HiddenField("was-status", s.Here.Status),
            new HiddenField("was-progress", s.Here.Progress.ToString(Plain)), new HiddenField("was-started", s.Here.Started), new HiddenField("was-finished", s.Here.Finished), inner) { Autosave = true, Id = EntryForm });
    }

    private const string GoneForm = "anilist-gone", UndoForm = "anilist-undo", EntryForm = "anilist-entry";

    private static EntryFoot Foot(TitleBody t, TitleAniListState s)
    {
        var words = new Compose((ref Html h) => { h.T(s.IsPreview ? "title.anilist.in_preview" : "title.anilist.by_itself"); if (!s.IsPreview && s.Entry.SyncedAt is { } read) { h.Text(" "); h.T("title.anilist.met"); h.Text(" "); h.Ago(new DateTimeOffset(DateTime.SpecifyKind(read, DateTimeKind.Utc))); h.Text("."); } });
        var keys = new List<IComponent>(2);
        if (TitleHead.AniListHref(t.Work) is { } href) keys.Add(new LinkButton(href, "title.anilist.open", ButtonKind.Neutral) { IconName = "external", NewTab = true });
        keys.Add(new Button("title.anilist.remove", ButtonKind.Neutral) { IconName = Ic.Trash, FormId = GoneForm });
        if (s.CanUndo) keys.Add(new Button("title.anilist.take_back", ButtonKind.Neutral) { IconName = Ic.Undo, FormId = UndoForm });
        return new EntryFoot(words, [.. keys]);
    }

    // ---- the fields ----

    private static FormSelect Status(TitleBody t, TitleAniListState s) => new("status", "title.anilist.f.status", FormState.Empty, [.. AniListFields.States.Select(x => new Choice(x, "", Text: StatusWord(t, x)))], s.Here.Status) { Dropdown = true };

    private static FormStepper Progress(TitleBody t, TitleAniListState s) => new("progress", t.Work.MediaTypeId != MediaType.Book ? "title.tab.episodes" : s.Entry.IsVolume ? "title.tab.volumes" : "title.tab.chapters", FormState.Empty, 0, s.Entry.Total ?? 9999, s.Here.Progress)
        { After = s.Entry.Total is { } total ? MediaCards.Fill(t.Texts, "title.anilist.total_of", total) : null };

    private static ScoreField Total(TitleAniListState s) => s.Categories.Count == 0
        ? new("score", "title.anilist.f.score", FormState.Empty, s.Scale.Max, s.Scale.Step, s.Here.Score) { Pull = s.Scale.Pull }
        : new("score", "title.anilist.f.score", FormState.Empty, s.Scale.Max, s.Scale.Step, s.Here.Score) { OwnName = "own", Own = s.OwnScore };

    private static IComponent[] Categories(TitleAniListState s) => [.. s.Categories.Select((one, i) => (IComponent)new ScoreField("score" + i.ToString(Plain), "", FormState.Empty, s.Scale.Max, s.Scale.Step, one.Score) { Label = one.Name, Pull = s.Scale.Pull })];

    private static FormControl Started(TitleAniListState s) => new("started", "title.anilist.f.started", FormState.Empty, ControlKind.Date, start: s.Here.Started);
    private static FormControl Finished(TitleAniListState s) => new("finished", "title.anilist.f.finished", FormState.Empty, ControlKind.Date, start: s.Here.Finished);
    private static FormStepper Repeats(TitleBody t, TitleAniListState s) => new("repeats", t.Work.MediaTypeId == MediaType.Book ? "title.anilist.f.again_read" : "title.anilist.f.again", FormState.Empty, 0, 99, s.Here.Repeats);
    private static FormControl Notes(TitleAniListState s) => new("notes", "title.anilist.f.notes", FormState.Empty, ControlKind.Multiline, TitleAniListState.LongestNote, s.Here.Notes);
    private static IComponent[] Lists(TitleAniListState s) => [.. s.Lists.Select((one, i) => (IComponent)new FormCheck("list" + i.ToString(Plain), "", FormState.Empty, one.HasTitle) { PlainLabel = one.Name })];
    private static FormCheck Private(TitleAniListState s) => new("private", "title.anilist.f.private", FormState.Empty, s.Here.Private);
}

/// <summary>The one post door of a title's AniList entry: the fields that are sent change, the others stay, and AniList has them at once; <c>gone</c> takes the title off the list; the hint takes the last change back. When AniList does not answer nothing changes, and the page says so.</summary>
[Page(Start + "{id}" + End, Base.Service.Permissions.Session, MaxBody = 40_000, PostOnly = true), Budget(Calls = 4, Trips = 24)]
public sealed class TitleAniListPage(BaseSessionBridge bridge, ReadWorkAniListV1 read, SaveWorkAniListEntryV1 save, DeleteWorkAniListEntryV1 remove) : Page
{
    private const string Start = TitlePage.Path, End = "/anilist";
    private const int MaxBack = 200, Most = 9999;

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
            var state = TitleAniListState.Of(await read.ExecuteAsync<WorkAniListV1>(new WorkParametersV1(id), c.Ct));
            var undo = c.Query("undo") == "1";
            var here = undo ? await TitleAniListState.WasAsync(c, id) : form.Get("gone") == "1" ? state.Here with { Gone = true } : Sent(form, state);
            if (here is null) return Base.Ui.PageResult.Fail(Error.Invalid("invalid", "The entry could not be read."));
            if (!here.Gone) await save.ExecuteAsync<WorkAniListV1>(new WorkParametersV1(id), state.Wanted(here), c.Ct);
            else if (!state.Here.Gone) await remove.ExecuteAsync<UpdateResult>(new WorkParametersV1(id), new NoData(), c.Ct);
            await TitleAniListState.KeepAsync(c, id, undo ? null : state.Here);
            if (undo) return Base.Ui.PageResult.Redirect(back, "title.hint.undone");
            return Base.Ui.PageResult.Redirect(back, here.Gone ? "title.anilist.hint_removed" : "title.anilist.hint_saved", null, new HintAction(Door(id) + "?undo=1&back=" + Uri.EscapeDataString(back), "title.hint.undo", Post: true));
        }
        catch (ServiceUnavailableException exception)
        {
            // the form that saves itself puts the old value back and says so; a key leads back to the page with the reason
            return c.Request.Headers["X-Base-Autosave"] == "1" ? Base.Ui.PageResult.Fail(AniListSettingsPage.Problem(exception.Code, ErrorKind.Unavailable)) : Base.Ui.PageResult.Redirect(back, "anilist.err." + exception.Code);
        }
        catch (DataValidationException) { return Base.Ui.PageResult.Fail(Error.Invalid("invalid", "The entry could not be read.")); }
        catch (KeyNotFoundException) { return Base.Ui.PageResult.Fail(Error.NotFound("title_not_found", "No such title.")); }
        catch (System.Security.SecurityException) { return Base.Ui.PageResult.Fail(Error.Forbidden("module_off", "AniList is off.")); }
        catch (UnauthorizedAccessException) { return Base.Ui.PageResult.Fail(Error.Forbidden("no_account")); }
    }

    // the entry with the fields that were sent; a field that was not sent stays, a wrong one refuses the whole (null)
    private static AniListFields? Sent(FormData form, TitleAniListState state)
    {
        var plain = CultureInfo.InvariantCulture; var scale = state.Scale;
        var here = state.Here with { Gone = false };
        bool Has(string name) => form.GetAll(name).Count > 0 && !(form.GetAll("was-" + name).Count > 0 && form.Get("was-" + name) == form.Get(name));
        int? Whole(string name, int max) => int.TryParse(form.Get(name), NumberStyles.None, plain, out var number) && number <= max ? number : null;
        string? Day(string name) => form.Get(name) is { Length: 0 } ? "" : DateOnly.TryParseExact(form.Get(name), "yyyy-MM-dd", plain, DateTimeStyles.None, out _) ? form.Get(name) : null;
        if (Has("status")) { if (!AniListFields.States.Contains(form.Get("status"))) return null; here = here with { Status = form.Get("status") }; }
        if (Has("progress")) { if (Whole("progress", state.Entry.Total ?? Most) is not { } progress) return null; here = here with { Progress = progress }; }
        if (Has("score")) { if (!ScoreField.TryRead(form.Get("score"), scale.Max, scale.Step, out var score)) return null; here = here with { Score = score }; }
        if (state.Categories.Count > 0)
        {
            var scores = here.Scores.ToArray();
            for (var i = 0; i < scores.Length; i++)
                if (Has("score" + i.ToString(plain))) { if (!ScoreField.TryRead(form.Get("score" + i.ToString(plain)), scale.Max, scale.Step, out var one)) return null; scores[i] = one; }
            here = here with { Scores = scores };
            // the total is the average of the categories until the person sets it: the page's sum is only for the eye
            if (!(Has("own") ? form.Get("own") == "1" : state.OwnScore) && ScoreField.Average(scores, scale.Step) is { } mean) here = here with { Score = mean };
        }
        if (Has("repeats")) { if (Whole("repeats", 99) is not { } repeats) return null; here = here with { Repeats = repeats }; }
        if (Has("started")) { if (Day("started") is not { } started) return null; here = here with { Started = started }; }
        if (Has("finished")) { if (Day("finished") is not { } finished) return null; here = here with { Finished = finished }; }
        if (Has("notes"))
        {
            // a browser sends its own line ends: a note nobody touched stays as it is
            static string Lines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
            var notes = Lines(form.Get("notes"));
            if (notes.Length > TitleAniListState.LongestNote) return null;
            if (notes != Lines(here.Notes)) here = here with { Notes = notes };
        }
        // a box that is not ticked is not sent, so the boxes count only when the whole entry was sent
        if (form.Get("whole") == "1") here = here with { Private = form.Get("private") == "1", Lists = [.. state.Lists.Where((_, i) => form.Get("list" + i.ToString(plain)) == "1").Select(x => x.Name)] };
        return here;
    }

    public override void Define(PageBody page) { }
}
