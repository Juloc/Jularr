using Base.Ui;

namespace Jularr.Web.Pages.Preview;

/// <summary>
/// Preview (throwaway) of the Discover start page on base, built only from base parts: the medium is the menu place, one row of lists (chips),
/// the base filter bar, sort as a split button with a direction button, tiles or list, and "Für dich" as hero carousel and rows. Made-up data.
/// </summary>
public abstract class DiscoverBase : Page
{
    protected string Kind = "alles", List = "fuer-dich", Sort = "empfohlen", Dir = "down", View = "kacheln", Q = "";
    protected PreviewFilter F = new();
    protected int? Size;
    internal string KindKey => Kind;
    internal PreviewWork[] All => Shown;
    protected PreviewWork[] Shown = [];

    public override ValueTask Load(PageContext c)
    {
        Kind = KindOf(c);
        List = c.Query("list") ?? "fuer-dich";
        Sort = c.Query("sort") ?? "empfohlen";
        Dir = c.Query("dir") == "up" ? "up" : "down";
        View = c.Query("view") == "liste" ? "liste" : "kacheln";
        Q = c.Query("q") ?? ""; Size = MediaView.ReadSize(c.Query("size"));
        F = PreviewFilter.Read(c);
        var all = PreviewCatalog.Of(Kind).Where(w => (Q.Length == 0 || w.Title.Contains(Q, StringComparison.OrdinalIgnoreCase)) && F.Matches(w));
        all = List switch { "trend" => all.OrderByDescending(w => w.Year * 10 + w.Rating), "top" => all.OrderByDescending(w => w.Rating), "neu" => all.OrderByDescending(w => w.Year), _ => all };
        Func<PreviewWork, IComparable> key = Sort switch { "beliebt" => w => w.Rating * 7 + (w.State is "have" or "part" ? 3 : 0) + (w.Id * 13 % 10) / 10.0, "hinzu" => w => w.Id, "bewertung" => w => w.Rating, "erscheinung" => w => w.Year, "titel" => w => w.Title, "laenge" => w => w.Units, _ => w => 0 };
        if (Sort != "empfohlen") all = Dir == "up" ? all.OrderBy(key) : all.OrderByDescending(key);
        Shown = [.. all];
        return ValueTask.CompletedTask;
    }

    protected abstract string KindOf(PageContext c);


    protected string Path => Kind == "alles" ? "/discover" : "/discover/" + Kind;

    /// <summary>The address with one value changed (the others kept).</summary>
    protected string With(string name, string? value)
    {
        var pairs = new List<(string, string)>();
        void Add(string n, string v, string neutral) { if (n != name && v.Length > 0 && v != neutral) pairs.Add((n, v)); }
        Add("list", List, "fuer-dich"); Add("sort", Sort, "empfohlen"); Add("dir", Dir, "down"); Add("view", View, "kacheln"); Add("q", Q, ""); Add("size", Size?.ToString() ?? "", "");
        foreach (var p in F.Pairs(name)) pairs.Add(p);
        if (value is not null) pairs.Add((name, value));
        return Path + (pairs.Count == 0 ? "" : "?" + string.Join('&', pairs.Select(p => p.Item1 + "=" + Uri.EscapeDataString(p.Item2))));
    }

    private (string Key, string Word)[] Lists() => Kind switch
    {
        "anime" => [("fuer-dich", "Für dich"), ("saison", "Diese Saison"), ("trend", "Im Trend"), ("top", "Top 100"), ("naechste", "Nächste Saison")],
        "manga" => [("fuer-dich", "Für dich"), ("trend", "Im Trend"), ("top", "Top 100"), ("manhwa", "Manhwa"), ("neu", "Neu")],
        "musik" => [("fuer-dich", "Für dich"), ("trend", "Im Trend"), ("neu", "Neu")],
        _ => [("fuer-dich", "Für dich"), ("trend", "Im Trend"), ("top", "Top 100"), ("neu", "Neu")],
    };

