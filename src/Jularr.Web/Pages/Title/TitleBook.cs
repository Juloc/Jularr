using System.Globalization;
using Base.Ui;
using System.Security;
using Base.Core;
using Base.Service;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Listening.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Backend.Service.User.Request.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// A book that is one volume: its editions as things one can take, its chapters with the place one is at, its facts. Three looks to choose from (DRAFT, <c>d_buch</c>): A everything on the overview (the editions on top, the chapters under them, the facts beside); B the overview says where one is and the
/// chapters and the editions have tabs of their own; C one edition is chosen at the left and everything at the right is about it. The other books of its series have a tab of their own in all three.
/// </summary>
internal static class TitleBook
{
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    /// <summary>One edition with what is known of it from all sides: its file, its recording, how far the person is.</summary>
    private sealed record Copy(WorkEditionV1 Edition, WorkAvailabilityV1? File, AudiobookV1? Audio, int? Percent)
    {
        public bool Listens => Edition.EditionFormatId is EditionFormat.Audiobook or EditionFormat.AudioPlay || File?.MediaAssetTypeId == MediaAssetType.Audio;
        public bool Here => File is not null;
        public string? Href => File is null ? null : (Listens ? "/Player/" : "/Read/") + File.Id.ToString(Plain);
    }

    private static Copy[] Copies(TitleBody t) => [.. t.BookEditions.Select(e =>
    {
        var file = t.Files.FirstOrDefault(x => x.WorkEditionId == e.Id && x.IsAvailable);
        var audio = file is null ? null : t.Audiobooks.FirstOrDefault(x => x.MediaAssetId == file.Id);
        int? percent = audio is { PositionMs: > 0, TotalDurationMs: > 0, IsCompleted: false } ? (int)Math.Clamp(audio.PositionMs.Value * 100 / audio.TotalDurationMs.Value, 1, 100)
            : file is not null && file.Id == t.Known.Next?.AssetId && t.Work.ProgressStateId == ProgressStateType.InProgress ? Math.Clamp(t.Work.ProgressPercent, 1, 100) : null;
        return new Copy(e, file, audio, percent);
    // the recording the head goes on with first, then what else was begun
    }).OrderBy(x => !x.Here).ThenByDescending(x => x.Audio is not null && x.Audio == t.Listening).ThenByDescending(x => x.Percent is not null)];

    private static WorkUnitItemV1[] Chapters(TitleBody t) => [.. t.Known.Units.Where(x => x.WorkUnitTypeId == WorkUnitType.Chapter)];

    private static string Format(TitleBody t, Copy x) => MediaCards.Plain(t.Texts, "title.format." + (x.Edition.EditionFormatId ?? (x.Listens ? EditionFormat.Audiobook : EditionFormat.Ebook)).ToString().ToLowerInvariant());

    private static string Icon(Copy x) => x.Listens ? Ic.Headphones : x.Edition.EditionFormatId == EditionFormat.Print ? Ic.Library : Ic.Book;

    private static IComponent? Language(TitleBody t, Copy x)
    {
        var spoken = x.Edition.LanguageCode is { } code ? TitleOverview.Spoken(t.Texts, code) : null;
        // a recording's edition is often named after its reader, who has a line of its own on the card
        var repeats = x.Listens && x.Audio?.Narrators.Any(n => x.Edition.Name?.Contains(n.Name, StringComparison.OrdinalIgnoreCase) == true) == true;
        return repeats || string.IsNullOrWhiteSpace(x.Edition.Name) ? spoken : spoken is null ? new Text(x.Edition.Name) : new El(Tag.Span, spoken, new Text(" \u00b7 " + x.Edition.Name));
    }

