using Base.Ui;

namespace Jularr.Web.Pages.Preview;

/// <summary>
/// Preview (throwaway) of the "Meins" pages on base: Bibliothek, Favoriten, Meine Anfragen and Kalender. Each uses the same media list bar as Discover
/// (search, one row of lists, filter, sort, direction, view) and the same cards, so the user pages read as one app. Real titles, made-up states.
/// </summary>
public abstract class MineBase : Page
{
    protected int? Size;
    protected string Tab = "", Sort = "", Dir = "down", View = "kacheln", Q = "";
    protected PreviewWork[] Shown = [];
    protected PreviewFilter F = new("kind");
    /// <summary>Whether the page offers the medium as a filter (Bibliothek, Favoriten): nine media do not fit the list row, so the lists are the states and the medium is a filter group.</summary>
    protected virtual bool KindFilter => false;

    protected abstract string Path { get; }
    protected abstract string TitleWord { get; }
    protected abstract (string Key, string TextKey)[] Tabs { get; }
    protected abstract (string Key, string TextKey)[] Sorts { get; }
    protected abstract IEnumerable<PreviewWork> Source(string tab);
    protected virtual IComparable SortKey(PreviewWork w) => Sort switch { "titel" => w.Title, "erscheinung" => w.Year, "bewertung" => w.Rating, _ => w.Id };

    public override ValueTask Load(PageContext c)
    {
        Tab = c.Query("list") is { } t && Tabs.Any(x => x.Key == t) ? t : Tabs[0].Key;
        Sort = c.Query("sort") is { } s && Sorts.Any(x => x.Key == s) ? s : Sorts[0].Key;
        Dir = c.Query("dir") == "up" ? "up" : "down";
        View = c.Query("view") == "liste" ? "liste" : "kacheln";
        Q = c.Query("q") ?? ""; Size = MediaView.ReadSize(c.Query("size"));
        F = PreviewFilter.Read(c, "kind");
        var all = Source(Tab).Where(w => (Q.Length == 0 || w.Title.Contains(Q, StringComparison.OrdinalIgnoreCase)) && F.Matches(w));
        Shown = [.. Dir == "up" ? all.OrderBy(SortKey) : all.OrderByDescending(SortKey)];
        return ValueTask.CompletedTask;
    }

    protected string With(string name, string? value)
    {
        var pairs = new List<(string, string)>();
        void Add(string n, string v, string neutral) { if (n != name && v.Length > 0 && v != neutral) pairs.Add((n, v)); }
        Add("list", Tab, Tabs[0].Key); Add("sort", Sort, Sorts[0].Key); Add("dir", Dir, "down"); Add("view", View, "kacheln"); Add("q", Q, ""); Add("size", Size?.ToString() ?? "", "");
        foreach (var p in F.Pairs(name)) pairs.Add(p);
        if (value is not null) pairs.Add((name, value));
        return Path + (pairs.Count == 0 ? "" : "?" + string.Join('&', pairs.Select(p => p.Item1 + "=" + Uri.EscapeDataString(p.Item2))));
    }

    /// <summary>The same bar as Discover: search, the lists, sort with its direction, the view; no filter where the lists already are the filter.</summary>
    protected void Bar(PageBody page, bool views = true)
    {
        var current = Sorts.First(f => f.Key == Sort);
        page.Add(new MediaListBar(Path, "preview.lists", [.. Tabs.Select(t => new NavLink(With("list", t.Key), t.TextKey, Tab == t.Key))])
        {
            TopBarSearch = views, Query = Q.Length > 0 ? Q : null,
            Keep = Keep,
            FilterHref = KindFilter ? FilterSheet.Opener("filter") : null, FilterCount = F.Active,
            SortFields = [.. Sorts.Select(f => new MediaSortField(f.TextKey, With("sort", f.Key), f.Key == Sort))],
            DirectionHref = With("dir", Dir == "down" ? "up" : "down"), Descending = Dir == "down",
            View = views ? new MediaView(View == "liste" ? MediaViewMode.List : MediaViewMode.Tiles, Size, With("view", "kacheln"), With("view", "liste")) : null,
        });
        if (KindFilter)
            page.Add(new FilterSheet("filter", "preview.filter", Path)
            {
                TitleText = "Filter · " + TitleWord, Keep = Keep, ResetHref = Path, Count = Shown.Length,
                Sections = F.Sections(Path, Keep, [.. Source(Tab)], withKinds: true),
            });
    }