    public override void Define(PageBody page)
    {
        HereAddress = With("p", null); Mixed = Kind == "alles";
        var word = PreviewCatalog.Kinds.First(k => k.Key == Kind).Word;
        page.TitleOf(word);
        HiddenHead(page, word);
        page.TopBarSlot(new MediaSwitch(word, [.. PreviewCatalog.Kinds.Select(k => MenuItem.Link(null, k.Key == "alles" ? "/discover" : "/discover/" + k.Key, current: k.Key == Kind, text: k.Key == "alles" ? "Alles" : k.Word))]));
        page.Place(Path);

        // base's media list bar: search, the lists as one track, filter, sort, direction, view; one row on a wide screen
        var active = F.Active;
        var fields = new[] { ("empfohlen", "preview.sort.empfohlen"), ("beliebt", "preview.sort.beliebt"), ("bewertung", "preview.sort.bewertung"), ("erscheinung", "preview.sort.erscheinung"), ("hinzu", "preview.sort.seit"), ("titel", "preview.sort.titel"), ("laenge", "preview.sort.laenge") };
        var current = fields.First(f => f.Item1 == Sort);
        page.Add(new MediaListBar(Path, "preview.lists", [.. Lists().Select(l => new NavLink(With("list", l.Key), "preview.list." + l.Key, List == l.Key, l.Key == "trend" ? "flame" : null))])
        {
            TopBarSearch = true, Query = Q.Length > 0 ? Q : null,
            Keep = [.. new[] { ("list", List), ("sort", Sort), ("dir", Dir), ("view", View), ("size", Size?.ToString() ?? "") }.Where(k => k.Item2.Length > 0 && k.Item2 is not ("fuer-dich" or "empfohlen" or "down" or "kacheln"))],
            FilterHref = FilterSheet.Opener("filter"), FilterCount = active,
            SortFields = [.. fields.Select(f => new MediaSortField(f.Item2, With("sort", f.Item1), f.Item1 == Sort))],
            DirectionHref = With("dir", Dir == "down" ? "up" : "down"), Descending = Dir == "down",
            View = new MediaView(View == "liste" ? MediaViewMode.List : MediaViewMode.Tiles, Size, With("view", "kacheln"), With("view", "liste")),
        });

        // the filter sheet: groups of chips and number ranges, a GET form, so the choice lands in the address
        (string, string)[] keep = [.. new[] { ("list", List), ("sort", Sort), ("dir", Dir), ("view", View), ("size", Size?.ToString() ?? ""), ("q", Q) }.Where(k => k.Item2.Length > 0 && k.Item2 is not ("fuer-dich" or "empfohlen" or "down" or "kacheln"))];
        page.Add(new FilterSheet("filter", "preview.filter", Path)
        {
            TitleText = "Filter · " + word, Keep = keep, ResetHref = Path, Count = Shown.Length,
            Sections = F.Sections(Path, keep, [.. PreviewCatalog.Of(Kind)], withKinds: Kind == "alles"),
        });

        if (Shown.Length == 0) { page.Add(new EmptyState(Ic.Search, "preview.empty", "preview.empty_text")); return; }

        // the search in "Alles": the hits grouped by medium, each row leading to that medium's page with the same search
        if (Q.Length > 0 && Kind == "alles" && View == "kacheln")
        {
            foreach (var k in PreviewCatalog.Kinds.Skip(1))
                if (Shown.Where(w => w.Kind == k.Key).ToArray() is { Length: > 0 } hits)
                    page.Add(new MediaRow([.. hits.Select(w => Card(w, row: "s" + k.Key + "-"))]) { Title = $"{k.Word} · {hits.Length}", AllHref = "/discover/" + k.Key + "?q=" + Uri.EscapeDataString(Q) });
            return;
        }

        if (List == "fuer-dich" && Sort == "empfohlen" && active == 0 && Q.Length == 0)
        {
            var heroes = Shown.Where(w => w.State is "have" or "part").Take(4).ToArray();
            if (heroes.Length > 0)
            {
                page.Add(new HeroCarousel("hero", [.. heroes.Select(w => new MediaHero(w.Title, "")
                {
                    Compact = true, Image = w.Backdrop, Poster = w.Poster, Rating = w.Rating.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture).Replace(".", ","),
                    Facts = [w.KindWord, w.Year.ToString(), w.Genre],
                    Primary = new LinkButton(w.Href, w.Progress > 0 ? "preview.continue" : "preview.play", true) { IconName = "play" },
                    Secondary = new LinkButton(BottomSheet.Opener("preview-" + w.Id), "preview.details", ButtonKind.Neutral),
                })]) { Seconds = 8 });
                // a short preview of each banner title in a bottom sheet (base's MediaPreview); the page itself is one tap further
                foreach (var w in heroes)
                    page.Add(new MediaPreview(w.Title, PreviewCatalog.Synopsis(w))
                    {
                        Image = w.Backdrop, KindIcon = w.Icon, Facts = [w.KindWord, w.Year.ToString(), $"{w.Units} {w.UnitWord}", w.German ? "Deutsch" : "Original"],
                        Actions = [new LinkButton(w.Href, w.Progress > 0 ? "preview.continue" : "preview.play", true) { IconName = "play" }, new LinkButton(w.Href, "preview.to_page", ButtonKind.Neutral)],
                    }.Sheet("preview-" + w.Id));
            }
            var started = Shown.Where(w => w.Progress > 0).ToArray();
            var shelves = new List<(string Title, string All, PreviewWork[] Works, bool Ranked, string Row)>();
            if (started.Length > 0) shelves.Add((Kind switch { "alles" => "Weitermachen", "manga" or "lightnovels" or "buecher" => "Weiterlesen", "musik" => "Weiterhören", "spiele" => "Weiterspielen", _ => "Weiterschauen" }, With("list", "weiter"), started, false, "weiter-"));
            shelves.Add(("Top 10 heute", With("list", "top"), [.. Shown.OrderByDescending(w => w.Rating).Take(10)], true, "top-"));
            if (Shown.Where(w => w.Id % 4 == 0).ToArray() is { Length: > 0 } liked) shelves.Add(("Merkliste", "/favorites", [.. liked.Take(10)], false, "merk-"));
            shelves.Add(("Zuletzt hinzugefügt", With("list", "neu"), [.. Shown.Reverse().Take(10)], false, "neu-"));
            shelves.Add(("Im Trend", With("list", "trend"), [.. Shown.OrderByDescending(w => w.Year).Take(10)], false, "trend-"));
            foreach (var s in shelves)
            {
                if (View == "liste") page.Add(new MediaItemList([.. s.Works.Take(4).Select((w, i) => Item(w, s.Ranked ? i + 1 : null, s.Row))]) { Title = s.Title, AllHref = s.All });     // the list view: each shelf as its first four (the draft)
                else page.Add(new MediaRow([.. s.Works.Select((w, i) => Card(w, s.Ranked ? i + 1 : null, s.Row))]) { Title = s.Title, AllHref = s.All });
            }
            return;
        }

