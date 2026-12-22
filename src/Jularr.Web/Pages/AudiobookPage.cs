using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Listening.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Listening.V1;
using Jularr.Backend.Service.User.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// One audiobook for a person (<c>/audiobooks/{id}</c>, the id of the recording): the head with the cover, the tabs Chapters, Editions and Details (on a wide screen the editions stand beside the chapters) and the chapter in play.
/// Everything is read by the backend services as the account the base person maps to. The page works without script (tabs and links); playing is the bar's script (<see cref="Components.ListenPlayer"/>), which turns the play key and the chapter lines on.
/// </summary>
// the recording with its chapters, the editions of the book, the book itself and what there is of it to read
[Budget(Calls = 5, Trips = 16)]
[Page(Path + "{id}", Permissions.Session)]
public sealed class AudiobookPage(BaseSessionBridge bridge, ReadAudiobookV1 readAudiobook, ReadWorkAudiobooksV1 readEditions, ReadWorkV1 readWork, ReadWorkAvailabilityV1 readAvailability) : Page
{
    public const string Path = "/audiobooks/";

    private const int CoverWidth = 500;

    private AudiobookDetailV1? _detail;
    private IReadOnlyList<AudiobookV1> _editions = [];
    private WorkDetailsV1? _work;
    private long? _readAsset;
    private bool _off;
    private string _tab = "chapters";

