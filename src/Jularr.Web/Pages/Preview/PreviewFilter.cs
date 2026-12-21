using Base.Ui;

namespace Jularr.Web.Pages.Preview;

/// <summary>
/// The filter of the preview's lists, as the draft's dialog has it: what the address carries (availability, medium, languages, genres with/without and their mode, the time span, the rating span, the progress),
/// how it filters the made-up catalogue, and the sections of base's <see cref="FilterSheet"/>. Discover, Library and Favorites share it.
/// </summary>
public sealed class PreviewFilter
{
    public const int YearMin = 1960, YearMax = 2026;
    private readonly string _kindName;
    public string Have = "", Mode = "any", Basis = "erschienen", Progress = "";
    public string[] Kinds = [], Genres = [], NotGenres = [], Ton = [], Sub = [], Out = [];
    public int? YFrom, YTo, RMin, RMax;

    public PreviewFilter(string kindName = "medium") => _kindName = kindName;

    public static PreviewFilter Read(PageContext c, string kindName = "medium")
    {
        int? Span(string name, int lo, int hi, bool upper) => c.QueryInt(name) is { } v && (upper ? v < hi : v > lo) ? Math.Clamp(v, lo, hi) : null;
        return new PreviewFilter(kindName)
        {
            Have = c.Query("have") ?? "", Mode = c.Query("genre_mode") == "all" ? "all" : "any", Basis = c.Query("basis") == "hinzu" ? "hinzu" : "erschienen", Progress = c.Query("progress") ?? "",
            Kinds = c.QueryAll(kindName), Genres = c.QueryAll("genre"), NotGenres = c.QueryAll("genre_not"), Ton = c.QueryAll("ton"), Sub = c.QueryAll("sub"), Out = c.QueryAll("out"),
            YFrom = Span("yfrom", YearMin, YearMax, false), YTo = Span("yto", YearMin, YearMax, true), RMin = Span("rmin", 0, 10, false), RMax = Span("rmax", 0, 10, true),
        };
    }

    private static bool Ours(PreviewWork w) => w.State is "have" or "part";
    /// <summary>The year we got the title (made up from the row).</summary>
    private static int Added(PreviewWork w) => 2024 + w.Id % 3;

    public bool Matches(PreviewWork w)
    {
        var with = Genres.Except(NotGenres).ToArray();
        var year = Basis == "hinzu" ? Added(w) : w.Year;
        return (Have.Length == 0 || Have switch { "da" => Ours(w), "anfragbar" => w.State == "ask", "mine" => w.State is "req" or "load", _ => true })
            && (Kinds.Length == 0 || Kinds.Contains(w.Kind))
            && (Ton.Length == 0 || (Ton.Contains("de") && w.German) || (Ton.Contains("ja") && w.Kind == "anime") || (Ton.Contains("en") && w.Kind != "anime") || Ton.Any(l => l is "ko" or "fr" && w.Id % 5 == 0))
            && (Sub.Length == 0 || (Ours(w) && !w.Reading && (Sub.Contains("de") || Sub.Contains("en"))))
            && (Out.Length == 0 || (w.Reading && ((Out.Contains("de") && w.German) || Out.Contains("en"))))
            && (with.Length == 0 || (Mode == "all" ? with.All(g => g == w.Genre) : with.Contains(w.Genre))) && !NotGenres.Contains(w.Genre)
            && (YFrom is null || year >= YFrom) && (YTo is null || year <= YTo) && (RMin is null || w.Rating >= RMin) && (RMax is null || w.Rating <= RMax)
            && (Progress.Length == 0 || Progress switch
            {
                "neu" => Ours(w) && w.Progress == 0 && w.Id % 3 != 0,
                "angefangen" => w.Progress > 0,
                "fertig" => Ours(w) && w.Progress == 0 && w.Id % 3 == 0,
                _ => true,
            });
    }