    private static (string Icon, IComponent Words)[] Lines(TitleBody t, Copy x)
    {
        var lines = new List<(string, IComponent)>(4);
        string? By(PersonRole role) => string.Join(", ", t.Credits.Where(c => c.PersonRoleId == role).Select(c => c.Name).Distinct().Take(2)) is { Length: > 0 } names ? names : null;
        if (x.Listens && ((x.Audio is { } audio ? TitleAudiobook.Narrators(audio) : null) ?? By(PersonRole.Narrator)) is { } narrator) lines.Add((Ic.Mic, new Text(MediaCards.Fill(t.Texts, "title.read_by", narrator))));
        if (!x.Listens && x.Edition.LanguageCode is { } code && code != t.Work.OriginalLanguage && By(PersonRole.Translator) is { } translator) lines.Add((Ic.Globe, new Text(MediaCards.Fill(t.Texts, "title.translated_by", translator))));
        if ((x.Audio?.TotalDurationMs ?? x.File?.DurationMs) is > 0 and { } length) lines.Add((Ic.Clock, new Text(TitleHead.Length(t.Texts, (int)Math.Max(1, length / 60000)))));
        if (x.Audio is { } own && t.Recording is { } recording && recording.Audiobook.MediaAssetId == own.MediaAssetId && recording.Chapters.Count > 1) lines.Add((Ic.List, new Text(MediaCards.Fill(t.Texts, "title.chapter_count", recording.Chapters.Count))));
        else if (!x.Listens && Chapters(t).Length is > 0 and var count) lines.Add((Ic.List, new Text(MediaCards.Fill(t.Texts, "title.chapter_count", count))));
        if (string.Join(" \u00b7 ", new[] { x.Edition.Publisher, x.Edition.ReleaseYear?.ToString(Plain) }.Where(part => !string.IsNullOrWhiteSpace(part))) is { Length: > 0 } from) lines.Add((Ic.Library, new Text(from)));
        return [.. lines];
    }

    private static string? Far(TitleBody t, Copy x) => x.Percent is { } percent ? MediaCards.Fill(t.Texts, x.Listens ? "title.heard_percent" : "title.read_percent", percent) : null;

    // the one key of an edition: go on, begin, or ask for it
    private static IComponent Key(TitleBody t, Copy x, bool main) => x.Href is { } href
        ? new LinkButton(href, x.Listens ? x.Percent is null ? "title.listen" : "title.listen_on_plain" : x.Percent is null ? "title.read" : "title.read_on_plain", main ? ButtonKind.Primary : ButtonKind.Neutral) { IconName = x.Listens ? Ic.Headphones : Ic.Book }
        : new LinkButton(TitleBookRequestPage.AddressOf(t.Work.Id, x.Listens ? BookWantType.Audiobook : BookWantType.Ebook), "title.request", ButtonKind.Neutral) { IconName = Ic.Plus, Dialog = true };

    private static TakeGrid Editions(TitleBody t)
    {
        var copies = Copies(t);
        return new TakeGrid([.. copies.Select((x, at) => new TakeCard(Format(t, x))
        {
            Id = "e" + x.Edition.Id.ToString(Plain), Square = x.Audio is not null, Image = x.Audio is { } own ? own.CoverUrl : MediaCards.Image(t.Work.PosterUrl, 500), Sources = x.Audio is null ? MediaCards.Sources(t.Work.PosterUrl, 500) : [], KindIcon = Icon(x), Sub = Language(t, x), Lines = Lines(t, x),
            Availability = x.Here ? MediaAvailability.Have : MediaAvailability.Missing, Progress = x.Percent, ProgressText = Far(t, x), Key = Key(t, x, at == 0 && x.Here), Current = at == 0 && x.Percent is not null && copies.Length > 1,
        })]);
    }

    /// <summary>The chapter the person is in: the one that was begun, else the first open one after the last read; -1 when nothing was read.</summary>
    internal static int Place(IReadOnlyList<WorkUnitItemV1> chapters)
    {
        for (var i = 0; i < chapters.Count; i++) if (!chapters[i].IsCompleted && chapters[i].Progression is > 0) return i;
        var last = -1;
        for (var i = 0; i < chapters.Count; i++) if (chapters[i].IsCompleted) last = i;
        return last >= 0 && last + 1 < chapters.Count ? last + 1 : -1;
    }