    public override async ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) { c.Fail(NotFound()); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _tab = c.Query("tab") is "editions" or "details" ? c.Query("tab")! : "chapters";
        try
        {
            _detail = await readAudiobook.ExecuteAsync<AudiobookDetailV1>(new MediaAssetParametersV1(id), c.Ct);
            var workId = _detail.Book.WorkId;
            _editions = [.. await readEditions.ExecuteAsync<BaseDataList<AudiobookV1>>(new WorkParametersV1(workId), c.Ct)];
            _work = await readWork.ExecuteAsync<WorkDetailsV1>(new WorkParametersV1(workId), c.Ct);
            var files = await readAvailability.ExecuteAsync<PageResult<WorkAvailabilityV1>>(new ReadWorkAvailabilityParametersV1(workId, 1, 100), c.Ct);
            // books and comics open in the reader
            _readAsset = files.Items.FirstOrDefault(file => file.IsAvailable && file.MediaAssetTypeId is MediaAssetType.Ebook or MediaAssetType.Comic)?.Id;
        }
        catch (KeyNotFoundException) { c.Fail(NotFound()); }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_access")); }
        catch (SecurityException) { _off = true; }
    }

    private static Error NotFound() => Error.NotFound("audiobook_not_found", "No such audiobook.");

    public override void Define(PageBody page)
    {
        if (_off) { page.Title("listen.title"); page.Add(new EmptyState(Ic.Alert, "listen.off", "listen.off_text")); return; }
        if (_detail is not { } detail) { page.Title("listen.title"); return; }
        var id = detail.Audiobook.MediaAssetId.ToString(CultureInfo.InvariantCulture);
        page.TitleOf(detail.Audiobook.Title);
        page.WithoutHead();
        page.Add(Head(detail, id));
        page.Add(new Compose(static (ref Html h) => { h.Open(Tag.Template); h.Set(Attr.Id, "listen-mark"); Icon.Write(ref h, Ic.Headphones); h.Close(Tag.Template); }));
        page.Add(new Tabs("listen.tabs",
            new NavLink(Path + id, "listen.tab.chapters", _tab == "chapters"),
            new NavLink(Path + id + "?tab=editions", "listen.tab.editions", _tab == "editions"),
            new NavLink(Path + id + "?tab=details", "listen.tab.details", _tab == "details")));
        switch (_tab)
        {
            case "editions": page.Add(Editions(detail)); break;
            case "details": page.Add(Details(detail)); break;
            default: page.Add(new MainSide([Chapters(detail)], [new Compose((ref Html h) =>
            {
                h.Open(Tag.Div); h.Class("listen-beside"u8);
                h.Open(Tag.H2); h.Class("ct"u8); h.T("listen.tab.editions"); h.Close(Tag.H2);
                Editions(detail).Write(ref h);
                h.Close(Tag.Div);
            })])); break;
        }
    }

    // ---- the head ----

    private IComponent Head(AudiobookDetailV1 detail, string id) => new Compose((ref Html h) =>
    {
        var book = detail.Audiobook;
        var tags = new List<string> { h.Plain(book.Format == EditionFormat.AudioPlay ? "listen.kind.play" : "listen.kind.book") };
        // a phone keeps one line: kind, language and length; year and genre are for a wide screen
        var wide = new List<string>();
        if ((book.ReleaseYear ?? _work?.ReleaseYear) is { } year) wide.Add(year.ToString(CultureInfo.InvariantCulture));
        if (_work?.Genres?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) is [var genre, ..]) wide.Add(genre);
        tags.AddRange(wide);
        if (LanguageLabel.Name(book.LanguageCode) is { } language) tags.Add(language);
        if (book.TotalDurationMs is { } total) tags.Add(Length(ref h, total));

        var authors = string.Join(", ", detail.Book.Authors);
        var readBy = book.Narrators.Count > 0 ? h.Plain("listen.read_by").Replace("{names}", Narrators(book), StringComparison.Ordinal) : null;

        var at = CurrentChapter(detail);
        var play = book.PositionMs is > 0 && !book.IsCompleted && at >= 0
            ? new LinkButton("#listen", "listen.resume", ButtonKind.Primary) { IconName = Ic.Play, Words = [("n", detail.Chapters[at].Number.ToString(CultureInfo.InvariantCulture))], Data = [("data-listen", id)], Size = ButtonSize.Large }
            : new LinkButton("#listen", "listen.start", ButtonKind.Primary) { IconName = Ic.Play, Data = [("data-listen", id)], Size = ButtonSize.Large };
        var actions = new List<IComponent> { play };
        if (_readAsset is { } asset) actions.Add(new LinkButton("/Read/" + asset.ToString(CultureInfo.InvariantCulture), "listen.read", ButtonKind.Neutral) { IconName = Ic.Book, Size = ButtonSize.Large, Rel = "external" });

        new CoverHead(Cover(book.CoverUrl), book.Title) { BackHref = AudiobooksPage.Path, Sub = authors, SubWide = readBy is null ? null : authors.Length > 0 ? " · " + readBy : readBy, Tags = tags, WideTags = wide, Text = _work?.Overview, Actions = actions }.Write(ref h);
    });

    // ---- the chapters ----

    private static IComponent Chapters(AudiobookDetailV1 detail) => new Compose((ref Html h) =>
    {
        if (detail.Chapters.Count == 0) { new EmptyState(Ic.List, "listen.no_chapters", "listen.no_chapters_text").Write(ref h); return; }
        var id = detail.Audiobook.MediaAssetId.ToString(CultureInfo.InvariantCulture);
        var at = CurrentChapter(detail);
        var position = detail.Audiobook.PositionMs ?? 0;
        var tracks = new List<Track>(detail.Chapters.Count);
        for (var i = 0; i < detail.Chapters.Count; i++)
        {
            var chapter = detail.Chapters[i];
            var end = chapter.DurationMs is { } length ? chapter.StartMs + length : i + 1 < detail.Chapters.Count ? detail.Chapters[i + 1].StartMs : detail.Audiobook.TotalDurationMs;
            var current = i == at && position > 0 && !detail.Audiobook.IsCompleted;
            var time = current && end is { } stop ? h.Plain("listen.left").Replace("{time}", Clock(stop - position), StringComparison.Ordinal)
                : end is { } to ? Clock(to - chapter.StartMs) : "";
            tracks.Add(new Track(chapter.Number, chapter.Title ?? h.Plain("listen.chapter").Replace("{n}", chapter.Number.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal), time)
            {
                State = current ? TrackState.Current : detail.Audiobook.IsCompleted || end is { } done && done <= position ? TrackState.Heard : TrackState.None,
                Data = [("data-listen", id), ("data-at", chapter.StartMs.ToString(CultureInfo.InvariantCulture))],
            });
        }
        new TrackList("listen.tab.chapters", tracks).Write(ref h);
    });

    /// <summary>The chapter the place is in: the last one that starts at or before it; -1 without chapters.</summary>
    internal static int CurrentChapter(AudiobookDetailV1 detail)
    {
        var position = detail.Audiobook.IsCompleted ? 0 : detail.Audiobook.PositionMs ?? 0;
        var found = detail.Chapters.Count == 0 ? -1 : 0;
        for (var i = 0; i < detail.Chapters.Count; i++)
            if (detail.Chapters[i].StartMs <= position) found = i;
        return found;
    }

    // ---- the editions and the details ----

    private IComponent Editions(AudiobookDetailV1 detail) => new Compose((ref Html list) =>
    {
        list.Open(Tag.Div); list.Class("listen-editions"u8);
        EditionRows(detail).Write(ref list);
        list.Close(Tag.Div);
    });

    private IComponent EditionRows(AudiobookDetailV1 detail) => new RowList(_editions.Select(edition => (IComponent)new Compose((ref Html h) =>
    {
        var name = edition.Narrators.Count > 0 ? Narrators(edition) : edition.EditionName ?? edition.Title;
        var line = new List<string>();
        if (LanguageLabel.Name(edition.LanguageCode) is { } language) line.Add(language);
        if (edition.TotalDurationMs is { } total) line.Add(Length(ref h, total));
        var current = edition.MediaAssetId == detail.Audiobook.MediaAssetId;
        new ListRow(new Avatar(name) { Size = AvatarSize.Head, Square = true, Image = Cover(edition.CoverUrl) }, new Plain(name), new Plain(string.Join(" · ", line)),
            current ? [new Compose((ref Html w) => { Icon.Write(ref w, Ic.Check); w.Open(Tag.Span); w.Class("sr-only"u8); w.T("listen.edition_current"); w.Close(Tag.Span); })] : [])
        {
            Href = Path + edition.MediaAssetId.ToString(CultureInfo.InvariantCulture),
        }.Write(ref h);
    })));

    private IComponent Details(AudiobookDetailV1 detail) => new Compose((ref Html h) =>
    {
        var book = detail.Audiobook;
        if (_work?.Overview is { Length: > 0 } overview) new MoreText(overview, 6).Write(ref h);
        var facts = new List<(string, IComponent)>();
        if (detail.Book.Authors.Count > 0) facts.Add(("listen.fact.author", new Plain(string.Join(", ", detail.Book.Authors))));
        if (book.Narrators.Count > 0) facts.Add(("listen.fact.narrator", new Plain(Narrators(book))));
        if (detail.Book.SeriesName is { } series) facts.Add(("listen.fact.series", new Plain(detail.Book.SeriesPosition is { } n ? series + " · " + n.ToString("0.##", CultureInfo.InvariantCulture) : series)));
        if (book.Publisher is { } publisher) facts.Add(("listen.fact.publisher", new Plain(publisher)));
        if ((book.ReleaseYear ?? _work?.ReleaseYear) is { } year) facts.Add(("listen.fact.year", new Plain(year.ToString(CultureInfo.InvariantCulture))));
        if (LanguageLabel.Name(book.LanguageCode) is { } language) facts.Add(("listen.fact.language", new Plain(language)));
        if (book.TotalDurationMs is { } total) facts.Add(("listen.fact.length", new Plain(Length(ref h, total))));
        if (_work?.Genres is { Length: > 0 } genres) facts.Add(("listen.fact.genre", new Plain(genres)));
        new Facts([.. facts]).Write(ref h);
    });

    private sealed class Plain(string text) : IComponent
    {
        public void Write(ref Html h) => h.Text(text);
    }

    private static string Narrators(AudiobookV1 book) =>
        string.Join(", ", book.Narrators.Select(narrator => narrator.Figure is { } figure ? narrator.Name + " (" + figure + ")" : narrator.Name));

    /// <summary>A cover only from this host's own address (the page's images are 'self' only), at the width the pages use.</summary>
    internal static string? Cover(string? url) =>
        url is { } own && own.StartsWith("/api/v1/", StringComparison.Ordinal) ? own + (own.Contains('?') ? "&w=" : "?w=") + CoverWidth.ToString(CultureInfo.InvariantCulture) : null;

    private static string Length(ref Html h, long milliseconds)
    {
        var minutes = Math.Max(1, milliseconds / 60000);
        return h.Plain(minutes < 60 ? "listen.minutes" : "listen.hours")
            .Replace("{h}", (minutes / 60).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{m}", (minutes % 60).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    /// <summary>29:46 or 1:02:03.</summary>
    public static string Clock(long milliseconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, milliseconds / 1000));
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : time.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }
}
