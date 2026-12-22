using Base.Core;
using Base.Ui;

namespace Jularr.Web.Pages.Preview;

/// <summary>
/// Preview (throwaway) of the details page on base, only base parts: the media hero as head (title, synopsis, main buttons), the tags as badges,
/// how much is watched as a meter, every action as a written button, one row of tabs (chips), the episodes as episode cards that open where the
/// person was, the AniList box, the languages and the facts, and similar titles as a media row. Made-up data.
/// </summary>
[Page("/title/{id}", Base.Service.Permissions.Session)]
public sealed class TitlePreview : Page
{
    private PreviewWork? _w;
    private string _tab = "over", _from = "/discover", _view = "tiles";
    private int _season = 1, _ani;
    /// <summary>The units tab first when the title has units and some of them are ours; else the overview (owner, 22 Dec: a title we lack opens on Übersicht).</summary>
    private string DefaultTab => (_w!.Series || _w.Kind == "musik" || (_w.Reading && _w.Kind != "buecher")) && _w.State is "have" or "part" ? "units" : "over";

    public override ValueTask Load(PageContext c)
    {
        _w = int.TryParse(c.Route("id"), out var id) ? PreviewCatalog.Find(id) : null;
        if (_w is null) { c.Fail(Error.NotFound("title")); return ValueTask.CompletedTask; }
        _tab = c.Query("tab") is { } tab && tab != "facts" ? tab : DefaultTab;
        _view = c.Query("view") == "list" ? "list" : "tiles";
        _from = PreviewCatalog.LocalOrDefault(c.Query("from"), "/discover");
        var spot = Spot(_w);
        _season = c.QueryInt("season") ?? (spot is not null && _w.Series ? (spot.Index - 1) / 12 + 1 : 1);
        _ani = Math.Clamp(c.QueryInt("ani") ?? Math.Max(0, (spot?.Index ?? 1) - 1 - (_w.Id % 3 == 1 ? 2 : 0)), 0, _w.Units);
        return ValueTask.CompletedTask;
    }

    /// <summary>A tag with words from the data, in the kit's badge classes (Badge takes text keys only: a gap for base).</summary>
    private static IComponent Pill(string text, string kind) => new El(Tag.Span, new Text(text)).Class(kind == "neutral" ? "badge no" : "badge " + kind);

    private sealed record Where(int Season, int Episode, int Index, int At, int Left);

    private static Where? Spot(PreviewWork w)
    {
        if (w.Progress == 0) return null;
        var m = System.Text.RegularExpressions.Regex.Match(w.Spot, @"S(\d+)\s*·\s*F(\d+)");
        var s = m.Success ? int.Parse(m.Groups[1].Value) : 1;
        var e = m.Success ? int.Parse(m.Groups[2].Value) : int.TryParse(System.Text.RegularExpressions.Regex.Match(w.Spot, @"\d+").Value, out var n) ? n : 1;
        var index = w.Series ? Math.Min(w.Units, (s - 1) * 12 + e) : e;
        var at = w.Minutes * w.Progress / 100;
        return new Where(s, e, index, at, w.Minutes - at);
    }

    private string Href(string? tab = null, int? season = null, int? ani = null, string? view = null)
    {
        var q = new List<string>();
        if ((tab ?? _tab) != DefaultTab) q.Add("tab=" + (tab ?? _tab));
        if ((view ?? _view) == "list") q.Add("view=list");
        if (_from != "/discover") q.Add("from=" + Uri.EscapeDataString(_from));
        if (season is { } s) q.Add("season=" + s);
        if (ani is { } a) q.Add("ani=" + a);
        return _w!.Href + (q.Count == 0 ? "" : "?" + string.Join('&', q));
    }