    // a chapter of a book has no file of its own: it opens the edition at its place in the table of contents
    private static EpisodeGrid Rows(TitleBody t, WorkUnitItemV1[] chapters, Copy? copy, int from = 0, int? take = null)
    {
        var place = Place(chapters); var here = t.Href();
        return new EpisodeGrid([.. chapters.Skip(from).Take(take ?? chapters.Length).Select((x, i) =>
        {
            var at = from + i; var named = !string.IsNullOrWhiteSpace(x.Title);
            var percent = x.IsCompleted ? null : x.Progression is > 0 and { } share ? (int?)Math.Clamp((int)Math.Round(share * 100), 1, 100) : null;
            var href = x.MediaAssetId is { } own ? "/Read/" + own.ToString(Plain) : copy is { Listens: false, Href: { } book } ? book + "?s=" + at.ToString(Plain) : copy?.Href;
            var lines = new List<MenuItem>(4);
            if (href is not null) lines.Add(MenuItem.Link(copy is { Listens: true } ? "title.listen" : "title.read", href, copy is { Listens: true } ? Ic.Headphones : Ic.Book));
            lines.Add(MenuItem.Submit(EpisodeSeen.TextKey(EpisodeWord.Read, undo: x.IsCompleted), EpisodeSeen.Field, x.IsCompleted ? "false" : "true", x.IsCompleted ? Ic.X : Ic.Check));
            if (at > 0 && !x.IsCompleted) lines.Add(MenuItem.Submit("title.up_to_read", EpisodeSeen.Field, "upto", Ic.CheckAll));
            return new EpisodeCard(MediaCards.UnitText(t.Texts, WorkUnitType.Chapter, x.Number, null)!, named ? x.Title! : "")
            {
                Id = "u" + x.Id.ToString(Plain), Number = named ? TitleUnits.Number(x.Number) : null, State = x.IsCompleted ? EpisodeState.Seen : EpisodeState.New, Progress = percent, PlayHref = href,
                HereText = at == place ? percent is { } p ? MediaCards.Fill(t.Texts, "title.here_percent", p) : MediaCards.Plain(t.Texts, "title.here") : null, MenuItems = [.. lines],
                SeenPost = new EpisodeSeen(TitleMarkPage.Door(t.Work.Id), [.. TitleMarkPage.Fields(here + "#u" + x.Id.ToString(Plain), x.Id, EpisodeWord.Read)]) { Word = EpisodeWord.Read, UpTo = at > 0, SwapParts = [TitleUnits.ListPart, TitleUnits.HeadPart] },
            };
        })]) { Layout = EpisodeLayout.Rows };
    }

    private static string Read(TitleBody t, WorkUnitItemV1[] chapters) => MediaCards.Fill(t.Texts, "title.chapters_read", chapters.Count(x => x.IsCompleted), chapters.Length);

    /// <summary>The chapters of the text or, with the switch at the right, of the recording: two lists that have nothing to do with each other (a recording is cut as its publisher cut it), so one is shown at a time.</summary>
    private static PanelPart? ChapterPart(TitleBody t, Copy? copy, WorkUnitItemV1[] chapters, bool choice = true)
    {
        var recording = t.Recording is { Chapters.Count: > 1 } x ? x : null;      // a recording in one piece has nothing to choose
        var listens = recording is not null && (chapters.Length == 0 || (choice ? t.Listens : copy?.Listens == true));
        if (chapters.Length == 0 && recording is null) return null;
        var text = copy is { Listens: true } ? Copies(t).FirstOrDefault(c => c is { Here: true, Listens: false }) : copy;
        var side = choice && recording is not null && chapters.Length > 0
            ? new Capsule("title.tab.chapters", new NavLink(t.Href(listen: false), "title.read", !listens, Ic.Book), new NavLink(t.Href(listen: true), "title.listen", listens, Ic.Headphones)) : null;
        return new PanelPart(listens ? "title.chapters_recording" : "title.tab.chapters", new PanelCard(listens ? TitleAudiobook.Rows(t, recording!) : Rows(t, chapters, text))) { Note = listens ? TitleAudiobook.Far(t, recording!) : Read(t, chapters), Side = side };
    }

