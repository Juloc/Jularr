using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Listening.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Listening.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The audiobooks of the library (<c>/audiobooks</c>): "For you" (go on listening, new here, audio plays), all audiobooks and all audio plays, the series and the narrators; a series or a narrator opens its recordings.
/// Lists come a page at a time (<c>&amp;p=2</c>). Everything is read by the backend services as the account the base person maps to.
/// </summary>
[Budget(Calls = 3, Trips = 16)]
[Page(Path, Permissions.Session)]
public sealed class AudiobooksPage(BaseSessionBridge bridge, ReadAudiobookListV1 read, ReadAudiobookSeriesV1 readSeries, ReadAudiobookNarratorsV1 readNarrators) : Page
{
    public const string Path = "/audiobooks";

    private const int Started = 6, Shelf = 14, PageSize = 48;

    private IReadOnlyList<AudiobookListItemV1> _started = [], _list = [], _plays = [];
    private IReadOnlyList<AudiobookGroupV1> _groups = [];
    private string _tab = "";
    private long? _series, _narrator;
    private int _number = 1;
    private bool _off;
    private string _query = "", _sort = "";

    // the order's address word, its text and its value; the first is the default
    private static readonly (string Word, string Key, AudiobookListSort Order)[] Orders =
        [("title", "music.sort.title", AudiobookListSort.Title), ("newest", "music.sort.newest", AudiobookListSort.Added), ("author", "audiobooks.sort.author", AudiobookListSort.Author)];

    public override async ValueTask Load(PageContext c)
    {
        _tab = c.Query("tab") is "books" or "plays" or "series" or "narrators" ? c.Query("tab")! : "";
        _series = Id(c.Query("series"));
        _narrator = Id(c.Query("narrator"));
        _number = int.TryParse(c.Query("p"), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? Math.Clamp(number, 1, 100000) : 1;
        _query = c.Query("q")?.Trim() is { Length: <= 100 } typed ? typed : "";
        // a search from a view without one of its own is over the audiobooks
        if (_query.Length > 0 && _tab is not ("books" or "plays") && _series is null && _narrator is null) _tab = "books";
        _sort = Orders.FirstOrDefault(order => order.Word == c.Query("sort")).Word ?? Orders[0].Word;
        var sort = Orders.First(order => order.Word == _sort).Order;
        var search = _query.Length > 0 ? _query : null;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            if (_series is not null || _narrator is not null) _list = await ListAsync(new ReadAudiobookListParametersV1(_number, PageSize, query: search, narratorId: _narrator, seriesId: _series, sort: sort), c.Ct);
            else if (_tab == "books") _list = await ListAsync(new ReadAudiobookListParametersV1(_number, PageSize, EditionFormat.Audiobook, search, sort: sort), c.Ct);
            else if (_tab == "plays") _list = await ListAsync(new ReadAudiobookListParametersV1(_number, PageSize, EditionFormat.AudioPlay, search, sort: sort), c.Ct);
            else if (_tab == "series") _groups = (await readSeries.ExecuteAsync<PageResult<AudiobookGroupV1>>(new ReadAudiobookGroupsParametersV1(_number, PageSize), c.Ct)).Items;
            else if (_tab == "narrators") _groups = (await readNarrators.ExecuteAsync<PageResult<AudiobookGroupV1>>(new ReadAudiobookGroupsParametersV1(_number, PageSize), c.Ct)).Items;
            else
            {
                _started = await ListAsync(new ReadAudiobookListParametersV1(1, Started, state: AudiobookListState.Started, sort: AudiobookListSort.LastHeard), c.Ct);
                _list = await ListAsync(new ReadAudiobookListParametersV1(1, Shelf), c.Ct);
                _plays = await ListAsync(new ReadAudiobookListParametersV1(1, Shelf, EditionFormat.AudioPlay), c.Ct);
            }
        }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_access")); }
        catch (SecurityException) { _off = true; }
    }

    private async Task<IReadOnlyList<AudiobookListItemV1>> ListAsync(ReadAudiobookListParametersV1 parameters, CancellationToken ct) =>
        (await read.ExecuteAsync<PageResult<AudiobookListItemV1>>(parameters, ct)).Items;

