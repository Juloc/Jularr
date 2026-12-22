using System.Globalization;
using Base.Ui;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>What every tile of one title shares: where its forms post, the address the person comes back to, the picture a unit without its own gets, and the unit that comes next.</summary>
/// <param name="Here">The address of the page as it is shown (tab, season, view), for the way back after a post and out of a sheet.</param>
/// <param name="Next">The unit the main button opens; its tile is the marked one. Null when nothing comes next.</param>
/// <param name="Ongoing">The person is in the middle of the title: the next unit is named "Als Nächstes" also when it was not begun.</param>
public sealed record TitleUnitContext(long WorkId, string Here, string? Picture, long? Next, bool Ongoing);

/// <summary>The rules that turn the episodes, volumes, chapters and tracks of a title into the tiles of base's <see cref="EpisodeGrid"/>. No database and no page.</summary>
public static class TitleUnits
{
    /// <summary>A very long season is shown a hundred at a time.</summary>
    public const int BlockSize = 100;

    /// <summary>The parts of the page a mark changes: the list and the head (how far the person is, what comes next).</summary>
    public const string ListPart = "title-units", HeadPart = "title-head";

    private const int StillWidth = 500;

    /// <summary>The block that is shown: the asked one, else the one that holds what comes next, else the first. Counted from 0.</summary>
    public static int Block(int count, int? asked, int nextIndex) =>
        asked is { } block && block >= 1 && (block - 1) * BlockSize < count ? block - 1 : nextIndex > 0 ? nextIndex / BlockSize : 0;

    /// <summary>The hundreds of a long season ("1-100", "101-200"), by the numbers of the units themselves; empty for one that fits.</summary>
    public static Chip[] Blocks(IReadOnlyList<decimal> numbers, int shown, Func<int, string> href) => numbers.Count <= BlockSize ? [] :
        [.. numbers.Chunk(BlockSize).Select((block, at) => new Chip(href(at + 1), null, at == shown, Text: Number(block[0]) + "\u2013" + Number(block[^1])))];

    public static string Number(decimal number) => number.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

    /// <summary>The page about one unit (a sheet on a phone).</summary>
    public static string SheetHref(TitleUnitContext on, long unit, int? season = null) =>
        TitleUnitPage.AddressOf(on.WorkId, unit) + "?" + (season is { } s ? "season=" + s.ToString(CultureInfo.InvariantCulture) + "&" : "") + "back=" + Uri.EscapeDataString(on.Here);

    private static EpisodeSeen Keys(TitleUnitContext on, long unit, EpisodeWord word, bool upTo) =>
        new(TitleMarkPage.Door(on.WorkId), [.. TitleMarkPage.Fields(on.Here + "#u" + Id(unit), unit, word)]) { Word = word, UpTo = upTo, SwapParts = [ListPart, HeadPart] };

    /// <summary>"4 · Ein Titel" is a tile's name; an episode without a title is "Folge 4".</summary>
    private static (string Label, string Title) Name(TextSet texts, string key, decimal number, string? title) =>
        string.IsNullOrWhiteSpace(title) || title.Trim() == Number(number) ? (MediaCards.Fill(texts, key, Number(number)), "") : (Number(number), title.Trim());

    /// <summary>What a unit that cannot be opened says: it is still to come, it is being looked for, or it is not there.</summary>
    private static string? State(TextSet texts, bool here, MediaStateType state, bool upcoming) => here ? null
        : MediaCards.Plain(texts, upcoming ? "title.unit.upcoming" : state == MediaStateType.Requested ? "title.unit.searching" : "title.unit.missing");

    private static string? Join(params string?[] facts) => string.Join(" \u00b7 ", facts.OfType<string>()) is { Length: > 0 } line ? line : null;

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static int? Percent(long? position, long? duration, bool done) => !done && position is > 0 && duration is > 0 ? (int)Math.Clamp(position.Value * 100 / duration.Value, 1, 100) : null;

    /// <summary>The marked tile's words: how much is left, else "Als Nächstes" in a title the person is in the middle of; null for every other tile.</summary>
    private static string? Here(TextSet texts, TitleUnitContext on, long? asset, string? left) =>
        asset is null || asset != on.Next ? null : left is not null ? Capital(left) : on.Ongoing ? MediaCards.Plain(texts, "title.unit.next") : null;

