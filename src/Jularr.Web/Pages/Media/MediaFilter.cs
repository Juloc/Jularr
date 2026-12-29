using System.Globalization;
using Base.Ui;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>The parts of a <see cref="MediaFilter"/> a page offers: those its service can answer.</summary>
[Flags]
public enum MediaFilterParts
{
    None = 0, Availability = 1, Genres = 2, Sound = 4, Subtitles = 8, Years = 16, Rating = 32, Progress = 64,
    All = Availability | Genres | Sound | Subtitles | Years | Rating | Progress,
}

/// <summary>
/// The filter of a list of media, as the address carries it (<c>have</c>, <c>genre</c>, <c>genre_not</c>, <c>ton</c>, <c>sub</c>, <c>yfrom</c>, <c>yto</c>, <c>rmin</c>, <c>progress</c>): read, written back, given to a
/// service as its parameters, built into the sections of base's <see cref="FilterSheet"/> and shown as chips that take one choice off. A part a page does not offer is not read; an unknown value is ignored.
/// </summary>
public sealed record MediaFilter
{
    // the year slider starts here; it ends at the current year. A slider at its end limits nothing.
    private const int FirstYear = 1960, MostChoices = 100;

    public MediaFilterParts Parts { get; init; }
    /// <summary>"" (the page's own default), "da" (here) or "mine" (requested by the person).</summary>
    public string Have { get; init; } = "";
    public string[] Genres { get; init; } = [];
    public string[] NotGenres { get; init; } = [];
    public string[] Sound { get; init; } = [];
    public string[] Subtitles { get; init; } = [];
    public int? YearFrom { get; init; }
    public int? YearTo { get; init; }
    public int? RatingFrom { get; init; }
    /// <summary>"", "neu", "angefangen" or "fertig".</summary>
    public string Progress { get; init; } = "";
    /// <summary>The page lists what is here anyway (the library): "da" then changes nothing and is not kept.</summary>
    public bool HereIsDefault { get; init; }
    /// <summary>The address carried a slider at its end, as the sheet's form sends it: the page redirects to its address without it.</summary>
    public bool HasSliderEnds { get; init; }

    private static readonly (string Word, ProgressStateType State)[] ProgressWords =
        [("neu", ProgressStateType.NotStarted), ("angefangen", ProgressStateType.InProgress), ("fertig", ProgressStateType.Finished)];

    public static MediaFilter Read(PageContext c, MediaFilterParts parts, bool hereIsDefault = false)
    {
        bool Has(MediaFilterParts part) => parts.HasFlag(part);
        string[] Many(MediaFilterParts part, string name, int longest) => Has(part)
            ? [.. c.QueryAll(name).Where(v => v.Trim().Length > 0 && v.Length <= longest && !v.Any(char.IsControl)).Select(v => v.Trim()).Distinct(StringComparer.Ordinal).Take(MostChoices)]
            : [];
        int? Number(MediaFilterParts part, string name, int low, int high) => Has(part) && c.QueryInt(name) is { } v && v >= low && v <= high ? v : null;

        var yearFrom = Number(MediaFilterParts.Years, "yfrom", 1900, 2200);
        var yearTo = Number(MediaFilterParts.Years, "yto", 1900, 2200);
        var last = DateTime.UtcNow.Year;
        var ends = yearFrom <= FirstYear || yearTo >= last || Number(MediaFilterParts.Rating, "rmin", 0, 0) is not null;
        var have = Has(MediaFilterParts.Availability) ? c.Query("have") : null;
        var progress = Has(MediaFilterParts.Progress) ? c.Query("progress") : null;
        string[] ForAll(string name) => [.. Many(MediaFilterParts.Genres, name, 200).Select(GenreWords.Canonical).Distinct(StringComparer.Ordinal).Where(word => !GenreWords.IsAdult(word))];
        var not = ForAll("genre_not");
        return new MediaFilter
        {
            Parts = parts, HereIsDefault = hereIsDefault,
            Have = have == "mine" || have == "da" && !hereIsDefault ? have : "",
            // a genre sent both ways counts as without
            Genres = [.. ForAll("genre").Except(not, StringComparer.Ordinal)], NotGenres = not,
            Sound = Many(MediaFilterParts.Sound, "ton", 16), Subtitles = Many(MediaFilterParts.Subtitles, "sub", 16),
            YearFrom = yearFrom > FirstYear ? yearFrom : null, YearTo = yearTo < last ? yearTo : null, HasSliderEnds = ends,
            RatingFrom = Number(MediaFilterParts.Rating, "rmin", 1, 10),
            Progress = ProgressWords.Any(p => p.Word == progress) ? progress! : "",
        };
    }