    private (string, string)[] Keep => [.. new[] { ("list", Tab), ("sort", Sort), ("dir", Dir), ("view", View), ("q", Q), ("size", Size?.ToString() ?? "") }.Where(k => k.Item2.Length > 0 && k.Item2 != Tabs[0].Key && k.Item2 != Sorts[0].Key && k.Item2 is not ("down" or "kacheln"))];

    protected void Titles(PageBody page, IEnumerable<PreviewWork> works)
    {
        if (View == "liste") page.Add(ListPart.Rows(works));
        else page.Add(new MediaRow([.. works.Select(w => DiscoverBase.Card(w))]) { Wrap = true, Size = Size });
    }

}

/// <summary>Bibliothek: what we have (and what the person started), per medium as the lists; "Weitermachen" first, then everything as tiles or a list.</summary>
[Page("/library", Base.Service.Permissions.Session)]
public sealed class LibraryPreview : MineBase
{
    protected override string Path => "/library";
    protected override string TitleWord => "Bibliothek";
    protected override bool KindFilter => true;
    protected override (string, string)[] Tabs => [("alles", "preview.lib.all"), ("weiter", "preview.lib.started"), ("neu", "preview.lib.new"), ("fertig", "preview.lib.done")];
    protected override (string, string)[] Sorts => [("zuletzt", "preview.sort.zuletzt"), ("hinzu", "preview.sort.hinzu"), ("titel", "preview.sort.titel"), ("erscheinung", "preview.sort.erscheinung")];
    protected override IComparable SortKey(PreviewWork w) => Sort switch { "zuletzt" => w.Progress * 1000 - w.Id, "hinzu" => -w.Id, _ => base.SortKey(w) };
    private static bool Ours(PreviewWork w) => w.State is "have" or "part";
    protected override IEnumerable<PreviewWork> Source(string tab) => PreviewCatalog.Works.Where(Ours).Where(w => tab switch { "weiter" => w.Progress > 0, "neu" => w.Progress == 0 && w.Id % 3 != 0, "fertig" => w.Progress == 0 && w.Id % 3 == 0, _ => true });

    public override void Define(PageBody page)
    {
        DiscoverBase.HereAddress = With("", null); DiscoverBase.Mixed = true;
        page.TitleOf(TitleWord);
        DiscoverBase.HiddenHead(page, TitleWord);
        page.Place(Path);
        Bar(page);
        if (Shown.Length == 0) { page.Add(new EmptyState(Ic.Archive, "preview.lib.empty", "preview.lib.empty_text", "/discover", "preview.to_discover", Ic.Search)); return; }
        var started = Shown.Where(w => w.Progress > 0).ToArray();
        if (started.Length > 0 && Q.Length == 0 && View == "kacheln" && Tab == "alles")
            page.Add(new MediaRow([.. started.Select(w => DiscoverBase.Card(w, row: "weiter-"))]) { Title = "Weitermachen" });
        if (View == "kacheln") page.Add(new MediaRow([.. Shown.Select(w => DiscoverBase.Card(w))]) { Wrap = true, Size = Size, Title = started.Length > 0 && Q.Length == 0 && Tab == "alles" ? $"Alles · {Shown.Length}" : null });
        else Titles(page, Shown);
    }
}

