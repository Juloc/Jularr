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
    private string _tab = "over", _from = "/discover";
    private int _season = 1, _ani = -1;
    private string _al = "ok";
    private string DefaultTab => _w!.Series || _w.Kind == "musik" || (_w.Reading && _w.Kind != "buecher") ? "units" : "over";

    public override ValueTask Load(PageContext c)
    {
        _w = int.TryParse(c.Route("id"), out var id) ? PreviewCatalog.Find(id) : null;
        if (_w is null) { c.Fail(Error.NotFound("title")); return ValueTask.CompletedTask; }
        _tab = c.Query("tab") ?? DefaultTab;
        _from = PreviewCatalog.LocalOrDefault(c.Query("from"), "/discover");
        var spot = Spot(_w);
        _season = c.QueryInt("season") ?? (spot is not null && _w.Series ? (spot.Index - 1) / 12 + 1 : 1);
        _ani = c.QueryInt("ani") ?? -1;
        _al = c.Query("al") is { } al && al.All(char.IsAsciiLetterLower) && al.Length < 10 ? al : "ok";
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

    private string Href(string? tab = null, int? season = null, int? ani = null, string? al = null)
    {
        var q = new List<string>();
        if ((tab ?? _tab) != DefaultTab) q.Add("tab=" + (tab ?? _tab));
        if (_from != "/discover") q.Add("from=" + Uri.EscapeDataString(_from));
        if (season is { } s) q.Add("season=" + s);
        if (ani is { } a) q.Add("ani=" + a);
        if ((al ?? _al) is { } st && st != "ok") q.Add("al=" + st);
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
            Image = w.Backdrop, Poster = w.Poster, Back = _from,
            Tags = [.. Tags(w)],
            Progress = spot is null ? null : new MediaHeroProgress(
                w.Series ? $"{spot.Index - 1} von {w.Units} Folgen gesehen" : $"{w.Progress} % {(w.Reading ? "gelesen" : "gesehen")}",
                w.Series ? $"Weiter bei S{spot.Season} F{spot.Episode} „{PreviewCatalog.EpisodeTitles[(spot.Episode - 1) % 12]}“ · noch {spot.Left} Min." : $"Weiter bei {w.Spot}",
                w.Series ? (w.Units == 0 ? 0 : (spot.Index - 1) * 100 / w.Units) : w.Progress),
            Primary = play ? (spot is null ? new LinkButton(w.Href, "preview.play", true) { IconName = w.Reading ? "book" : "play" }
                    : new LinkButton(w.Href, w.Series || w.Spot.Length > 0 ? "preview.continue_at" : "preview.continue", true) { IconName = w.Reading ? "book" : "play", Words = [("unit", w.Series ? $"S{spot.Season} F{spot.Episode}" : w.Spot)] })
                : w.State == "ask" ? new LinkButton(w.Href, "preview.request", true) { IconName = Ic.Plus } : null,
            Secondary = spot is not null ? new LinkButton(w.Href, "preview.from_start", ButtonKind.Neutral) { IconName = Ic.Refresh } : null,
            More = [.. MoreButtons(w, play), .. AniListAction(w, spot)],
        });

        // the tags (kind, year, genre, size, the state) are the hero's facts line, the AniList rating its star

        // every action as a written button (no "…"): base's MediaHero.More, set on the head above
        // one row of tabs
        var unitTab = w.Series ? "Folgen" : w.Kind == "musik" ? "Titel" : w.Reading && w.Kind != "buecher" ? "Bände" : "";
        var tabs = new List<Chip>();
        if (unitTab.Length > 0) tabs.Add(new Chip(Href("units"), null, _tab == "units", Text: $"{unitTab} {w.Units}"));
        tabs.Add(new Chip(Href("over"), null, _tab == "over", Text: "Übersicht"));
        tabs.Add(new Chip(Href("facts"), null, _tab == "facts", Text: "Details"));
        tabs.Add(new Chip(Href("like"), null, _tab == "like", Text: "Ähnliches"));
        page.Add(new Chips("preview.tabs", [.. tabs]));

        if (_tab == "over") page.Add(new El(Tag.Div, Languages(w), Short(w)).Class("duo"));
        if (_tab == "facts") { page.Add(Languages(w)); page.Add(Facts(w)); }
        if ((_tab == "over" || _tab == "units") && unitTab.Length > 0) { if (AniList(w, spot) is { } ani) page.Add(ani); page.Add(Units(w, spot)); }
        if (_tab is "over" or "like")
            page.Add(new MediaRow([.. PreviewCatalog.Works.Where(o => o.Id != w.Id && (o.Kind == w.Kind || o.Genre == w.Genre)).Take(10).Select(o => DiscoverBase.Card(o, row: "like-"))]) { Title = "Ähnliches" });
    }

    /// <summary>The hero's tags: kind, year, genre, size, AniList rating, the state with its dot, and German where ours is.</summary>
    private static IEnumerable<MediaTag> Tags(PreviewWork w)
    {
        var have = w.State == "have" ? w.Units : w.State == "part" ? w.Units * 2 / 3 : 0;
        yield return new MediaTag(w.KindWord);
        yield return new MediaTag(w.Year.ToString());
        yield return new MediaTag(w.Genre);
        yield return new MediaTag($"{w.Units} {w.UnitWord}");
        yield return new MediaTag(w.Rating.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture).Replace(".", ","), "AniList", Ic.Star);
        yield return w.State switch
        {
            "have" or "part" when w.Series || w.Reading => new MediaTag($"Bei uns {have} von {w.Units}", Dot: w.State == "have" ? MediaDot.Ok : MediaDot.Warn),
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
            ("preview.fact.size", new Text($"{w.Units} {w.UnitWord}")),
            ("preview.fact.origin", new Text(origin)),
            ("preview.fact.source", new Text(source)),
            ("preview.fact.format", new Text(format)),
            ("preview.fact.rating", new Text("★ " + w.Rating.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture).Replace(".", ","))),
            ("preview.fact.quality", new Text(quality))));
    }

    private static IComponent Facts(PreviewWork w) => new Card("preview.facts", new RowList(
        new ListRow(null, new Text("Erschienen"), null, new Text(w.Year.ToString())),
        new ListRow(null, new Text("Umfang"), null, new Text($"{w.Units} {w.UnitWord}")),
        new ListRow(null, new Text("Genre"), null, new Text(w.Genre)),
        new ListRow(null, new Text("Bewertung (AniList)"), null, new Text($"★ {w.Rating:0.0}")),
        new ListRow(null, new Text("Bei uns"), null, new Text(DiscoverBase.StateWord(w)))));

    /// <summary>What the AniList block counts, for one state of the preview (<c>?al=</c>): the season's total, Jularr's count and AniList's count.</summary>
    private (int Per, int Season, int Ours, int Ani) AniCounts(PreviewWork w, Where? spot)
    {
        var per = w.Series ? Math.Min(12, w.Units) : w.Units;
        var season = w.Series && spot is not null ? (spot.Index - 1) / 12 + 1 : 1;
        var ours = spot is null ? 0 : w.Series ? Math.Min(per, (spot.Index - 1) - (season - 1) * 12) : Math.Max(0, spot.Index - 1);
        var ani = Math.Clamp(_ani >= 0 ? _ani : _al switch { "off" => ours - 2, "send" => ours - 1, "take" => ours + 2, "done" => per, _ => ours }, 0, per);
        return (per, season, ours, ani);
    }

    /// <summary>The one AniList step that waits for the person, as an action of the page (decision 21.12.: actions of a page in the pill or the bar, never a loose button in the content).</summary>
    private IEnumerable<LinkButton> AniListAction(PreviewWork w, Where? spot)
    {
        if (w.Kind is not ("anime" or "manga" or "lightnovels")) yield break;
        var (_, _, ours, _) = AniCounts(w, spot);
        switch (_al)
        {
            case "none": yield return new LinkButton("/settings/anilist?state=new", "preview.ani_connect", ButtonKind.Neutral) { IconName = Ic.Link }; break;
            case "notlist": yield return new LinkButton(Href(al: "ok", ani: ours), "preview.ani_add", ButtonKind.Neutral) { IconName = Ic.Plus }; break;
            case "off": yield return new LinkButton(Href(ani: ours, al: "ok"), "preview.ani_send_now", ButtonKind.Neutral) { IconName = Ic.Right, Words = [("n", ours.ToString())] }; break;
            case "expired": yield return new LinkButton("/settings/anilist?state=expired", "preview.ani_reconnect", ButtonKind.Neutral) { IconName = Ic.Link }; break;
        }
    }

    /// <summary>
    /// The AniList block (mock of the states the backend knows): one number for Jularr and AniList ("Gesehen bis Folge − N +"), the list state as a tag in the head,
    /// and one quiet line for what is not in step. No notice box and no button in the content: the one step that waits is an action of the page (<see cref="AniListAction"/>).
    /// Only for anime, manga and light novels (AniList knows nothing else). The state comes from <c>?al=</c> for the preview.
    /// </summary>
    private IComponent? AniList(PreviewWork w, Where? spot)
    {
        if (w.Kind is not ("anime" or "manga" or "lightnovels")) return null;
        var reading = w.Kind != "anime";
        var (per, season, ours, n) = AniCounts(w, spot);
        var unit = reading ? "Band" : "Folge";
        var units = reading ? "Bänden" : "Folgen";
        var parts = new List<IComponent>();

        if (_al == "none") return new Card("preview.anilist", new Muted(new Text("Nicht verbunden. Verbinde dein AniList-Konto, dann gleicht Jularr ab, was du gesehen und gelesen hast."))) { Action = Badge.OfText("Nicht verbunden", BadgeKind.No) };
        if (_al == "notlist") return new Card("preview.anilist", new Muted(new Text($"Steht nicht auf deiner AniList. „Auf meine AniList setzen“ trägt den Titel als „{(ours > 0 ? (reading ? "Lese ich" : "Schaue ich") : "Geplant")}“ ein."))) { Action = Badge.OfText("Nicht auf der Liste", BadgeKind.No) };

        var done = _al == "done" || n >= per;
        var badge = _al switch
        {
            "expired" => Badge.OfText("Anmeldung abgelaufen", BadgeKind.Gone),
            "down" => Badge.OfText("Nicht erreichbar", BadgeKind.Gone),
            "off" => Badge.OfText("Senden aus", BadgeKind.No),
            _ => done ? Badge.OfText("Abgeschlossen", BadgeKind.Ok) : n == 0 ? Badge.OfText("Geplant", BadgeKind.Neutral) : Badge.OfText(reading ? "Lese ich" : "Schaue ich", BadgeKind.Info),
        };

        // the one number: what is seen in Jularr and on AniList
        var label = (reading ? "Gelesen bis " : "Gesehen bis ") + unit + (w.Series && season > 1 ? $" (Staffel {season})" : "");
        parts.Add(new El(Tag.Div,
            new El(Tag.Span, new Text(label)),
            new El(Tag.Div,
                new LinkButton(Href(ani: Math.Max(0, n - 1), al: _al == "done" ? "ok" : _al), "preview.ani_minus", ButtonKind.Neutral) { IconName = Ic.Minus, IconOnly = true },
                new El(Tag.Strong, new Text(n.ToString())),
                new LinkButton(Href(ani: Math.Min(per, n + 1), al: _al), "preview.ani_plus", ButtonKind.Neutral) { IconName = Ic.Plus, IconOnly = true },
                new Muted(new Text($"von {per}")) { Inline = true }).Class("cluster")).Class("cluster spread"));

        // what is not in step, in one quiet line
        parts.Add(new Muted(new Text(_al switch
        {
            "send" => $"In Jularr bist du bei {unit} {ours}. Das geht in den nächsten Minuten an AniList.",
            "off" => $"In Jularr bist du bei {unit} {ours}, auf AniList bei {n}. Senden ist in den Einstellungen ausgeschaltet.",
            "take" => $"Auf AniList bist du schon bei {unit} {n}. Jularr markiert {units} bis {n} beim nächsten Abgleich als gesehen.",
            "expired" => "Deine AniList-Anmeldung ist abgelaufen. Bis du neu verbindest, gleicht Jularr nichts ab.",
            "down" => "AniList ist gerade nicht erreichbar. Jularr versucht es von selbst wieder; dein Fortschritt geht nicht verloren.",
            _ => done ? $"Auf AniList abgeschlossen · alle {per} {units}." : "Mit AniList abgeglichen · vor 3 Min.",
        })));
        return new Card("preview.anilist", [.. parts]) { Action = badge };
    }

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
                Facts = w.Series ? $"{w.Minutes} Min." : null,
                State = i > have ? EpisodeState.Missing : i <= done ? EpisodeState.Seen : EpisodeState.New,
                Progress = now ? w.Progress : null,
                HereText = now && spot is not null ? $"Hier warst du · noch {spot.Left} Min." : null,
                ResumeAt = now && spot is not null ? $"{spot.At}:00" : null,
                PlayHref = i <= have ? w.Href : null,
                SeenPost = i <= have ? new EpisodeSeen(w.Href, ("unit", i.ToString())) : null,
            };
        }).ToArray();
        var body = new List<IComponent>();
        if (seasons > 1) body.Add(new Chips("preview.seasons", [.. Enumerable.Range(1, seasons).Select(s => new Chip(Href("units", s), null, _season == s, Text: "Staffel " + s))]));
        body.Add(new EpisodeGrid(rows));
        return new Card(null, [.. body]);
    }
}