    /// <summary>The same filter with nothing chosen.</summary>
    public MediaFilter Cleared => new() { Parts = Parts, HereIsDefault = HereIsDefault };

    public IEnumerable<(string Name, string Value)> Pairs()
    {
        if (Have.Length > 0) yield return ("have", Have);
        foreach (var v in Genres) yield return ("genre", v);
        foreach (var v in NotGenres) yield return ("genre_not", v);
        foreach (var v in Sound) yield return ("ton", v);
        foreach (var v in Subtitles) yield return ("sub", v);
        if (YearFrom is { } from) yield return ("yfrom", Text(from));
        if (YearTo is { } to) yield return ("yto", Text(to));
        if (RatingFrom is { } rating) yield return ("rmin", Text(rating));
        if (Progress.Length > 0) yield return ("progress", Progress);
    }

    /// <summary>How many choices are set: one chip each.</summary>
    public int Count => Pairs().Count();

    // the service parameters; null or empty leaves the service's own default
    public LibraryAvailabilityType[]? AvailabilityTypeIds => Have switch { "da" => [LibraryAvailabilityType.Available], "mine" => [LibraryAvailabilityType.MyRequests], _ => null };
    public ProgressStateType? ProgressStateId => Progress.Length == 0 ? null : ProgressWords.First(p => p.Word == Progress).State;
    public decimal? MinimumRating => RatingFrom;

    /// <summary>The genres as the data may spell them (<see cref="GenreWords.Stored"/>).</summary>
    public string[] StoredGenres => GenreWords.Stored(Genres);
    public string[] StoredNotGenres => GenreWords.Stored(NotGenres);

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static string LanguageName(string code) => LanguageLabel.Name(code) ?? code;

    /// <summary>
    /// The sections of the filter sheet. The choices of genres and languages are those of the list (a chosen one that is not among them stays offered), the person's <paramref name="own"/> languages first.
    /// <paramref name="href"/> gives the page's address for a filter (the quick picks of years and rating); a medium page adds its own sections in <paramref name="more"/>.
    /// </summary>
    public FilterSection[] Sections(TextSet texts, IReadOnlyList<string> genres, IReadOnlyList<string> sound, IReadOnlyList<string> subtitles, string?[] own, int currentYear, Func<MediaFilter, string> href, params FilterSection[] more)
    {
        var state = FormState.Empty;
        var sections = new List<FilterSection>();
        if (Parts.HasFlag(MediaFilterParts.Availability))
        {
            Choice[] choices = HereIsDefault
                ? [new("", "mediafilter.here"), new("mine", "mediafilter.mine")]
                : [new("", "mediafilter.all"), new("da", "mediafilter.here"), new("mine", "mediafilter.mine")];
            sections.Add(new("have", "mediafilter.availability", new FormSegmented("have", "mediafilter.availability", state, choices, Have)));
        }

        var all = genres.Select(GenreWords.Canonical).Union(Genres).Union(NotGenres).Where(word => !GenreWords.IsAdult(word)).ToArray();
        if (Parts.HasFlag(MediaFilterParts.Genres) && all.Length > 0)
            sections.Add(new("genres", "mediafilter.genres",
                new FilterGroup("genre", "mediafilter.genres", [.. all.Select(g => new FilterOption(g, GenreWords.TextKey(g), Genres.Contains(g), GenreWords.TextKey(g) is null ? g : null, Not: NotGenres.Contains(g)))], Multi: true, Tri: true)));

        var languages = new List<IComponent>(2);
        void Language(MediaFilterParts part, string name, string label, IReadOnlyList<string> offered, string[] chosen)
        {
            var ownNames = own.Where(code => !string.IsNullOrWhiteSpace(code)).Select(code => LanguageName(code!)).ToList();
            var codes = offered.Union(chosen).OrderBy(code => ownNames.IndexOf(LanguageName(code)) is var at && at < 0 ? ownNames.Count : at).ThenBy(LanguageName, PersonOrder.Of(texts)).ToArray();
            if (Parts.HasFlag(part) && codes.Length > 0)
                languages.Add(new FormSelect(name, label, state, [.. codes.Select(code => new Choice(code, "", Text: LanguageName(code)))]) { Multiple = true, Dropdown = true, Chosen = chosen });
        }
        Language(MediaFilterParts.Sound, "ton", "mediafilter.sound", sound, Sound);
        Language(MediaFilterParts.Subtitles, "sub", "mediafilter.subtitles", subtitles, Subtitles);
        if (languages.Count > 0) sections.Add(new("languages", "mediafilter.languages", new FilterRow([.. languages])));

        if (Parts.HasFlag(MediaFilterParts.Years))
        {
            Chip Years(string word, int? from, int? to) => new(href(this with { YearFrom = from, YearTo = to }), "mediafilter.years." + word, On: YearFrom == from && YearTo == to);
            int Slider(int? year, int end) => Math.Clamp(year ?? end, FirstYear, currentYear);
            sections.Add(new("years", "mediafilter.year", new FormRange("yfrom", "yto", "mediafilter.year", state, FirstYear, currentYear, Slider(YearFrom, FirstYear), Slider(YearTo, currentYear)))
            {
                Quick =
                [
                    Years("this", currentYear, null), Years("last", currentYear - 1, currentYear - 1), Years("five", currentYear - 4, null), Years("2020", 2020, null),
                    Years("2010", 2010, 2019), Years("2000", 2000, 2009), Years("1990", 1990, 1999), Years("older", null, 1989),
                ],
            });
        }
        if (Parts.HasFlag(MediaFilterParts.Rating))
            sections.Add(new("rating", "mediafilter.rating", new FormSlider("rmin", "mediafilter.rating", state, 0, 10, RatingFrom ?? 0))
            {
                Quick = [.. new[] { 7, 8, 9 }.Select(n => new Chip(href(this with { RatingFrom = n }), "mediafilter.rating." + Text(n), On: RatingFrom == n))],
            });
        if (Parts.HasFlag(MediaFilterParts.Progress))
            sections.Add(new("progress", "mediafilter.progress", new FormSegmented("progress", "mediafilter.progress", state,
                [new("", "mediafilter.all"), .. ProgressWords.Select(p => new Choice(p.Word, "mediafilter.progress." + p.Word))], Progress)));
        return [.. sections, .. more];
    }