    /// <summary>How many groups of the filter are set (the number on the bar's filter key).</summary>
    public int Active => (Have.Length > 0 ? 1 : 0) + Kinds.Length + (Ton.Length > 0 ? 1 : 0) + (Sub.Length > 0 ? 1 : 0) + (Out.Length > 0 ? 1 : 0)
        + Genres.Union(NotGenres).Count() + (YFrom is null && YTo is null ? 0 : 1) + (RMin is null && RMax is null ? 0 : 1) + (Progress.Length > 0 ? 1 : 0);

    /// <summary>The filter as address pairs, leaving out the name that is being replaced.</summary>
    public IEnumerable<(string, string)> Pairs(string except)
    {
        var all = new List<(string, string)>();
        void One(string n, string? v) { if (!string.IsNullOrEmpty(v)) all.Add((n, v)); }
        void Many(string n, IEnumerable<string> vs) { foreach (var v in vs) all.Add((n, v)); }
        One("have", Have); One("genre_mode", Mode == "all" ? "all" : null); One("basis", Basis == "hinzu" ? "hinzu" : null); One("progress", Progress);
        Many(_kindName, Kinds); Many("genre", Genres); Many("genre_not", NotGenres); Many("ton", Ton); Many("sub", Sub); Many("out", Out);
        One("yfrom", YFrom?.ToString()); One("yto", YTo?.ToString()); One("rmin", RMin?.ToString()); One("rmax", RMax?.ToString());
        return all.Where(p => p.Item1 != except);
    }

    private static string Address(string path, IEnumerable<(string, string)> pairs)
    {
        var list = pairs.ToList();
        return path + (list.Count == 0 ? "" : "?" + string.Join('&', list.Select(p => p.Item1 + "=" + Uri.EscapeDataString(p.Item2))));
    }

