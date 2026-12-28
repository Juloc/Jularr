using System.Globalization;
using Base.Ui;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>What every tile of one title shares: where its forms post, the address the person comes back to, the picture a unit without its own gets, and the unit that comes next.</summary>
/// <param name="Here">The address of the page as it is shown (tab, season, view), for the way back after a post and out of a sheet.</param>
/// <param name="Next">The unit the main button opens; its tile is the marked one. Null when nothing comes next.</param>
/// <param name="Ongoing">The person is in the middle of the title: the next unit is named "Als Nächstes" also when it was not begun.</param>
public sealed record TitleUnitContext(long WorkId, string Here, string? Picture, long? Next, bool Ongoing)
{
    /// <summary>The person may start a search for what is missing: an administrator, for a title that is looked for at all.</summary>
    public bool Admin { get; init; }

    /// <summary>Whether the person's AniList list counts an episode as seen; null when nothing is known of it.</summary>
    public Func<decimal, bool>? Counted { get; init; }

    /// <summary>The episodes stand in rows: one that is not here says so in words (a tile has the sign on its picture).</summary>
    public bool Rows { get; init; }

    /// <summary>The person may ask for single episodes of the title.</summary>
    public bool MayAsk { get; init; }

    /// <summary>The person's own two languages, whose flags an episode shows as a card does.</summary>
    public string? First { get; init; }
    public string? Second { get; init; }
}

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

    /// <summary>The hundreds of a long season ("1-100", "101-200"), by the numbers of the units themselves, with how many of each are finished; empty for one that fits.</summary>
    public static SeasonTab[] Blocks(IReadOnlyList<(decimal Number, bool Done)> units, int shown, Func<int, string> href) => units.Count <= BlockSize ? [] :
        [.. units.Chunk(BlockSize).Select((block, at) => new SeasonTab(href(at + 1), Number(block[0].Number) + "\u2013" + Number(block[^1].Number), at == shown, block.Count(unit => unit.Done), block.Length))];

    public static string Number(decimal number) => number.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

    /// <summary>The page about one unit (a sheet on a phone).</summary>
    public static string SheetHref(TitleUnitContext on, long unit, int? season = null) =>
        TitleUnitPage.AddressOf(on.WorkId, unit) + "?" + (season is { } s ? "season=" + s.ToString(CultureInfo.InvariantCulture) + "&" : "") + (on.MayAsk ? "ask=1&" : "") + "back=" + Uri.EscapeDataString(on.Here);

    private static EpisodeSeen Keys(TitleUnitContext on, long unit, EpisodeWord word, bool upTo, bool counted = false) =>
        // a tile has no place for a mark of the app's own: this field is what the stylesheet knows an episode by that AniList counts too
        new(TitleMarkPage.Door(on.WorkId), [.. TitleMarkPage.Fields(on.Here + "#u" + Id(unit), unit, word), .. counted ? new[] { ("anilist", "1") } : []]) { Word = word, UpTo = upTo, SwapParts = [ListPart, HeadPart] };

    /// <summary>"4 · Ein Titel" is a tile's name; an episode without a title is "Folge 4".</summary>
    private static (string Label, string Title) Name(TextSet texts, string key, decimal number, string? title) =>
        string.IsNullOrWhiteSpace(title) || title.Trim() == Number(number) ? (MediaCards.Fill(texts, key, Number(number)), "") : (Number(number), title.Trim());

    /// <summary>What a unit that cannot be opened says: it is still to come, it is being looked for, or it is not there.</summary>
    private static string? State(TextSet texts, bool here, MediaStateType state, bool upcoming, bool asked = false) => here ? null
        : MediaCards.Plain(texts, upcoming ? "title.unit.upcoming" : state == MediaStateType.Requested ? "title.unit.searching" : asked ? "title.unit.asked" : "title.unit.missing");

    /// <summary>
    /// The lines of a unit's "⋮", each of which does what it says: play or read, the mark (or taking it back), everything up to here, from the start for one that was begun, a search for an episode that is missing (an administrator), and what it is about.
    /// The marks send the form of the tile's keys, so they swap the page in place and come back with an undo.
    /// </summary>
    private static MenuItem[] Lines(TitleUnitContext on, long unit, string? play, EpisodeWord word, bool done, bool upTo, bool started, bool markable, bool searchable, string sheet, bool askable = false)
    {
        // the first three are the keys of a row on a computer: what one does first with an episode that is missing is to look for it
        var lines = new List<MenuItem>(6);
        if (askable) lines.Add(MenuItem.Post("title.unit.request", TitleRequest.Door(on.WorkId), Ic.Plus, false, TitleRequest.Fields(on.Here + "#u" + Id(unit), unit)));
        if (searchable && !askable && on.Admin) lines.Add(MenuItem.Post("title.unit.search", WorkActions.SearchStart(on.WorkId) + Id(unit), Ic.Search, false, ("back", on.Here + "#u" + Id(unit))));
        if (play is not null) lines.Add(MenuItem.Link(word == EpisodeWord.Read ? "title.read" : "title.play", play, word == EpisodeWord.Read ? Ic.Book : "play"));
        if (markable) lines.Add(MenuItem.Submit(EpisodeSeen.TextKey(word, undo: done), EpisodeSeen.Field, done ? "false" : "true", done ? Ic.X : Ic.Check));
        if (markable && upTo && !done) lines.Add(MenuItem.Submit("title.up_to_" + word.ToString().ToLowerInvariant(), EpisodeSeen.Field, "upto", Ic.CheckAll));
        if (markable && started && play is not null) lines.Add(MenuItem.Submit("title.restart", "restart", play, Ic.SkipBack));
        lines.Add(MenuItem.Link("title.unit.details", sheet, Ic.Info, dialog: true));
        return [.. lines];
    }

    /// <summary>One edition of a book as a slim row: what it is and in which language, its publisher and year, how far the person is in it; it opens when its file is here.</summary>
    public static EpisodeCard Edition(WorkEditionV1 x, WorkAvailabilityV1? file, WorkDetailsV1 work, long? next, TextSet texts)
    {
        var format = MediaCards.Plain(texts, "title.format." + (x.EditionFormatId ?? (file?.MediaAssetTypeId == MediaAssetType.Audio ? EditionFormat.Audiobook : EditionFormat.Ebook)).ToString().ToLowerInvariant());
        var language = x.LanguageCode is { } code ? TitleHead.Language(texts, code) : null;
        var reads = file?.MediaAssetTypeId is MediaAssetType.Ebook or MediaAssetType.Comic;
        var here = file is not null && file.Id == next && file is { IsCompleted: false, HasProgress: true };
        return new EpisodeCard(format, string.IsNullOrWhiteSpace(x.Name) ? language ?? "" : x.Name + (language is null ? "" : ", " + language))
        {
            Id = "e" + Id(x.Id), KindIcon = x.EditionFormatId is EditionFormat.Audiobook or EditionFormat.AudioPlay || file?.MediaAssetTypeId == MediaAssetType.Audio ? Ic.Headphones : Ic.Book, Aired = Join(x.Publisher, x.ReleaseYear?.ToString(CultureInfo.InvariantCulture)),
            Facts = file is null ? MediaCards.Plain(texts, "title.unit.missing") : file.DurationMs is > 0 and { } length ? TitleHead.Length(texts, (int)Math.Max(1, length / 60000)) : null,
            State = file is null ? EpisodeState.Missing : file.IsCompleted ? EpisodeState.Seen : EpisodeState.New,
            HereText = here ? MediaCards.Fill(texts, reads ? "title.read_percent" : "title.heard_percent", Math.Clamp(work.ProgressPercent, 0, 100)) : null,
            PlayHref = file is null ? null : (reads ? "/Read/" : "/Player/") + Id(file.Id),
        };
    }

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
            Facts = Join(on.Rows ? x.IsCompleted ? MediaCards.Plain(texts, "title.unit.seen") : State(texts, here, x.MediaStateTypeId, x.IsUpcoming, x.IsAsked) : null, minutes is { } m ? MediaCards.Fill(texts, "title.minutes", m) : null), Aired = x.ReleasedOn is { } date ? day(date) : null,
            Summary = TitleHead.Synopsis(x.Overview) is { Length: > 0 } about ? about : null,
            State = x.IsCompleted ? EpisodeState.Seen : here ? EpisodeState.New : EpisodeState.Missing,
            Availability = here ? MediaAvailability.Have : x.IsUpcoming ? MediaAvailability.Upcoming : x.MediaStateTypeId == MediaStateType.Requested ? MediaAvailability.Searching : x.IsAsked ? MediaAvailability.Requested : MediaAvailability.Missing,
            Languages = MediaCards.Spoken(x.AudioLanguages, x.SubtitleLanguages, on.First, on.Second, texts.Language),
            Progress = Percent(x.ResumePositionMs, x.DurationMs, x.IsCompleted), HereText = x.IsCompleted ? null : Here(texts, on, x.MediaAssetId, MediaCards.LeftText(texts, x.ResumePositionMs, x.DurationMs)),
            PlayHref = x.MediaAssetId is { } asset ? "/Player/" + Id(asset) : null, SheetHref = SheetHref(on, x.Id, x.SeasonNumber),
            // what has not aired cannot be marked
            SeenPost = x.IsUpcoming && !here ? null : Keys(on, x.Id, EpisodeWord.Seen, upTo: !first, counted: x.IsCompleted && on.Counted?.Invoke(x.Number) == true),
            MenuItems = Lines(on, x.Id, here ? "/Player/" + Id(x.MediaAssetId!.Value) : null, EpisodeWord.Seen, x.IsCompleted, !first, x.ResumePositionMs is > 0 && !x.IsCompleted, here || !x.IsUpcoming, !here && !x.IsUpcoming, SheetHref(on, x.Id, x.SeasonNumber), on.MayAsk && !here && !x.IsAsked),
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
            Number = title.Length > 0 && x.WorkUnitTypeId != WorkUnitType.Volume ? Number(x.Number) : null,
            MenuItems = Lines(on, x.Id, here ? (reads ? "/Read/" : "/Player/") + Id(x.MediaAssetId!.Value) : null, Word(x.WorkUnitTypeId), x.IsCompleted, !first && !track, percent is not null, here || !x.IsUpcoming, false, SheetHref(on, x.Id)),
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