    /// <summary>The set choices as chips, each a link to the list without that one, then the link that takes all off; none without a filter. <paramref name="href"/> gives the page's address for a filter.</summary>
    public Chip[] Chips(TextSet texts, Func<MediaFilter, string> href)
    {
        if (Count == 0) return [];
        var chips = new List<Chip>();
        string Plain(string key) => System.Net.WebUtility.HtmlDecode(System.Text.Encoding.UTF8.GetString(texts.Get(key)));
        void Add(string words, MediaFilter without) => chips.Add(new Chip(href(without), null, On: true, Text: words, IconName: Ic.X));

        if (Have.Length > 0) Add(Plain(Have == "mine" ? "mediafilter.mine" : "mediafilter.here"), this with { Have = "" });
        foreach (var g in Genres) Add(GenreWords.Shown(texts, g), this with { Genres = [.. Genres.Where(x => x != g)] });
        foreach (var g in NotGenres) Add(Plain("mediafilter.without").Replace("{name}", GenreWords.Shown(texts, g), StringComparison.Ordinal), this with { NotGenres = [.. NotGenres.Where(x => x != g)] });
        foreach (var l in Sound) Add(Plain("mediafilter.sound") + ": " + LanguageName(l), this with { Sound = [.. Sound.Where(x => x != l)] });
        foreach (var l in Subtitles) Add(Plain("mediafilter.subtitles") + ": " + LanguageName(l), this with { Subtitles = [.. Subtitles.Where(x => x != l)] });
        if (YearFrom is { } from) Add(Plain("mediafilter.year_from").Replace("{year}", Text(from), StringComparison.Ordinal), this with { YearFrom = null });
        if (YearTo is { } to) Add(Plain("mediafilter.year_to").Replace("{year}", Text(to), StringComparison.Ordinal), this with { YearTo = null });
        if (RatingFrom is { } rating) Add(Plain("mediafilter.rating_from").Replace("{rating}", Text(rating), StringComparison.Ordinal), this with { RatingFrom = null });
        if (Progress.Length > 0) Add(Plain("mediafilter.progress." + Progress), this with { Progress = "" });
        chips.Add(new Chip(href(Cleared), "mediafilter.reset"));
        return [.. chips];
    }
}