    /// <summary>The books of the series in one row (its arrows need its own heading), with the way to the tab that has them all.</summary>
    private static MediaRow? SeriesRow(TitleBody t) => t.SeriesTitles.Count < 2 ? null
        : new MediaRow([.. t.SeriesTitles.Select(x => TitleShelf.Card(x, t.Texts, t.Profile, t.Href()))]) { Size = t.Size, Title = t.Work.FranchiseName, AllHref = t.Href(TitleBody.Series) };

    public static IComponent[] Overview(TitleBody t) => t.Draft["buch"] switch { 'b' => WhereIAm(t), 'c' => Choose(t), _ => AllInOne(t) };

    // A: the editions first, then the chapters with the facts beside them
    private static IComponent[] AllInOne(TitleBody t)
    {
        var chapters = Chapters(t); var facts = new FactGroups(TitleOverview.Facts(t)) { Look = FactGroupsLook.Sheet }; var first = Copies(t).FirstOrDefault(x => x.Here);
        var parts = new List<IComponent>(3);
        if (t.BookEditions.Count > 0) parts.Add(new PanelPart("title.edition", Editions(t)));
        if (ChapterPart(t, first, chapters) is { } list) parts.Add(new PanelCols([list], [new PanelPart("title.about_book", facts)])); else parts.Add(new FactGroups(TitleOverview.Facts(t)));
        return [.. parts];
    }

    // B: where I am, large, with the chapters around that place; the facts as plates; the rest in tabs
    private static IComponent[] WhereIAm(TitleBody t)
    {
        var copies = Copies(t); var reads = Reading(t, copies.FirstOrDefault(x => x is { Here: true, Listens: false })); var listens = Hearing(t, copies.FirstOrDefault(x => x is { Here: true, Listens: true })); var parts = new List<IComponent>(3);
        if (reads is not null && listens is not null) parts.Add(new PanelCols([reads], [listens]) { Even = true });
        else if ((reads ?? listens) is { } one) parts.Add(one);
        else if (t.BookEditions.Count > 0) parts.Add(new PanelPart("title.edition", Editions(t)));
        parts.Add(new FactGroups(TitleOverview.Facts(t)));
        if (SeriesRow(t) is { } series) parts.Add(series);
        return [.. parts];
    }

    // the half for reading: the chapter one is in, how far, the chapters round it
    private static PanelPart? Reading(TitleBody t, Copy? copy)
    {
        var chapters = Chapters(t); var place = Place(chapters);
        if (copy is null) return null;
        if (chapters.Length == 0) return new PanelPart("title.read", new PanelCard(new PanelHead(Format(t, copy), null, null, Key(t, copy, true)) { Progress = copy.Percent is { } share ? (Far(t, copy)!, share) : null }));
        var from = Math.Clamp(place - 1, 0, Math.Max(0, chapters.Length - 4)); var now = place >= 0 ? chapters[place] : chapters[0];
        var name = MediaCards.UnitText(t.Texts, WorkUnitType.Chapter, now.Number, null) + (string.IsNullOrWhiteSpace(now.Title) ? "" : " \u00b7 " + now.Title);
        var far = Math.Clamp(t.Work.ProgressPercent, 0, 100);
        var head = new PanelHead(name, Format(t, copy) + (copy.Edition.LanguageCode is { } code ? " \u00b7 " + TitleHead.Language(t.Texts, code) : ""), null, Key(t, copy, true))
        { Progress = place >= 0 ? (MediaCards.Fill(t.Texts, "title.book_far", far, chapters.Count(x => x.IsCompleted), chapters.Length), far) : null };
        return new PanelPart("title.read", new PanelCard(head, Rows(t, chapters, copy, from, 4))) { MoreHref = t.Href(TitleBody.Chapters, listen: false), MoreKey = "title.chapters_all" };
    }

