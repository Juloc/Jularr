using System.Globalization;
using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>The drafts of the view of one day (<c>?form=</c>); the owner chooses one, then the others go.</summary>
public enum CalendarForm { A, B, C }

/// <summary>
/// One day of the calendar in the cards and rows of every other page: the strip of its week, what comes out and the next day that has something. The cover plays what is here and requests what is out and missing, the title leads to the details.
/// A: covers, on today those that are out before those to come. B: rows under their times. C: a banner of the next release, the others as covers below.
/// </summary>
public sealed class CalendarDay(CalendarBoard board, IReadOnlyList<ReleaseDate> week, DateOnly? next) : IComponent
{
    private const int FirstSeen = 8;

    private readonly TextSet _texts = board.Texts;
    private readonly string _here = board.Query.Href;

    public void Write(ref Html h)
    {
        var query = board.Query;
        h.Open(Tag.Div); h.Class("stack"u8);
        new Capsule("calendar.form", [.. Enum.GetValues<CalendarForm>().Select(f => new NavLink((query with { Form = f }).Href + "&form=" + f.ToString().ToLowerInvariant(), "calendar.form." + f.ToString().ToLowerInvariant(), f == query.Form))]).Write(ref h);
        new ReleaseStrip(week, board.Chosen, board.Today).Write(ref h);
        var day = board.Of(board.Chosen);
        if (day.Count == 0) new EmptyState(Ic.Calendar, "releases.none_day") { Compact = true }.Write(ref h);
        else if (board.Query.Form == CalendarForm.B) Times(ref h, day);
        else Covers(ref h, day);
        if (next is { } then)
            new MediaRow([.. board.Of(then).Select(Card)]) { Title = MediaCards.Fill(_texts, "calendar.next", board.DayName(then)), AllHref = board.At(then).Href, Size = board.Size }.Write(ref h);
        FavoriteHearts.Script.Write(ref h);
        h.Close(Tag.Div);
    }

    private void Covers(ref Html h, IReadOnlyList<CalendarRelease> day)
    {
        if (board.Query.Form == CalendarForm.C)
        {
            var lead = day.FirstOrDefault(r => !IsOut(r)) ?? day.FirstOrDefault(r => r.First.BackdropUrl is not null) ?? day[0];
            Banner(lead).Write(ref h);
            day = [.. day.Where(r => r != lead)];
        }
        if (board.Chosen != board.Today) { Grid(ref h, null, day); return; }
        Grid(ref h, "calendar.to_come", [.. day.Where(r => !IsOut(r))]);
        Grid(ref h, "calendar.is_out", [.. day.Where(IsOut)]);
    }

    private void Grid(ref Html h, string? titleKey, IReadOnlyList<CalendarRelease> releases)
    {
        if (releases.Count > 0) new MediaRow([.. releases.Select(Card)]) { TitleKey = titleKey, Wrap = true, Size = board.Size, EagerFirst = FirstSeen }.Write(ref h);
    }

    private void Times(ref Html h, IReadOnlyList<CalendarRelease> day)
    {
        foreach (var at in day.GroupBy(r => board.Time(r.First.ReleasedAt)))
            new MediaItemList([.. at.Select(Item)]) { Title = at.Key is { } time ? Clock(time) : MediaCards.Plain(_texts, "releases.during"), Size = board.Size, EagerFirst = FirstSeen }.Write(ref h);
    }

    // out: its moment has passed, or its day has come where only the day is known
    private bool IsOut(CalendarRelease r) => r.First.ReleasedAt is { } at ? at <= board.Now : r.First.Day <= board.Today;

    private static string Clock(TimeOnly at) => at.ToString("HH:mm", CultureInfo.InvariantCulture);

    private string? When(CalendarRelease r) => board.Time(r.First.ReleasedAt) is { } at ? Clock(at) : null;

    private string What(CalendarRelease r) => r.Unit(_texts) ?? MediaCards.KindWord(_texts, r.First.MediaTypeId, r.First.MediaSubtypeId);

    private MediaPost? Ask(CalendarRelease r) => r.State(board.Today, board.Now) == MediaAvailability.Missing ? new(TitleRequest.Door(r.First.WorkId), TitleRequest.Fields(_here)) : null;

    private LinkButton? Play(CalendarRelease r) => r.First is { MediaAssetId: { } asset, MediaAssetTypeId: { } type } ? MediaCards.Key(type, asset, false) : null;

    private MediaCard Card(CalendarRelease r)
    {
        var (e, play, ask) = (r.First, Play(r), Ask(r));
        return new(e.Title, MediaCards.DetailsHref(e.WorkId))
        {
            Image = MediaCards.Image(e.PosterUrl, MediaCards.PosterWidth), Sources = MediaCards.Sources(e.PosterUrl, MediaCards.PosterWidth), When = When(r), Kind = What(r), KindIcon = MediaCards.KindIcon(e.MediaTypeId, e.MediaSubtypeId),
            Availability = r.State(board.Today, board.Now), Heart = FavoriteHearts.Of(e.WorkId, e.IsWatchlisted, _here),
            CoverHref = play is null ? null : MediaCards.PlayHref(e.MediaAssetTypeId!.Value, e.MediaAssetId!.Value), OverlayIcon = play?.IconName ?? "play", CoverPost = play is null ? ask : null, CoverKey = play is null && ask is not null ? "media.cover.request" : "media.cover.play",
        };
    }

    private MediaItem Item(CalendarRelease r)
    {
        var (e, play, ask) = (r.First, Play(r), Ask(r));
        return new(e.Title, MediaCards.DetailsHref(e.WorkId))
        {
            Image = MediaCards.Image(e.PosterUrl, MediaCards.PosterWidth), Sources = MediaCards.Sources(e.PosterUrl, MediaCards.PosterWidth), Kind = MediaCards.KindWord(_texts, e.MediaTypeId, e.MediaSubtypeId), KindIcon = MediaCards.KindIcon(e.MediaTypeId, e.MediaSubtypeId),
            Facts = [.. new[] { r.Unit(_texts), r.Units == 1 ? e.UnitTitle : null }.OfType<string>()], Languages = MediaCards.Spoken(e.AudioLanguages, e.SubtitleLanguages, null, null, _texts.Language),
            Availability = r.State(board.Today, board.Now), Heart = FavoriteHearts.Of(e.WorkId, e.IsWatchlisted, _here),
            Primary = play, PrimaryPost = play is null ? ask : null, PrimaryPostKey = play is null && ask is not null ? "card.action.request" : null, PrimaryPostIcon = play is null && ask is not null ? Ic.Plus : null,
        };
    }

    private MediaHero Banner(CalendarRelease r)
    {
        var (e, play) = (r.First, Play(r));
        var details = MediaCards.DetailsHref(e.WorkId);
        return new(e.Title, (r.Units == 1 ? e.UnitTitle : null) ?? "")
        {
            Compact = true, Image = MediaCards.Image(e.BackdropUrl, MediaCards.BannerWidth), Sources = MediaCards.Sources(e.BackdropUrl, MediaCards.BannerWidth), Poster = MediaCards.Image(e.PosterUrl, MediaCards.PosterWidth), PosterSources = MediaCards.Sources(e.PosterUrl, MediaCards.PosterWidth),
            Facts = [.. new[] { When(r), What(r) }.OfType<string>()],
            Primary = play ?? new LinkButton(details, "explore.details", ButtonKind.Primary), Secondary = play is null ? null : new LinkButton(details, "explore.details", ButtonKind.Neutral),
        };
    }
}