    private static long? Id(string? value) => long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    public override void Define(PageBody page)
    {
        page.Title("audiobooks.title");
        if (_off) { page.Add(new EmptyState(Ic.Alert, "listen.off", "listen.off_text")); return; }
        var group = _series is not null || _narrator is not null;
        var ordered = _tab is "books" or "plays" || group;
        page.Add(new MediaListBar(Path, "music.tabs",
            new NavLink(Path, "music.tab.foryou", _tab.Length == 0 && !group),
            new NavLink(Path + "?tab=books", "audiobooks.title", _tab == "books"),
            new NavLink(Path + "?tab=plays", "audiobooks.plays", _tab == "plays"),
            new NavLink(Path + "?tab=series", "audiobooks.series", _tab == "series" || _series is not null),
            new NavLink(Path + "?tab=narrators", "audiobooks.narrators", _tab == "narrators" || _narrator is not null))
        {
            Query = _query,
            Keep = _series is { } series ? [("series", series.ToString(CultureInfo.InvariantCulture))] : _narrator is { } narrator ? [("narrator", narrator.ToString(CultureInfo.InvariantCulture))]
                : [("tab", _tab == "plays" ? "plays" : "books")],
            TopBarSearch = true,
            SortFields = ordered ? [.. Orders.Select(x => new MediaSortField(x.Key, Self() + "&sort=" + x.Word, x.Word == _sort))] : [],
        });
        page.Add(new Compose((ref Html h) => { h.Use("music.css"); h.Open(Tag.Div); h.Class("music-start"u8); h.Close(Tag.Div); }));
        if (_tab is "series" or "narrators" && !group)
        {
            if (_groups.Count == 0) page.Add(Nothing());
            else
            {
                page.Add(Groups());
                page.Add(new Pager(_groups.Count == PageSize ? Next() : null));
            }
        }
        else if (_tab.Length > 0 || group)
        {
            if (_list.Count == 0) page.Add(Nothing());
            else
            {
                if (group) page.Add(GroupName());
                page.Add(Books(_list, null, null, wrap: true));
                page.Add(new Pager(_list.Count == PageSize ? Next() : null));
            }
        }
        else
        {
            if (_list.Count == 0 && _started.Count == 0) { page.Add(Nothing()); return; }
            if (_started.Count > 0) page.Add(GoOn());
            if (_list.Count > 0) page.Add(Books(_list, "music.new", Path + "?tab=books", wrap: false));
            if (_plays.Count > 0) page.Add(Books(_plays, "audiobooks.plays", Path + "?tab=plays", wrap: false));
        }
    }

    private IComponent Nothing() => _number > 1
        ? new EmptyState(Ic.Headphones, "music.no_more", null, Self(), "music.first_page", Ic.Left)
        : _query.Length > 0 ? new EmptyState(Ic.Headphones, "music.no_match", "music.no_match_text", Path + "?tab=" + _tab, "music.reset", Ic.Refresh)
        : new EmptyState(Ic.Headphones, "audiobooks.none", "audiobooks.none_text");

    private string Self() => _series is { } series ? Path + "?series=" + series.ToString(CultureInfo.InvariantCulture)
        : _narrator is { } narrator ? Path + "?narrator=" + narrator.ToString(CultureInfo.InvariantCulture)
        : Path + "?tab=" + _tab;

    private string Next() => Self() + "&sort=" + _sort + (_query.Length > 0 ? "&q=" + Uri.EscapeDataString(_query) : "") + "&p=" + (_number + 1).ToString(CultureInfo.InvariantCulture);

    // the name of the series or the narrator that is shown, taken from its recordings
    private IComponent GroupName() => new Compose((ref Html h) =>
    {
        // a recording names its narrators without their ids: the one they all share
        var name = _series is not null ? _list[0].SeriesName
            : _list.Select(book => book.Narrators.Select(person => person.Name)).Aggregate((all, next) => all.Intersect(next)).ToList() is [var only] ? only : null;
        if (name is null) return;
        h.Open(Tag.H2); h.Class("music-title"u8); h.Text(name); h.Close(Tag.H2);
    });

