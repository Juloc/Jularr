using System.Globalization;
using Base.Ui;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The overview of a series, a film and a manga, the first tab: what comes next, the facts in groups, the most important people. Three looks to choose from (DRAFT, <c>d_ueber</c>): A the next episodes and the people at the left, all facts on one sheet at the right; B everything in bands
/// over the whole width, the facts as four plates; C the one episode a person goes on with, large. No similar titles here: they have their own tab.
/// </summary>
internal static class TitleOverview
{
    /// <summary>As many next episodes as the widest row shows; a narrower one leaves the rest out.</summary>
    private const int NextCount = 7;

    public static IComponent[] Show(TitleBody t) => t.Draft["ueber"] switch { 'b' => Bands(t), 'c' => Lead(t), _ => Columns(t) };

    private static IComponent[] Columns(TitleBody t) => t.Known.Episodes.Count == 0 && Now(t) is { } wide ? [wide, .. PeopleRow(t, PeopleLook.Portraits, two: true) is { } people ? new IComponent[] { new PanelCols([people], [new FactGroups(Facts(t)) { Look = FactGroupsLook.Sheet }]) } : [new FactGroups(Facts(t)) { Look = FactGroupsLook.Sheet }]]
        : [new PanelCols([.. Parts(Now(t), PeopleRow(t, PeopleLook.Portraits))], [new FactGroups(Facts(t)) { Look = FactGroupsLook.Sheet }])];

    private static IComponent[] Bands(TitleBody t) => [.. Parts(Now(t), new FactGroups(Facts(t)), PeopleRow(t, PeopleLook.Faces))];

    private static IComponent[] Lead(TitleBody t)
    {
        var below = Parts(PeopleRow(t, PeopleLook.Portraits), new FactGroups(Facts(t)) { Look = FactGroupsLook.Sheet }).ToArray();
        if (t.Known.Episodes.Count == 0) return [.. Parts(Now(t)), .. below];
        var on = On(t); var from = Start(t);
        EpisodeCard Card(int at) => TitleUnits.Episode(t.Known.Episodes[at], on, t.Texts, t.Day, at == 0);
        var first = Card(from); var episode = t.Known.Episodes[from];
        var keys = new List<IComponent>(2);
        if (first.PlayHref is { } play) keys.Add(new LinkButton(play, episode.ResumePositionMs is > 0 && !episode.IsCompleted ? "title.watch_on_plain" : "title.play", true) { IconName = "play" });
        if (first.SeenPost is not null) keys.Add(new Form(TitleMarkPage.Door(t.Work.Id), [.. TitleMarkPage.Fields(t.Href(), episode.Id, EpisodeWord.Seen).Select(f => new HiddenField(f.Name, f.Value)), new Button(EpisodeSeen.TextKey(EpisodeWord.Seen, undo: episode.IsCompleted), ButtonKind.Neutral) { Name = EpisodeSeen.Field, Value = episode.IsCompleted ? "false" : "true", IconName = episode.IsCompleted ? Ic.X : Ic.Check }]) { Layout = "", SwapParts = [TitleUnits.ListPart, TitleUnits.HeadPart] });
        var after = Enumerable.Range(from + 1, Math.Max(0, Math.Min(3, t.Known.Episodes.Count - from - 1))).Select(Card).ToArray();
        var lead = new LeadEpisode(first, [.. keys]) { OverKey = on.Ongoing ? "title.unit.next" : "title.start_here" };
        IComponent now = after.Length == 0 ? lead : new PanelCols([lead], [new NextEpisodes(after) { Side = true }]) { Broad = true };
        return [new PanelPart("title.now", now) { MoreHref = t.Href(TitleBody.Units), MoreKey = "title.now_all" }, .. below];
    }

    private static IEnumerable<IComponent> Parts(params IComponent?[] parts) => parts.OfType<IComponent>();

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
            return new PanelPart(on.Ongoing ? "title.now" : "title.now_first", new NextEpisodes(cards)) { MoreHref = t.Href(TitleBody.Units), MoreKey = "title.now_all" };
        }
        if (t.Work.MediaTypeId == MediaType.Movie) return TitleFilm.Versions(t);
        return t.IsVolumes ? TitleVolumes.Next(t) : null;
    }

    /// <summary>The first people in one line, with the way to all of them.</summary>
    private static PanelPart? PeopleRow(TitleBody t, PeopleLook look, bool two = false) => !TitlePeople.Has(t) ? null
        : new PanelPart("title.people", new MediaPeople(TitlePeople.Groups(t)) { Look = look, OneRow = true, TwoRows = two }) { MoreHref = t.Href(TitleBody.People), MoreKey = "title.people_all" };

    /// <summary>The facts in four groups: when and how long, where from and which languages, who made it, how good.</summary>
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
        if (seasons > 1) Add(when, "title.fact.size", MediaCards.Fill(texts, "title.fact.size_seasons", size, seasons));
        else Add(when, work.MediaTypeId == MediaType.Movie ? "title.fact.length" : "title.fact.size", IsPlainBook(t) ? null : TitleHead.Size(work, size, texts));
        if (t.Known.Episodes.FirstOrDefault(x => x.RuntimeMinutes is > 0)?.RuntimeMinutes is { } minutes) Add(when, "title.fact.episode_length", MediaCards.Fill(texts, "title.fact.each", minutes));
        if (work.FranchiseName is { } series) Add(when, "title.fact.franchise", work.FranchisePosition is { } at ? MediaCards.Fill(texts, "title.fact.series_at", series, at.ToString("0.##", CultureInfo.InvariantCulture)) : series);

        Speak(where, "title.audio", t.Languages?.AudioLanguages ?? []);
        Speak(where, "title.subtitles", t.Languages?.SubtitleLanguages ?? []);
        if (where.Count == 0) Speak(where, "title.editions", t.Languages?.EditionLanguages ?? []);
        Speak(where, "title.fact.language", work.OriginalLanguage ?? "");
        if (!string.Equals(work.OriginalTitle, work.CanonicalTitle, StringComparison.OrdinalIgnoreCase)) Add(where, "title.fact.original", work.OriginalTitle);

        Add(who, "title.role.artist", By(PersonRole.Artist));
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

        // only a day is no "how long"
        return [new(Ic.Calendar, when.Any(x => x.Item1 is "title.fact.size" or "title.fact.length") ? "title.group.when" : "title.group.published", [.. when]), new(Ic.Globe, "title.group.where", [.. where]), new(Ic.Users, "title.group.who", [.. who.Take(5)]), new(Ic.Star, "title.group.how", [.. how])];
    }

    private static bool IsPlainBook(TitleBody t) => t.IsBook;

    /// <summary>Languages as their flags and their names; null when nothing says one.</summary>
    internal static El? Spoken(TextSet texts, params string[] codes)
    {
        var known = codes.Where(code => !string.IsNullOrWhiteSpace(code)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return known.Length == 0 ? null : new El(Tag.Span, new LanguageFlags([.. known.Take(6).Select(code => new LanguageFlag(code))]), new Text(string.Join(", ", known.Select(code => TitleHead.Language(texts, code)).Distinct())));
    }
}