        if (List == "weiter" && View != "liste")
        {
            // what the person is in the middle of, as tiles like every other list
            page.Add(new MediaRow([.. Shown.Where(w => w.Progress > 0).Select(w => Card(w, row: "weiter-"))]) { Wrap = true, Size = Size });
            return;
        }
        if (List == "weiter")
        {
            page.Add(new MediaItemList([.. Shown.Where(w => w.Progress > 0).Select(w => Item(w, row: "weiter-"))]));
            return;
        }

        if (View == "liste")
        {
            // the list: the first rows, the rest loads in place through base's Pager with a Part
            page.Add(ListPart.Rows(Shown.Take(PageSize)));
            page.Add(new Pager(Shown.Length > PageSize ? ListPart.Address(this, 1) : null) { Part = Shown.Length > PageSize ? ListPart.Address(this, 1) : null, Into = "titles" });
        }
        else
            page.Add(new MediaRow([.. Shown.Select(w => Card(w))]) { Wrap = true, Size = Size });
    }

    internal const int PageSize = 8;
    internal string Query => With("p", null)[Path.Length..];

    /// <summary>The address of the page being written (set at the start of every Define), so a card's details link and request link can lead back to it.</summary>
    [ThreadStatic] internal static string? HereAddress;
    internal static string Here => HereAddress ?? "/discover";
    /// <summary>Whether the page mixes media (Alles, Library, Favorites): the card then shows its kind as an icon; inside one medium it shows none.</summary>
    [ThreadStatic] internal static bool Mixed;

    /// <summary>The person's own languages on a card (at most two): sound as a flag, subtitles only as a flag with the CC mark. Made up from the row.</summary>
    internal static LanguageFlag[] Flags(PreviewWork w)
    {
        var ours = w.State is "have" or "part";
        if (w.Reading) return [new LanguageFlag(w.German ? "de" : "en")];
        var list = new List<LanguageFlag>();
        if (w.German) list.Add(new LanguageFlag("de"));
        else if (ours) list.Add(new LanguageFlag("de", Audio: false));
        list.Add(w.Kind == "anime" ? new LanguageFlag("en", Audio: false) : new LanguageFlag("en"));
        return [.. list.Take(2)];
    }

    internal static string Details(PreviewWork w) => w.Href + "?from=" + Uri.EscapeDataString(Here);
    /// <summary>A requestable title nobody asked for yet (the mock keeps the requests in memory).</summary>
    internal static bool Asking(PreviewWork w) => w.State == "ask" && !PreviewCatalog.Asked.Contains(w.Id);

    /// <summary>The unit and the rest on the cover of a started title: "S1 · F5 · noch 15 Min." (episodes), "noch 40 Min." (a film), "Band 16" or "57 %".</summary>
    internal static string? Said(PreviewWork w)
    {
        if (w.Progress == 0) return null;
        var left = w.Minutes - w.Minutes * w.Progress / 100;
        if (w.Series) return (w.Spot.Length > 0 ? w.Spot + " · " : "") + $"noch {left} Min.";
        if (w.Kind == "filme") return $"noch {left} Min.";
        return w.Spot.Length > 0 ? w.Spot : w.Progress + " %";
    }

    /// <summary>A list page draws no title row: the page is named for screen readers by a hidden h1 (the pattern of base's ListPage with HeadHidden).</summary>
    internal static void HiddenHead(PageBody page, string name) => page.WithoutHead().Add(new El(Tag.H1, new Text(name)).Class("sr-only"));

    internal static string StateWord(PreviewWork w) => w.State switch { "have" => "Da", "part" => "Teilweise da", "ask" => "Anfragbar", "req" => "Angefragt", "load" => "Lädt · 40 %", _ => "Nicht zu finden" };

    internal static MediaAvailability Availability(PreviewWork w) => w.State switch
    {
        "have" => MediaAvailability.Have, "part" => MediaAvailability.Partial, "load" => MediaAvailability.Downloading,
        "req" => w.Id % 2 == 0 ? MediaAvailability.Searching : MediaAvailability.Requested,     // the mock: half of the requests are being searched
        "ask" => PreviewCatalog.Asked.Contains(w.Id) ? MediaAvailability.Requested : MediaAvailability.Requestable, _ => MediaAvailability.Missing,
    };

    /// <summary>The share that is there (partly there) or loaded (downloading); the mock makes it up from the id.</summary>
    internal static int? Percent(PreviewWork w) => w.State switch { "part" => 30 + w.Id * 7 % 50, "load" => 20 + w.Id * 13 % 70, _ => null };

    internal static string RequestHref(PreviewWork w, string at) => "/request/" + w.Id + "?back=" + Uri.EscapeDataString(Here) + "&at=" + at;

    /// <summary>base's list item for a title (the list view): cover, title, info line, description, state and language tags, progress on its own line, the main key, the heart.</summary>
    internal static MediaItem Item(PreviewWork w, int? rank = null, string row = "") => new(w.Title, Details(w))
    {
        Id = row + "i" + w.Id, Rank = rank,
        Image = w.Poster, Kind = w.KindWord, KindIcon = w.Icon, KindAsIcon = Mixed, Year = w.Year.ToString(), Genre = w.Genre,
        Rating = w.Rating.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture).Replace(".", ","),
        Text = PreviewCatalog.Synopsis(w),
        Availability = Availability(w), AvailabilityPercent = Percent(w), Languages = Flags(w), Facts = [w.Kind == "filme" ? $"{w.Minutes} Min." : $"{w.Units} {w.UnitWord}"],
        Progress = w.Progress > 0 ? w.Progress : null, ProgressText = Said(w),
        Primary = Asking(w) ? new LinkButton(RequestHref(w, row + "i" + w.Id), "preview.request", true) { IconName = "plus" }
            : w.State is "have" or "part" ? new LinkButton(w.Href, w.Reading ? (w.Progress > 0 ? "preview.continue_read" : "preview.read") : (w.Progress > 0 ? "preview.continue" : "preview.play"), true) { IconName = w.Reading ? "book" : "play" }
            : null,
        Heart = new MediaHeart(w.Href, w.Id % 4 == 0),
    };

    /// <summary>base's media card in its two-part form: the cover plays (or requests), the pill under it leads to the details.</summary>
    internal static MediaCard Card(PreviewWork w, int? rank = null, string row = "") => new(w.Title, Details(w))
    {
        Id = row + "t" + w.Id,
        Rank = rank,
        Image = w.Poster, Kind = Mixed ? w.KindWord : null, KindAsIcon = Mixed, Year = w.Year.ToString(), KindIcon = w.Icon, Genre = w.Genre, Languages = Flags(w),
        Availability = Availability(w),
        AvailabilityPercent = Percent(w),
        CoverHref = Asking(w) ? "/request/" + w.Id + "?back=" + Uri.EscapeDataString(Here) + "&at=" + row + "t" + w.Id : w.Href, CoverKey = Asking(w) ? "media.cover.request" : "media.cover.play",
        Overlay = Said(w),
        OverlayIcon = w.Reading ? "book" : "play",
        Progress = w.Progress > 0 ? w.Progress : null,
        Heart = new MediaHeart(w.Href, w.Id % 4 == 0),
    };
}

