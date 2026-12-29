using System.Globalization;
using Base.Ui;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// The overview of a series, a film and a manga, the first tab: what comes next and the most important people at the left, the facts in groups on one sheet at the right; both end in one line. Without people the facts stand under it over the whole width, so nothing beside them stays empty.
/// No similar titles here: they have their own tab.
/// </summary>
internal static class TitleOverview
{
    /// <summary>As many next episodes as the widest row shows; a narrower one leaves the rest out.</summary>
    private const int NextCount = 7;

    public static IComponent[] Show(TitleBody t)
    {
        var now = Now(t); var facts = new FactGroups(Facts(t)) { Look = FactGroupsLook.Sheet };
        if (People(t, beside: t.Known.Episodes.Count == 0) is not { } people) return now is null ? [facts] : [now, facts];
        // the versions of a film and the volumes of a manga are wide cards: they stand above, the episodes are a row that fits beside the facts
        return t.Known.Episodes.Count > 0 && now is not null ? [new PanelCols([now, people], [facts]) { Level = true }] : [.. now is null ? [] : new IComponent[] { now }, new PanelCols([people], [facts]) { Level = true }];
    }

    internal static TitleUnitContext On(TitleBody t) => new(t.Work.Id, t.Href(), MediaCards.Image(t.Work.BackdropUrl ?? t.Work.PosterUrl, 500), t.Known.Next?.AssetId, t.Work.ProgressStateId == ProgressStateType.InProgress) { Admin = t.Admin };

    /// <summary>Where the next episodes begin: with the one that comes next, but never with so few that the row is not full while there are more before it.</summary>
    private static int Start(TitleBody t)
    {
        var episodes = t.Known.Episodes; var at = 0;
        for (var i = 0; i < episodes.Count; i++) if (t.Known.Next is { } next && episodes[i].MediaAssetId == next.AssetId) { at = i; break; }
        return Math.Clamp(at, 0, Math.Max(0, episodes.Count - 3));
    }

    /// <summary>The first part of an overview: the next episodes of a series, the versions of a film, the next volumes of a manga.</summary>
    private static PanelPart? Now(TitleBody t)
    {
        if (t.Known.Episodes.Count > 0)
        {
            var on = On(t); var from = Start(t);
            var cards = t.Known.Episodes.Skip(from).Take(NextCount).Select((x, at) => TitleUnits.Episode(x, on, t.Texts, t.Day, from + at == 0)).ToArray();
            return new PanelPart(on.Ongoing ? "title.watch_on_plain" : "title.first_episodes", new NextEpisodes(cards)) { MoreHref = t.Href(TitleBody.Units), MoreKey = "title.now_all" };
        }
        if (t.Work.MediaTypeId == MediaType.Movie) return TitleFilm.Versions(t);
        return t.IsVolumes ? TitleVolumes.Next(t) : null;
    }

    /// <summary>The first people as round faces on a plate, with the way to all of them; <paramref name="beside"/>: alone beside the facts, so two lines of them.</summary>
    private static PanelPart? People(TitleBody t, bool beside) => !TitlePeople.Has(t) ? null
        : new PanelPart("title.people", new PanelCard(new MediaPeople(TitlePeople.Groups(t)) { OneRow = true, TwoRows = beside })) { MoreHref = t.Href(TitleBody.People), MoreKey = "title.people_all" };

    private static Compose LinkTo(string href, string words) => new((ref Html h) => { h.Open(Tag.A); h.Set(Attr.Href, href); h.Text(words); h.Close(Tag.A); });