/// <summary>Favoriten: the titles with a heart, per medium as the lists.</summary>
[Page("/favorites", Base.Service.Permissions.Session)]
public sealed class FavoritesPreview : MineBase
{
    protected override string Path => "/favorites";
    protected override string TitleWord => "Favoriten";
    protected override bool KindFilter => true;
    protected override (string, string)[] Tabs => [("alles", "preview.lib.all"), ("da", "preview.fav.have"), ("anfragbar", "preview.fav.ask")];
    protected override (string, string)[] Sorts => [("hinzu", "preview.sort.hinzu"), ("titel", "preview.sort.titel"), ("erscheinung", "preview.sort.erscheinung"), ("bewertung", "preview.sort.bewertung")];
    protected override IComparable SortKey(PreviewWork w) => Sort == "hinzu" ? -w.Id : base.SortKey(w);
    private static bool Liked(PreviewWork w) => w.Id % 4 == 0;
    protected override IEnumerable<PreviewWork> Source(string tab) => PreviewCatalog.Works.Where(Liked).Where(w => tab switch { "da" => w.State is "have" or "part", "anfragbar" => w.State == "ask", _ => true });

    public override void Define(PageBody page)
    {
        DiscoverBase.HereAddress = With("", null); DiscoverBase.Mixed = true;
        page.TitleOf(TitleWord);
        DiscoverBase.HiddenHead(page, TitleWord);
        page.Place(Path);
        Bar(page);
        if (Shown.Length == 0) { page.Add(new EmptyState("heart", "preview.fav.empty", "preview.fav.empty_text", "/discover", "preview.to_discover", Ic.Search)); return; }
        Titles(page, Shown);
    }
}

/// <summary>Meine Anfragen: one row per request with its state in words, the download as a meter, and the one action it has (zurückziehen, ansehen).</summary>
[Page("/requests", Base.Service.Permissions.Session)]
public sealed class RequestsPreview : MineBase
{
    protected override string Path => "/requests";
    protected override string TitleWord => "Meine Anfragen";
    protected override (string, string)[] Tabs => [("offen", "preview.req.open"), ("da", "preview.req.done"), ("alle", "preview.req.all")];
    protected override (string, string)[] Sorts => [("neu", "preview.sort.angefragt"), ("titel", "preview.sort.titel")];
    protected override IComparable SortKey(PreviewWork w) => Sort == "neu" ? -Days(w) : base.SortKey(w);
    private static bool Asked(PreviewWork w) => w.State is "req" or "load" || (w.State == "have" && w.Id % 5 == 0);
    internal static int Days(PreviewWork w) => 1 + w.Id % 9;
    protected override IEnumerable<PreviewWork> Source(string tab) => PreviewCatalog.Works.Where(Asked).Where(w => tab switch { "offen" => w.State is "req" or "load", "da" => w.State == "have", _ => true });

    public override void Define(PageBody page)
    {
        DiscoverBase.HereAddress = With("", null); DiscoverBase.Mixed = true;
        page.TitleOf(TitleWord);
        DiscoverBase.HiddenHead(page, TitleWord);
        page.Place(Path);
        Bar(page, views: false);
        if (Shown.Length == 0) { page.Add(new EmptyState(Ic.Inbox, "preview.req.empty", "preview.req.empty_text", "/discover", "preview.to_discover", Ic.Search)); return; }
        page.Add(new El(Tag.Ul, [.. Shown.Select(w => (IComponent)new ListRow(new AppLead(w.Title) { Image = w.Poster }, new Text(w.Title),
            new Text($"{w.KindWord} · {w.Year} · angefragt vor {Days(w)} {(Days(w) == 1 ? "Tag" : "Tagen")}"),
            [new El(Tag.Span, new Text(w.State switch { "req" => "Wartet", "load" => "Lädt · 40 %", _ => "Da" })).Class(w.State switch { "req" => "badge wait", "load" => "badge info", _ => "badge ok" })])
        {
            Href = DiscoverBase.Details(w),
            Extra = w.State == "load" ? [new Meter(40, 100) { Bare = true }] : null,
        })]).Class("list"));
    }
}

/// <summary>Kalender: the week as a strip (a dot per release), then the releases by day as base's day list; "Meine Titel" or everything.</summary>
[Page("/calendar", Base.Service.Permissions.Session)]
public sealed class CalendarPreview : MineBase
{
    private sealed record Release(PreviewWork W, DateOnly Day, string Unit, string Time);
    private Release[] _rel = [];
    private DateOnly _today, _day;