/// <summary>The next rows of the list view, for base's Pager (it answers one list with the rows and the next pager).</summary>
[Part("/discover-rows", Base.Service.Permissions.Session)]
public sealed class ListPart : Part
{
    private readonly DiscoverKindPreview _r = new();
    private int _page;

    public override async ValueTask Load(PageContext c) { await _r.Load(c); _page = Math.Max(1, c.QueryInt("p") ?? 1); }

    public override IComponent Define()
    {
        DiscoverBase.Mixed = _r.KindKey == "alles"; DiscoverBase.HereAddress = (_r.KindKey == "alles" ? "/discover" : "/discover/" + _r.KindKey) + _r.Query;
        var rows = _r.All.Skip(_page * DiscoverBase.PageSize).Take(DiscoverBase.PageSize);
        var more = _r.All.Length > (_page + 1) * DiscoverBase.PageSize;
        return new El(Tag.Ul, [.. Items(rows), more ? new Pager(Address(_r, _page + 1)) { Part = Address(_r, _page + 1), Into = "titles" } : new Text("")]).Class("media-items");
    }

    internal static string Address(DiscoverBase d, int page) => "/discover-rows" + (d.Query.Length > 0 ? d.Query + "&" : "?") + "kind=" + d.KindKey + "&p=" + page;