    /// <summary>The facts in four groups: when it came out and how much it is, the languages, the team, the rest.</summary>
    internal static FactGroup[] Facts(TitleBody t)
    {
        var work = t.Work; var texts = t.Texts;
        var when = new List<(string, IComponent)>(4); var where = new List<(string, IComponent)>(4); var who = new List<(string, IComponent)>(6); var how = new List<(string, IComponent)>(4);
        static void Add(List<(string, IComponent)> group, string key, string? value) { if (!string.IsNullOrWhiteSpace(value)) group.Add((key, new Text(value))); }
        void Speak(List<(string, IComponent)> group, string key, params string[] codes) { if (Spoken(texts, codes) is { } languages) group.Add((key, languages)); }
        string? By(params PersonRole[] roles) => string.Join(", ", t.Credits.Where(x => roles.Contains(x.PersonRoleId)).Select(x => x.Name).Distinct().Take(3)) is { Length: > 0 } names ? names : null;

        Add(when, "title.fact.released", work.ReleasedOn is { } day ? t.Day(day) : work.ReleaseYear?.ToString(CultureInfo.InvariantCulture));
        var seasons = t.Known.Seasons.Count(x => x.SeasonNumber != 0);
        var size = t.Known.Seasons.Count > 0 ? t.Known.Seasons.Where(x => x.SeasonNumber != 0).Sum(x => x.EpisodeCount) : t.Known.Units.Count(x => x.WorkUnitTypeId == WorkUnitType.Volume);
        if (size == 0) size = t.Known.Units.Count;
        // "Episodes: 12", not "Size: 12 episodes"
        var counted = work.MediaTypeId switch { MediaType.Series => "title.tab.episodes", MediaType.Music => "title.tab.tracks", _ => t.Known.Units.Any(x => x.WorkUnitTypeId == WorkUnitType.Volume) ? "title.tab.volumes" : "title.tab.chapters" };
        if (work.MediaTypeId == MediaType.Movie) Add(when, "title.fact.length", TitleHead.Size(work, size, texts));
        else if (size > 0 && !t.IsBook) Add(when, counted, seasons > 1 ? MediaCards.Fill(texts, "title.fact.size_seasons", size, seasons) : size.ToString(CultureInfo.InvariantCulture));
        if (t.Known.Episodes.FirstOrDefault(x => x.RuntimeMinutes is > 0)?.RuntimeMinutes is { } minutes) Add(when, "title.fact.episode_length", MediaCards.Fill(texts, "title.fact.each", minutes));
        if (work.FranchiseName is { } series)
        {
            var words = work.FranchisePosition is { } at ? MediaCards.Fill(texts, "title.fact.series_at", series, at.ToString("0.##", CultureInfo.InvariantCulture)) : series;
            when.Add(("title.fact.franchise", work.FranchiseId is { } id ? LinkTo(SeriesPage.AddressOf(id, t.Href()), words) : new Text(words)));
        }

        Speak(where, "title.audio", t.Languages?.AudioLanguages ?? []);
        Speak(where, "title.subtitles", t.Languages?.SubtitleLanguages ?? []);
        if (where.Count == 0) Speak(where, "title.editions", t.Languages?.EditionLanguages ?? []);
        Speak(where, "title.fact.language", work.OriginalLanguage ?? "");
        if (!string.Equals(work.OriginalTitle, work.CanonicalTitle, StringComparison.OrdinalIgnoreCase)) Add(where, "title.fact.original", work.OriginalTitle);

        Add(who, "title.role.author", By(PersonRole.Author));
        Add(who, "title.role.illustrator", By(PersonRole.Illustrator));
        Add(who, "title.fact.studio", work.Studio);
        Add(who, "title.fact.director", By(PersonRole.Director));
        Add(who, "title.role.creator", By(PersonRole.Creator));
        Add(who, "title.role.writer", By(PersonRole.Writer));
        Add(who, "title.role.composer", By(PersonRole.Composer));
        Add(who, "title.role.developer", By(PersonRole.Developer));
        Add(who, "title.fact.translator", By(PersonRole.Translator));

        if (work.Rating is > 0 and { } rating) how.Add(("title.fact.rating", new RatingValue(MediaCards.OneDecimal(texts, rating), TitleHead.Catalog(work.RatingSource))));
        Add(how, "title.fact.genres", string.Join(", ", GenreWords.Shown(texts, (work.Genres ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Take(4)));
        Add(how, "title.fact.quality", TitleFilm.Quality(t.Languages?.Height));
        Add(how, "title.fact.platforms", string.Join(", ", work.Platforms));

        // the artist of an album has a card of their own above the facts
        return [new(Ic.Calendar, work.MediaTypeId == MediaType.Series ? "title.group.aired" : "title.group.published", [.. when]), new(Ic.Globe, "title.group.where", [.. where]),
            new(Ic.Users, work.MediaTypeId is MediaType.Book ? "title.people" : "title.group.team", [.. who.Take(5)]), new(Ic.Star, "title.group.details", [.. how])];
    }

    /// <summary>Every language with its flag and its name, the reader's own first, then English; null when nothing says one. Files name a language with three letters ("ger"), catalogs with two: both are one language here.</summary>
    internal static IComponent? Spoken(TextSet texts, params string[] codes) => Spoken(texts, int.MaxValue, codes);

    /// <summary>The first <paramref name="most"/> of them and how many more there are: for a card, while the whole list stands in the facts.</summary>
    internal static IComponent? Spoken(TextSet texts, int most, string[] codes)
    {
        var known = codes.Where(code => !string.IsNullOrWhiteSpace(code)).Select(code => LanguageLabel.TwoLetter(code) ?? code).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(code => code == texts.Language ? 0 : code == "en" ? 1 : 2).Select(code => new LanguageFlag(code)).ToArray();
        if (known.Length == 0) return null;
        // one more than fits is shown rather than counted
        if (most == int.MaxValue || known.Length <= most + 1) return new LanguageFlags(known) { Names = true };
        return new El(Tag.Span, new LanguageFlags(known[..most]) { Names = true }, new Text(" " + MediaCards.Fill(texts, "title.languages_more", known.Length - most)));
    }
}