    /// <summary>The sections of the draft's dialog, in its order. <paramref name="pool"/> is the list the filter works on (for the counts of genres), <paramref name="withKinds"/> shows the medium group.</summary>
    public FilterSection[] Sections(string path, IReadOnlyList<(string Name, string Value)> keep, PreviewWork[] pool, bool withKinds)
    {
        string Preset(params (string, string)[] q) => Address(path, keep.Select(k => (k.Name, k.Value)).Concat(q));
        Choice C(string value, string word) => new(value, "", Text: word);
        var state = FormState.Empty;
        var qHave = Have;
        var sections = new List<FilterSection>
        {
            new("quick", "preview.f.quick")
            {
                Quick =
                [
                    new Chip(Preset(("have", "da")), null, Have == "da" && Active == 1, Text: "Nur vorhandene"),
                    new Chip(Preset(("ton", "de")), null, Ton.SequenceEqual(["de"]) && Active == 1, Text: "Auf Deutsch"),
                    new Chip(Preset(("have", "da"), ("basis", "hinzu"), ("yfrom", "2026")), null, Basis == "hinzu" && YFrom == 2026, Text: "Neu bei uns"),
                    new Chip(Preset(("have", "da"), ("progress", "neu")), null, Progress == "neu" && Have == "da", Text: "Noch nicht gesehen"),
                    new Chip(Preset(("rmin", "8")), null, RMin == 8 && Active == 1, Text: "Ab 8 Sternen"),
                ],
            },
            new("have", "preview.filter.have", new FormSegmented("have", "preview.filter.have", state, [C("", "Alle"), C("da", "Vorhanden"), C("anfragbar", "Anfragbar"), C("mine", "Von mir angefragt")], Have)),
        };
        if (withKinds)
            sections.Add(new("kind", "preview.filter.kind", new FilterGroup(_kindName, "preview.filter.kind",
                [.. PreviewCatalog.Kinds.Skip(1).Select(k => new FilterOption(k.Key, null, Kinds.Contains(k.Key), k.Word)), new FilterOption("hoerbuch", null, Kinds.Contains("hoerbuch"), "Hörbuch")], Multi: true)));
        Choice[] Langs(params (string, string)[] l) => [.. l.Select(x => C(x.Item1, x.Item2))];
        var all = Langs(("de", "Deutsch"), ("en", "Englisch"), ("ja", "Japanisch"), ("ko", "Koreanisch"), ("fr", "Französisch"));
        var two = Langs(("de", "Deutsch"), ("en", "Englisch"), ("ja", "Japanisch"), ("fr", "Französisch"));
        sections.Add(new("lang", "preview.filter.lang", new FilterRow(
            new FormSelect("ton", "preview.f.ton", state, all) { Multiple = true, Dropdown = true, Chosen = Ton },
            new FormSelect("sub", "preview.f.sub", state, two) { Multiple = true, Dropdown = true, Chosen = Sub },
            new FormSelect("out", "preview.f.out", state, Langs(("de", "Deutsch"), ("en", "Englisch"))) { Multiple = true, Dropdown = true, Chosen = Out })));
        var genres = pool.Select(w => w.Genre).Distinct().OrderBy(g => g).ToArray();
        sections.Add(new("genres", "preview.f.genres",
            new FilterGroup("genre", "preview.f.genres", [.. genres.Select(g => new FilterOption(g, null, Genres.Contains(g) && !NotGenres.Contains(g), g, pool.Count(w => w.Genre == g), NotGenres.Contains(g)))], Multi: true, Tri: true),
            new FormSegmented("genre_mode", "preview.f.genre_mode", state, [C("any", "Mindestens eins"), C("all", "Alle gewählten")], Mode)));
        var yearNow = 2026;
        sections.Add(new("time", "preview.f.time", new FormSegmented("basis", "preview.f.basis", state, [C("erschienen", "Erschienen"), C("hinzu", "Bei uns seit")], Basis),
            new FormRange("yfrom", "yto", "preview.filter.year", state, YearMin, YearMax, YFrom ?? YearMin, YTo ?? YearMax))
        {
            Quick =
            [
                new Chip(Preset(("yfrom", yearNow.ToString()), ("yto", yearNow.ToString()), ("basis", Basis)), null, YFrom == yearNow, Text: "Dieses Jahr"),
                new Chip(Preset(("yfrom", "2025"), ("yto", "2025"), ("basis", Basis)), null, YFrom == 2025 && YTo == 2025, Text: "Letztes Jahr"),
                new Chip(Preset(("yfrom", "2022"), ("yto", "2026"), ("basis", Basis)), null, YFrom == 2022 && YTo is null, Text: "Letzte 5 Jahre"),
                new Chip(Preset(("yfrom", "2020"), ("yto", "2026"), ("basis", Basis)), null, YFrom == 2020 && YTo is null, Text: "2020er"),
                new Chip(Preset(("yfrom", "2010"), ("yto", "2019"), ("basis", Basis)), null, YFrom == 2010 && YTo == 2019, Text: "2010er"),
                new Chip(Preset(("yfrom", "2000"), ("yto", "2009"), ("basis", Basis)), null, YFrom == 2000 && YTo == 2009, Text: "2000er"),
                new Chip(Preset(("yfrom", "1990"), ("yto", "1999"), ("basis", Basis)), null, YFrom == 1990 && YTo == 1999, Text: "1990er"),
                new Chip(Preset(("yto", "1989"), ("basis", Basis)), null, YFrom is null && YTo == 1989, Text: "Vor 1990"),
            ],
        });
        sections.Add(new("rating", "preview.f.rating", new FormRange("rmin", "rmax", "preview.f.rating", state, 0, 10, RMin ?? 0, RMax ?? 10))
        {
            Quick = [.. new[] { 7, 8, 9 }.Select(n => new Chip(Preset(("rmin", n.ToString())), null, RMin == n, Text: "Ab " + n))],
        });
        sections.Add(new("progress", "preview.f.progress", new FormSegmented("progress", "preview.f.progress", state, [C("", "Alle"), C("neu", "Nicht angefangen"), C("angefangen", "Angefangen"), C("fertig", "Fertig")], Progress)));
        return [.. sections];
    }
}