    public override void Define(PageBody page)
    {
        var w = _w!;
        var spot = Spot(w);
        DiscoverBase.Mixed = true; DiscoverBase.HereAddress = Href();
        page.TitleOf(w.Title);
        page.WithoutHead();     // the banner is the head: the title stands once
        page.Place("/discover/" + w.Kind);

        // the head: base's media hero (the words beside the picture, not on it) with the main button and one more
        var play = w.State is "have" or "part";
        page.Add(new MediaHero(w.Title, PreviewCatalog.Synopsis(w))
        {
            Image = w.Backdrop, Poster = w.Poster, Back = _from, ShortOnPhone = true,
            Tags = [.. Tags(w)],
            Progress = spot is null ? null : new MediaHeroProgress(
                w.Series ? $"{spot.Index - 1} von {w.Units} Folgen gesehen" : $"{w.Progress} % {(w.Reading ? "gelesen" : "gesehen")}",
                w.Series ? $"Weiter bei S{spot.Season} F{spot.Episode} „{PreviewCatalog.EpisodeTitles[(spot.Episode - 1) % 12]}“ · noch {spot.Left} Min."
                    : w.Reading ? $"Weiter bei {w.Spot}" : $"Weiter bei {Clock(spot.At)} · noch {spot.Left} Min.",
                w.Series ? (w.Units == 0 ? 0 : (spot.Index - 1) * 100 / w.Units) : w.Progress),
            Primary = play ? (spot is null ? new LinkButton(w.Href, w.Reading ? "preview.read" : "preview.play", true) { IconName = w.Reading ? "book" : "play" }
                    : new LinkButton(w.Href, w.Reading ? (w.Spot.Length > 0 ? "preview.continue_read_at" : "preview.continue_read") : w.Series || w.Spot.Length > 0 ? "preview.continue_at" : "preview.continue", true) { IconName = w.Reading ? "book" : "play", Words = [("unit", w.Series ? $"S{spot.Season} F{spot.Episode}" : w.Spot)] })
                : w.State == "ask" ? new LinkButton(w.Href, "preview.request", true) { IconName = Ic.Plus } : null,
            Secondary = spot is not null ? new LinkButton(w.Href, "preview.from_start", ButtonKind.Neutral) { IconName = Ic.Refresh } : null,
            More = [.. MoreButtons(w, play)],
        });

        // the tags (kind, year, genre, size, the state) are the hero's facts line, the AniList rating its star

        // every action as a written button (no "…"): base's MediaHero.More, set on the head above
        // one row of tabs
        var unitTab = w.Series ? "Folgen" : w.Kind == "musik" ? "Titel" : w.Reading && w.Kind != "buecher" ? "Bände" : "";
        var tabs = new List<Chip>();
        if (unitTab.Length > 0) tabs.Add(new Chip(Href("units"), null, _tab == "units", Text: $"{unitTab} {w.Units}"));
        tabs.Add(new Chip(Href("over"), null, _tab == "over", Text: "Übersicht"));
        tabs.Add(new Chip(Href("like"), null, _tab == "like", Text: "Ähnliches"));
        if (OnAniList(w)) tabs.Add(new Chip(Href("anilist"), null, _tab == "anilist", Text: "AniList"));     // the AniList box in its own tab (owner, 22 Dec: not over the episodes)
        page.Add(new Chips("preview.tabs", [.. tabs]));

        if (_tab == "over") page.Add(new El(Tag.Div, Languages(w), Short(w)).Class("duo"));
        if (_tab == "units" && unitTab.Length > 0) page.Add(Units(w, spot));
        if (_tab == "anilist" && OnAniList(w)) page.Add(AniList(w, spot));
        if (_tab is "over" or "like")
            page.Add(new MediaRow([.. PreviewCatalog.Works.Where(o => o.Id != w.Id && (o.Kind == w.Kind || o.Genre == w.Genre)).Take(10).Select(o => DiscoverBase.Card(o, row: "like-"))]) { Title = "Ähnliches" });
    }

    /// <summary>The size in words: a film's length ("1 Std. 41 Min."), else the count of its units ("25 Folgen").</summary>
    private static string Size(PreviewWork w) => w.Kind != "filme" ? $"{w.Units} {w.UnitWord}"
        : w.Minutes >= 60 ? $"{w.Minutes / 60} Std." + (w.Minutes % 60 > 0 ? $" {w.Minutes % 60} Min." : "") : $"{w.Minutes} Min.";