    // the half for listening: the recording's own chapter, its narrator, the chapters round it
    private static PanelPart? Hearing(TitleBody t, Copy? copy)
    {
        if (copy is null) return null;
        var recording = t.Recording is { Chapters.Count: > 0 } x ? x : null; var place = recording is null ? -1 : TitleAudiobook.Place(recording.Chapters, recording.Audiobook.PositionMs);
        var now = recording?.Chapters[Math.Max(0, place)];
        var name = now is null ? Format(t, copy) : MediaCards.UnitText(t.Texts, WorkUnitType.Chapter, now.Number, null) + (string.IsNullOrWhiteSpace(now.Title) ? "" : " \u00b7 " + now.Title);
        var narrator = copy.Audio is { } audio && TitleAudiobook.Narrators(audio) is { } names ? MediaCards.Fill(t.Texts, "title.read_by", names) : null;
        var head = new PanelHead(name, string.Join(" \u00b7 ", new[] { Format(t, copy), narrator }.OfType<string>()), null, Key(t, copy, true))
        { Progress = copy.Percent is { } share ? (Far(t, copy)! + (recording is null || MediaCards.LeftText(t.Texts, recording.Audiobook.PositionMs, recording.Audiobook.TotalDurationMs) is not { } left ? "" : " \u00b7 " + left), share) : null };
        return new PanelPart("title.listen", recording is null ? new PanelCard(head) : new PanelCard(head, TitleAudiobook.Rows(t, recording, Math.Clamp(place - 1, 0, Math.Max(0, recording.Chapters.Count - 4)), 4))) { MoreHref = t.Href(TitleBody.Chapters, listen: true), MoreKey = "title.chapters_all" };
    }

    // C: choose an edition at the left, see it at the right
    private static IComponent[] Choose(TitleBody t)
    {
        var copies = Copies(t); var chapters = Chapters(t);
        if (copies.Length == 0) return AllInOne(t);
        var chosen = copies.FirstOrDefault(x => x.Edition.Id == t.ChosenEdition) ?? copies[0];
        var choices = copies.Select(x => new TakeChoice(t.Href(edition: x.Edition.Id), Format(t, x), x == chosen)
        {
            Image = MediaCards.Image(t.Work.PosterUrl, 250), Sources = MediaCards.Sources(t.Work.PosterUrl, 250), KindIcon = Icon(x), Sub = Language(t, x), Missing = !x.Here,
            Note = x.Here ? Far(t, x) ?? MediaCards.Plain(t.Texts, "title.here_now") : MediaCards.Plain(t.Texts, "title.unit.missing"),
        }).ToArray();
        var shown = new List<IComponent> { new TakeGrid(new TakeCard(Format(t, chosen))
        {
            Image = MediaCards.Image(t.Work.PosterUrl, 500), Sources = MediaCards.Sources(t.Work.PosterUrl, 500), KindIcon = Icon(chosen), Sub = Language(t, chosen), Lines = Lines(t, chosen), Availability = chosen.Here ? MediaAvailability.Have : MediaAvailability.Missing,
            Progress = chosen.Percent, ProgressText = Far(t, chosen), Key = Key(t, chosen, chosen.Here),
        }) };
        if (chosen.Here && ChapterPart(t, chosen, chapters, choice: false) is { } list) shown.Add(list);
        return [new TakePicker("title.edition", choices, [.. shown]) { Under = new FactGroups(TitleOverview.Facts(t)) { Look = FactGroupsLook.Sheet } }];
    }

    public static IComponent[] ChaptersTab(TitleBody t) => ChapterPart(t, Copies(t).FirstOrDefault(x => x.Here), Chapters(t)) is { } part ? [part] : [new EmptyState(Ic.Book, "title.no_units") { Compact = true }];