    private static IComponent Books(IReadOnlyList<AudiobookListItemV1> books, string? titleKey, string? allHref, bool wrap) => new Compose((ref Html h) =>
    {
        h.Use("music.css");
        h.Open(Tag.Div); h.Class("music-albums"u8);
        new MediaRow([.. books.Select(book => new MediaCard(book.Title, Address(book.MediaAssetId))
        {
            Image = AudiobookPage.Cover(book.CoverUrl),
            Kind = book.Authors.Count > 0 ? string.Join(", ", book.Authors) : null,
            KindIcon = Ic.Headphones,
        })])
        { TitleKey = titleKey, AllHref = allHref, Wrap = wrap }.Write(ref h);
        h.Close(Tag.Div);
    });

    // series as square cards, narrators round like the artists; each says how many it holds
    private IComponent Groups() => new Compose((ref Html h) =>
    {
        h.Use("music.css");
        var narrators = _tab == "narrators";
        var word = narrators ? "?narrator=" : "?series=";
        var one = h.Plain("audiobooks.count_one");
        var many = h.Plain("audiobooks.count");
        h.Open(Tag.Div); h.Class(narrators ? "music-faces music-albums" : "music-albums");
        new MediaRow([.. _groups.Select(group => new MediaCard(group.Name, Path + word + group.Id.ToString(CultureInfo.InvariantCulture))
        {
            Image = AudiobookPage.Cover(group.CoverUrl),
            Kind = group.Number == 1 ? one : many.Replace("{n}", group.Number.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal),
            KindIcon = Ic.Headphones,
        })])
        { Wrap = true }.Write(ref h);
        h.Close(Tag.Div);
    });

    private IComponent GoOn() => new Compose((ref Html h) =>
    {
        h.Use("music.css");
        h.Use("listen-player.css");
        h.Open(Tag.H2); h.Class("music-title"u8); h.T("audiobooks.go_on"); h.Close(Tag.H2);
        h.Open(Tag.Ul); h.Class("music-tiles listen-go-on"u8);
        foreach (var book in _started)
        {
            var total = book.TotalDurationMs ?? 0;
            var position = book.PositionMs ?? 0;
            h.Open(Tag.Li); h.Class("card"u8);
            h.Open(Tag.A); h.Set(Attr.Href, Address(book.MediaAssetId));
            h.Open(Tag.Span); h.Class("music-pic-box music-pic"u8); Icon.Write(ref h, Ic.Headphones);
            h.Open(Tag.Img); h.Set(Attr.Src, AudiobookPage.Cover(book.CoverUrl) ?? ""); h.Set(Attr.Alt, ""); h.Set(Attr.Of("loading"), "lazy"); h.Close(Tag.Img);
            h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("music-names"u8);
            h.Open(Tag.B); h.Set(Attr.Title, book.Title); h.Text(book.Title); h.Close(Tag.B);
            h.Open(Tag.Span); h.Class("go-left"u8); h.Text(total > position ? h.Plain("audiobooks.left").Replace("{time}", Left(ref h, total - position), StringComparison.Ordinal) : ""); h.Close(Tag.Span);
            if (total > 0) new Meter((int)Math.Clamp(position * 100 / total, 0, 100), 100) { Bare = true, LabelKey = "media.progress" }.Write(ref h);
            h.Close(Tag.Span);
            h.Close(Tag.A);
            h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Class("btn bare icon-only go-play"u8); h.Set(Attr.Data("listen"), book.MediaAssetId.ToString(CultureInfo.InvariantCulture));
            h.AttrT(Attr.AriaLabel, "music.play"); h.AttrT(Attr.Title, "music.play"); Icon.Write(ref h, Ic.Play); h.Close(Tag.Button);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
    });

    private static string Address(long asset) => Path + "/" + asset.ToString(CultureInfo.InvariantCulture);

    private static string Left(ref Html h, long milliseconds)
    {
        var minutes = Math.Max(1, milliseconds / 60000);
        return h.Plain(minutes < 60 ? "listen.minutes" : "listen.hours")
            .Replace("{h}", (minutes / 60).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{m}", (minutes < 60 ? minutes : minutes % 60).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }
}