    /// <summary>A place in a film as a clock ("0:57").</summary>
    private static string Clock(int minutes) => $"{minutes / 60}:{minutes % 60:00}";

    /// <summary>AniList knows anime, manga and light novels.</summary>
    private static bool OnAniList(PreviewWork w) => w.Kind is "anime" or "manga" or "lightnovels";

    /// <summary>The title's page on AniList (the mock searches by title; the real page has the AniList id).</summary>
    private static string AniListHref(PreviewWork w) => $"https://anilist.co/search/{(w.Kind == "anime" ? "anime" : "manga")}?search={Uri.EscapeDataString(w.Title)}";

    /// <summary>The hero's tags: kind, year, genre, size, AniList rating, the state with its dot, and German where ours is.</summary>
    private static IEnumerable<MediaTag> Tags(PreviewWork w)
    {
        var have = w.State == "have" ? w.Units : w.State == "part" ? w.Units * 2 / 3 : 0;
        yield return new MediaTag(w.KindWord);
        yield return new MediaTag(w.Year.ToString());
        yield return new MediaTag(w.Genre);
        yield return new MediaTag(Size(w));
        yield return new MediaTag(w.Rating.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture).Replace(".", ","), "AniList", Ic.Star, Href: OnAniList(w) ? AniListHref(w) : null);     // the link to the title on AniList
        yield return w.State switch
        {
            "have" or "part" when w.Series || (w.Reading && w.Kind != "buecher") => new MediaTag($"Bei uns {have} von {w.Units}", Dot: w.State == "have" ? MediaDot.Ok : MediaDot.Warn),
            "have" => new MediaTag("Bei uns", Dot: MediaDot.Ok),
            "part" => new MediaTag("Teilweise da", Dot: MediaDot.Warn),
            "ask" => new MediaTag("Anfragbar", Dot: MediaDot.Info),
            "req" or "load" => new MediaTag(DiscoverBase.StateWord(w), Dot: MediaDot.Accent),
            _ => new MediaTag(DiscoverBase.StateWord(w), Dot: MediaDot.Quiet),
        };
        if (w.German) yield return new MediaTag("Deutsch");
    }

    private static IEnumerable<LinkButton> MoreButtons(PreviewWork w, bool play)
    {
        if (w.Series || w.Kind == "filme") yield return new LinkButton(w.Href, "preview.trailer", ButtonKind.Neutral) { IconName = Ic.Video };
        yield return new LinkButton(w.Href, w.Id % 4 == 0 ? "preview.liked" : "preview.like", ButtonKind.Neutral) { IconName = "heart" };
        if (play) yield return new LinkButton(w.Href, w.Reading ? "preview.all_read" : "preview.all_seen", ButtonKind.Neutral) { IconName = Ic.Check };
        if (w.State == "part") yield return new LinkButton(w.Href, "preview.request_missing", ButtonKind.Neutral) { IconName = Ic.Plus };
        if (w.State == "req") yield return new LinkButton(w.Href, "preview.unrequest", ButtonKind.Neutral) { IconName = Ic.X };
        if (w.State == "none") yield return new LinkButton(w.Href, "preview.remind", ButtonKind.Neutral) { IconName = "bell" };
    }

    /// <summary>"Sprache": Ton and Untertitel as chips, a tick on what we have (the others are shown as there but not ours).</summary>
    private static IComponent Languages(PreviewWork w)
    {
        var have = w.State is "have" or "part";
        Chip Lang(string word, bool ours) => new("/title/" + w.Id, null, ours, Text: word, IconName: ours ? Ic.Check : null, Disabled: !ours);
        IComponent Line(string label, params Chip[] langs) => new ListRow(null, new Text(label), null, new Chips("preview.languages", langs) { Wrap = true });
        var rows = w.Reading
            ? new[] { Line("Ausgabe", Lang("Deutsch", have && w.German), Lang("Englisch", true)) }
            : w.Kind is "musik" or "spiele" ? [] : new[] { Line("Ton", Lang("Deutsch", have && w.German), Lang(w.Kind == "anime" ? "Japanisch" : "Englisch", have)), Line("Untertitel", Lang("Deutsch", have), Lang("Englisch", have)) };
        return new Card("preview.languages", new RowList(rows));
    }

    /// <summary>"Kurz": the facts grid; values the catalogue row has not are made up from it.</summary>
    private static IComponent Short(PreviewWork w)
    {
        var have = w.State is "have" or "part";
        var origin = w.Kind == "anime" ? "Japan" : w.Kind == "manga" && w.Id % 2 == 0 ? "Südkorea" : w.German ? "Deutschland" : "USA";
        var source = w.Kind == "anime" ? (w.Id % 3 == 0 ? "Light Novel" : w.Id % 3 == 1 ? "Manga" : "Original") : w.Kind is "filme" or "serien" ? "Original" : "–";
        var format = w.Kind switch { "anime" or "serien" => "TV", "filme" => "Kino", "manga" => "Taschenbuch", "lightnovels" or "buecher" => "Buch", "musik" => "Album", _ => "Digital" };
        var quality = !have ? "–" : w.Kind is "anime" or "serien" or "filme" ? (w.Id % 2 == 0 ? "1080p" : "720p") : w.Kind is "musik" ? "FLAC" : "EPUB";
        return new Card("preview.short", new Facts(
            ("preview.fact.released", new Text(w.Year.ToString())),
            ("preview.fact.status", new Text(w.Year >= 2026 ? "Läuft" : "Abgeschlossen")),
            (w.Kind == "filme" ? "preview.fact.length" : "preview.fact.size", new Text(Size(w))),
            ("preview.fact.origin", new Text(origin)),
            ("preview.fact.source", new Text(source)),
            ("preview.fact.format", new Text(format)),
            ("preview.fact.rating", new Text("★ " + w.Rating.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture).Replace(".", ","))),
            ("preview.fact.quality", new Text(quality))) { TwoColumns = true });
    }

    private IComponent AniList(PreviewWork w, Where? spot)
    {
        var ours = Math.Max(0, (spot?.Index ?? 1) - 1);
        var diff = _ani != ours;
        var auto = w.Id % 2 == 0;
        var unit = w.Series ? "Folgen" : w.UnitWord;
        var parts = new List<IComponent>
        {
            new El(Tag.P, new Text($"AniList · {_ani} von {w.Units} {unit} · " + (auto ? "gleicht automatisch ab · zuletzt vor 2 Std." : "kein automatischer Abgleich · zuletzt vor 3 Tagen"))),
        };
        if (diff) parts.Add(new Notice(NoticeKind.Info, new Text($"Jularr: {ours} · AniList: {_ani}")));
        parts.Add(new El(Tag.Div,
            new LinkButton(Href(ani: ours), "preview.ani_sync", ButtonKind.Neutral) { IconName = Ic.Refresh },
            diff ? new LinkButton(Href(ani: ours), "preview.ani_push", ButtonKind.Neutral) { IconName = Ic.Right } : new Text(""),
            new Text(w.Series ? "Gesehen bis Folge" : "Gelesen bis Band"),
            new LinkButton(Href(ani: Math.Max(0, _ani - 1)), "preview.ani_minus", ButtonKind.Neutral) { IconName = Ic.Minus, IconOnly = true },
            new El(Tag.Strong, new Text(_ani.ToString())),
            new LinkButton(Href(ani: Math.Min(w.Units, _ani + 1)), "preview.ani_plus", ButtonKind.Neutral) { IconName = Ic.Plus, IconOnly = true },
            new LinkButton(Href(), auto ? "preview.ani_auto_on" : "preview.ani_auto_off", ButtonKind.Neutral) { IconName = auto ? Ic.Check : null }).Class("cluster"));
        parts.Add(new El(Tag.P, new LinkButton(AniListHref(w), "preview.ani_open", ButtonKind.Quiet) { IconName = "external" }));
        return new Card(null, [.. parts]);
    }

    private static string Day(DateOnly day) => $"{day.Day}. {(new[] { "Jan.", "Feb.", "März", "Apr.", "Mai", "Juni", "Juli", "Aug.", "Sep.", "Okt.", "Nov.", "Dez." })[day.Month - 1]} {day.Year}";

    /// <summary>Made-up descriptions of the episodes (the real page has them from the catalog).</summary>
    private static readonly string[] About =
    [
        "Ein Neuanfang, den niemand erwartet hat: Zwischen alten Pflichten und einer fremden Umgebung zeigt sich schnell, wem man trauen kann.",
        "Der erste Auftrag klingt einfach. Doch am Zielort wartet jemand, der längst über alles Bescheid weiß, und der Rückweg ist versperrt.",
        "Eine Nachricht trifft ein, die es nicht geben dürfte. Während die einen nach dem Absender suchen, packen die anderen schon ihre Sachen.",
        "Kurz und still: ein Abend, ein Gespräch, eine Entscheidung.",
    ];

    private IComponent Units(PreviewWork w, Where? spot)
    {
        var have = w.State == "have" ? w.Units : w.State == "part" ? w.Units * 2 / 3 : 0;
        var done = spot is null ? 0 : spot.Index - 1;
        var seasons = w.Series ? Math.Max(1, (w.Units + 11) / 12) : 1;
        var per = w.Series ? 12 : w.Units;
        var from = (_season - 1) * per + 1;
        var rows = Enumerable.Range(from, Math.Max(0, Math.Min(per, w.Units - from + 1))).Select(i =>
        {
            var now = spot is not null && i == spot.Index;
            var number = i - from + 1;
            var label = w.Series ? $"Folge {number}" : w.Kind == "musik" ? "Titel " + i : "Band " + i;
            var title = w.Series ? PreviewCatalog.EpisodeTitles[(i - from) % 12] : "";
            return new EpisodeCard(label, title)
            {
                Image = w.Series ? w.Backdrop : w.Poster,
                Facts = i > have ? (w.Series ? $"{w.Minutes} Min. · nicht bei uns" : "Nicht bei uns") : w.Series ? $"{w.Minutes} Min." : null,
                State = i > have ? EpisodeState.Missing : i <= done ? EpisodeState.Seen : EpisodeState.New,
                Progress = now ? w.Progress : null,
                HereText = !(now && spot is not null) ? null : w.Reading ? $"{w.Progress} % gelesen" : _view == "list" ? $"Hier warst du · noch {spot.Left} Min." : $"Noch {spot.Left} Min.",
                Summary = w.Series ? About[(i - from) % About.Length] : null,
                Aired = w.Series ? Day(new DateOnly(w.Year, 1, 8).AddDays(7 * (i - 1))) : null,
                ResumeAt = now && spot is not null ? $"{spot.At}:00" : null,
                PlayHref = i <= have ? w.Href : null,
                SeenPost = i <= have ? new EpisodeSeen(w.Href, ("unit", i.ToString())) : null,
            };
        }).ToArray();
        var body = new List<IComponent>();
        // the head of the list: the seasons at the left, the view (Kacheln | Liste, owner 22 Dec) at the right
        var view = new Chips("preview.view", new Chip(Href("units", _season, view: "tiles"), null, _view == "tiles", Text: "Kacheln", IconName: "grid"),
            new Chip(Href("units", _season, view: "list"), null, _view == "list", Text: "Liste", IconName: Ic.List));
        var covers = w.Reading;     // volumes as upright covers (owner, 22 Dec): one form, no switch
        var seasonChips = seasons > 1 ? new Chips("preview.seasons", [.. Enumerable.Range(1, seasons).Select(s => new Chip(Href("units", s), null, _season == s, Text: "Staffel " + s))]) : null;
        if (seasonChips is not null || !covers) body.Add(new El(Tag.Div, seasonChips ?? (IComponent)new Text(""), covers ? new Text("") : view).Class("cluster between"));
        body.Add(new EpisodeGrid(rows) { Layout = _view == "list" ? EpisodeLayout.List : EpisodeLayout.Tiles, Poster = covers });
        return new Card(null, new El(Tag.Div, [.. body]).Class("stack"));     // stack: a gap between the choices and the first row
    }
}