    internal static IComponent Rows(IEnumerable<PreviewWork> works) => new El(Tag.Ul, Items(works)).Class("media-items").Set(Attr.Id, "titles");

    /// <summary>base's list row for a title: the poster as the lead, the title, "kind · year · ★", the state and DE as end tags, the progress as a meter under the text; the whole row is one link.</summary>
    private static IComponent[] Items(IEnumerable<PreviewWork> works) => [.. works.Select(w => (IComponent)new El(Tag.Li, DiscoverBase.Item(w)))];
}

[Page("/discover", Base.Service.Permissions.Session)]
public sealed class DiscoverPreview : DiscoverBase
{
    protected override string KindOf(PageContext c) => "alles";
}

[Page("/discover/{kind}", Base.Service.Permissions.Session)]
public sealed class DiscoverKindPreview : DiscoverBase
{
    protected override string KindOf(PageContext c) => (c.Route("kind") ?? c.Query("kind")) is { } k && PreviewCatalog.Kinds.Any(x => x.Key == k) ? k : "alles";
}

/// <summary>The request of a title from its cover "+": the mock marks it as requested (in memory) and goes back to the page the person came from.</summary>
[Page("/request/{id}", Base.Service.Permissions.Session)]
public sealed class RequestPreview : Page
{
    public override ValueTask Load(PageContext c)
    {
        if (int.TryParse(c.Route("id"), out var id) && PreviewCatalog.Find(id) is not null) PreviewCatalog.Asked.Add(id);
        var at = c.Query("at") is { Length: > 0 } a && a.All(ch => char.IsLetterOrDigit(ch) || ch == '-') ? "#" + a : "";
        c.Redirect(PreviewCatalog.LocalOrDefault(c.Query("back"), "/discover") + at);
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page) { }
}