    public static EpisodeCard Episode(WorkEpisodeV1 x, TitleUnitContext on, TextSet texts, Func<DateOnly, string> day, bool first)
    {
        var (label, title) = Name(texts, "title.unit.episode", x.Number, x.Title);
        var here = x.MediaAssetId is not null;
        int? minutes = x.RuntimeMinutes is { } known ? known : x.DurationMs is > 0 and { } length ? (int)Math.Max(1, Math.Round(length / 60000d)) : null;
        return new EpisodeCard(label, title)
        {
            Id = "u" + Id(x.Id), Image = MediaCards.Image(x.ImageUrl, StillWidth) ?? on.Picture,
            Facts = Join(minutes is { } m ? MediaCards.Fill(texts, "title.minutes", m) : null, State(texts, here, x.MediaStateTypeId, x.IsUpcoming)), Aired = x.ReleasedOn is { } date ? day(date) : null,
            Summary = TitleHead.Synopsis(x.Overview) is { Length: > 0 } about ? about : null,
            State = x.IsCompleted ? EpisodeState.Seen : here ? EpisodeState.New : EpisodeState.Missing,
            Progress = Percent(x.ResumePositionMs, x.DurationMs, x.IsCompleted), HereText = x.IsCompleted ? null : Here(texts, on, x.MediaAssetId, MediaCards.LeftText(texts, x.ResumePositionMs, x.DurationMs)),
            PlayHref = x.MediaAssetId is { } asset ? "/Player/" + Id(asset) : null, SheetHref = SheetHref(on, x.Id, x.SeasonNumber),
            // what has not aired cannot be marked
            SeenPost = x.IsUpcoming && !here ? null : Keys(on, x.Id, EpisodeWord.Seen, upTo: !first),
        };
    }

    public static EpisodeCard Unit(WorkUnitItemV1 x, TitleUnitContext on, TextSet texts, Func<DateOnly, string> day, bool first)
    {
        var track = x.WorkUnitTypeId == WorkUnitType.Track;
        var (label, title) = Name(texts, x.WorkUnitTypeId switch { WorkUnitType.Chapter => "calendar.unit.chapter", WorkUnitType.Track => "calendar.unit.track", _ => "calendar.unit.volume" }, x.Number, x.Title);
        // a volume says that it is one: "Band 7", its own name after it
        if (!track && title.Length > 0) label = MediaCards.UnitText(texts, x.WorkUnitTypeId, x.Number, null) ?? label;
        var here = x.MediaAssetId is not null;
        var reads = x.MediaAssetTypeId is MediaAssetType.Ebook or MediaAssetType.Comic;
        var percent = x.IsCompleted ? null : x.Progression is > 0 and { } share ? (int)Math.Clamp(Math.Round(share * 100, MidpointRounding.AwayFromZero), 1, 100) : Percent(x.ResumePositionMs, x.DurationMs, false);
        return new EpisodeCard(label, title)
        {
            Id = "u" + Id(x.Id), Image = MediaCards.Image(x.ImageUrl, StillWidth) ?? on.Picture,
            Facts = Join(x.DurationMs is > 0 and { } length ? Clock(length) : null, State(texts, here, x.MediaStateTypeId, x.IsUpcoming)), Aired = x.ReleasedOn is { } date ? day(date) : null,
            State = x.IsCompleted ? EpisodeState.Seen : here ? EpisodeState.New : EpisodeState.Missing, Progress = percent,
            HereText = x.IsCompleted ? null : Here(texts, on, x.MediaAssetId, percent is null ? null : reads ? MediaCards.Fill(texts, "title.read_percent", percent) : MediaCards.LeftText(texts, x.ResumePositionMs, x.DurationMs)),
            PlayHref = x.MediaAssetId is { } asset ? (reads ? "/Read/" : "/Player/") + Id(asset) : null, SheetHref = SheetHref(on, x.Id),
            SeenPost = x.IsUpcoming && !here ? null : Keys(on, x.Id, Word(x.WorkUnitTypeId), upTo: !first && !track),
        };
    }

    public static EpisodeWord Word(WorkUnitType type) => type switch { WorkUnitType.Volume or WorkUnitType.Chapter => EpisodeWord.Read, WorkUnitType.Track => EpisodeWord.Heard, _ => EpisodeWord.Seen };

    /// <summary>The length of a track: "3:41", "1:02:05".</summary>
    public static string Clock(long milliseconds)
    {
        var time = TimeSpan.FromMilliseconds(milliseconds);
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : time.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    /// <summary>What a title without episodes opens next, out of its units: the started one, else the first open one after the last finished, else any open one, else the first again.</summary>
    public static TitleNext? Next(IReadOnlyList<WorkUnitItemV1> units)
    {
        var here = units.Where(unit => unit.MediaAssetId is not null).ToArray();
        var last = -1;
        for (var i = 0; i < units.Count; i++) if (units[i].IsCompleted) last = i;
        var next = here.FirstOrDefault(Started) ?? units.Skip(last + 1).FirstOrDefault(Open) ?? here.FirstOrDefault(Open) ?? here.FirstOrDefault();
        return next is null ? null : new TitleNext(next.MediaAssetId!.Value, next.MediaAssetTypeId!.Value, next.WorkUnitTypeId, next.Number, next.ParentUnitNumber, next.Title, next.ResumePositionMs, next.DurationMs, Started(next), next.IsCompleted) { UnitId = next.Id };

        static bool Open(WorkUnitItemV1 unit) => unit.MediaAssetId is not null && !unit.IsCompleted;
        static bool Started(WorkUnitItemV1 unit) => Open(unit) && (unit.ResumePositionMs is > 0 || unit.Progression is > 0);
    }
}