    public static IComponent[] EditionsTab(TitleBody t) => t.BookEditions.Count == 0 ? [new EmptyState(Ic.Book, "title.no_units") { Compact = true }] : [Editions(t)];
}

/// <summary>The request of a book: as e-book, as audiobook or both (base's dialog over the title's page). Every place that asks for a book leads here, with the form it stands for chosen already.</summary>
[Page(Start + "{id}" + End, Base.Service.Permissions.Session, MaxBody = 2048), Budget(Calls = 3, Trips = 40)]
public sealed class TitleBookRequestPage(BaseSessionBridge bridge, ReadWorkV1 read, ReadAuthenticationV1 authentication, CreateRequestV1 create) : Page
{
    private const string Start = TitlePage.Path, End = "/book-request", Field = "want";

    private long _id;
    private string _title = "";
    private BookWantType _want = BookWantType.Ebook;

    public static string AddressOf(long id, BookWantType want = BookWantType.Ebook) => Start + id.ToString(CultureInfo.InvariantCulture) + End + (want == BookWantType.Ebook ? "" : "?" + Field + "=" + Word(want));

    private static string Word(BookWantType want) => want.ToString().ToLowerInvariant();

    private static BookWantType? Read(string? word) => Enum.GetValues<BookWantType>().Cast<BookWantType?>().FirstOrDefault(x => Word(x!.Value) == word);

    public override async ValueTask Load(PageContext c)
    {
        if (!TitlePage.TryId(c.Route("id"), out _id)) { c.Fail(Error.NotFound("title_not_found", "No such title.")); return; }
        _want = Read(c.Query(Field)) ?? BookWantType.Ebook;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            var work = await read.ExecuteAsync<WorkDetailsV1>(new WorkParametersV1(_id), c.Ct);
            if (work.MediaTypeId != MediaType.Book) c.Fail(Error.NotFound("title_not_found", "No such book."));
            _title = work.CanonicalTitle;
        }
        catch (Exception e) when (e is KeyNotFoundException or SecurityException) { c.Fail(Error.NotFound("title_not_found", "No such title.")); }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!TitlePage.TryId(c.Route("id"), out var id)) return PageResult.Fail(Error.NotFound("title_not_found", "No such title."));
        if (Read(form.Get(Field)) is not { } want) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", new Dictionary<string, string> { [Field] = "required" }));
        var back = TitlePage.AddressOf(id);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct);
            if (who.UiLocaleId is not { } locale) return PageResult.Fail(Error.Forbidden("no_account"));
            var made = await create.ExecuteAsync<CreateRequestResultV1>(new CreateRequestParametersV1(id), new CreateRequestDataV1(locale, bookWantTypeId: want), c.Ct);
            return PageResult.Redirect(back, "request.sent", null, new HintAction(TitleRequest.UndoAddress(id, made.Id, back), "request.undo", Post: true));
        }
        catch (DataValidationException e) when (e.Code is "request_limit" or "request_media_blocked") { return PageResult.Redirect(back, "request.refused." + e.Code); }
        catch (DataValidationException) { return PageResult.Redirect(back, "title.hint.request_none"); }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("title_not_found", "No such title.")); }
        catch (SecurityException) { return PageResult.Redirect(back, "request.refused.off"); }
        catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }
    }

    public override void Define(PageBody page)
    {
        var form = Form;
        page.Title("title.book_request").AddDialog(new FormDialog<object>("title.book_request", AddressOf(_id), TitlePage.AddressOf(_id), new object(), _ =>
        [
            new El(Tag.P, new Text(_title)).Class("hint"),
            new FormSegmented(Field, "title.book_want", form, [new Choice(Word(BookWantType.Ebook), "title.format.ebook", Ic.Book), new Choice(Word(BookWantType.Audiobook), "title.format.audiobook", Ic.Headphones), new Choice(Word(BookWantType.Both), "title.book_want.both", Ic.Layers)], Word(_want)),
        ]) { SubmitKey = "title.request", SubmitIcon = Ic.Plus });
    }
}