    protected override string Path => "/calendar";
    protected override string TitleWord => "Kalender";
    protected override (string, string)[] Tabs => [("meine", "preview.cal.mine"), ("alle", "preview.cal.all")];
    protected override (string, string)[] Sorts => [("datum", "preview.sort.datum"), ("titel", "preview.sort.titel")];
    protected override IEnumerable<PreviewWork> Source(string tab) => PreviewCatalog.Works.Where(w => tab == "alle" || w.State is "have" or "part" or "req" or "load" || w.Id % 4 == 0);

    public override async ValueTask Load(PageContext c)
    {
        await base.Load(c);
        _today = DateOnly.FromDateTime(TimeProvider.System.GetLocalNow().DateTime);
        _day = DateOnly.TryParse(c.Query("day"), System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : _today;
        // weekly episodes for series and anime on their own weekday, single dates for the rest
        var list = new List<Release>();
        foreach (var w in Shown)
        {
            if (w.Series)
                for (var week = 0; week < 3; week++)
                {
                    var day = _today.AddDays((w.Id * 3 % 7) + 7 * week);
                    var ep = Math.Max(1, w.Progress / 10) + week + 1;
                    list.Add(new Release(w, day, $"S1 · F{ep}", $"{17 + w.Id % 6}:{(w.Id % 2 == 0 ? "00" : "30")}"));
                }
            else if (w.Year >= 2025)
                list.Add(new Release(w, _today.AddDays(w.Id % 20), w.Reading ? $"Band {w.Units + 1}" : w.Kind == "filme" ? "Kinostart" : "Erscheint", ""));
        }
        _rel = [.. (Sort == "titel" ? list.OrderBy(r => r.Day).ThenBy(r => r.W.Title) : list.OrderBy(r => r.Day).ThenBy(r => r.Time)).Where(r => r.Day >= _day)];
    }

    public override void Define(PageBody page)
    {
        DiscoverBase.HereAddress = With("", null); DiscoverBase.Mixed = true;
        page.TitleOf(TitleWord);
        DiscoverBase.HiddenHead(page, TitleWord);
        page.Place(Path);
        Bar(page, views: false);
        var monday = _today.AddDays(-(((int)_today.DayOfWeek + 6) % 7));
        page.Add(new WeekStrip("preview.cal.week", [.. Enumerable.Range(0, 7).Select(i => monday.AddDays(i)).Select(d =>
            new StripDay(DayHeadOf(d, _today), _rel.Count(r => r.Day == d), d == _day, With("day", d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))))]));
        page.Add(new DayList<Release>(_rel, r => r.Day, "preview.calendar", (ref Html h, Release r) => h.Text(r.W.Title))
        {
            Today = _today,
            Sub = (ref Html h, Release r) => h.Text(r.W.KindWord + " · " + r.Unit + (r.Time.Length > 0 ? " · " + r.Time : "") + (r.W.German ? " · DE" : "")),
            Lead = (ref Html h, Release r) => new AppLead(r.W.Title) { Image = r.W.Poster }.Write(ref h),
            Amount = (ref Html h, Release r) => new El(Tag.Span, new Text(r.W.State is "have" or "part" ? "Kommt" : r.W.State is "req" or "load" ? "Angefragt" : "Anfragbar")).Class(r.W.State is "have" or "part" ? "badge ok" : r.W.State is "req" or "load" ? "badge wait" : "badge info").Write(ref h),
            Link = (ref Html h, Release r) => h.Set(Attr.Href, r.W.Href),
            Square = true,
            Empty = new EmptyState(Ic.Calendar, "preview.cal.empty", "preview.cal.empty_text"),
        });
    }

    private static DayHead DayHeadOf(DateOnly d, DateOnly today) => new(((int)d.DayOfWeek + 6) % 7 + 1, d.Day, d == today);
}
