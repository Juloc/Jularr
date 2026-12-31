using System.Globalization;
using System.Net;
using System.Text;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Service.Core;
using Microsoft.AspNetCore.Http;

namespace Jularr.Web.Pages;

/// <summary>
/// The one place that turns Jularr's title data (<see cref="LibraryItemV1"/>, <see cref="ContinueItemV1"/>, the titles of the Discover lists) into the media parts of the base (<see cref="MediaCard"/>, <see cref="MediaItem"/>), so Discover, Library, Favorites, Calendar and the details
/// map a card the same way: the cover address (the page's CSP allows only its own address), the availability tag, the person's own language flags, the line over a started title and the addresses. It builds no action: the heart is a part the caller gives.
/// </summary>
public static class MediaCards
{
    /// <summary>The address of a title's page (<see cref="TitlePage"/>).</summary>
    public static string DetailsHref(long workId) => TitlePage.Path + workId.ToString(CultureInfo.InvariantCulture);

    /// <summary>The cover address a page may show: a stored cover stays, a plain http(s) provider address goes through the cover proxy (the CSP is <c>img-src 'self'</c>), anything else is none. <paramref name="width"/> asks for a smaller copy of it.</summary>
    public static string? Image(string? url, int? width = null)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (url.StartsWith(CoverPaths.Prefix, StringComparison.Ordinal)) return width is { } wide ? CoverPaths.Sized(url, wide) : url;
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? CoverPaths.External(url, width) : null;
    }

    /// <summary>The smaller stored copies of a picture up to <paramref name="widest"/> (a cover: 250 and 500 px), so the browser takes the one that fits the size chosen; none when the address has no copies.</summary>
    public static MediaSource[] Sources(string? url, int widest) => string.IsNullOrWhiteSpace(url) ? [] : [.. CoverPaths.Variants(url).Where(v => v.Width <= widest).Select(v => new MediaSource(v.Width, v.Url))];

    /// <summary>Names the pictures a person sees first in the answer's head (<c>Link: rel=preload</c>), so the browser fetches them with the style sheet and before every other picture, not after the page is laid out. Few, else none is first.</summary>
    public static void Preload(HttpContext http, IEnumerable<string?> images)
    {
        foreach (var image in images.OfType<string>().Distinct(StringComparer.Ordinal))
            http.Response.Headers.Append("Link", "<" + image + ">; rel=preload; as=image; fetchpriority=high");
    }

    // a card is at most about 230 px wide: 500 px stay sharp on a phone's display, and a page of 48 covers never loads the originals
    internal const int PosterWidth = 500;
    internal const int BannerWidth = 1280;

    /// <summary>How many genres a row or the banner names.</summary>
    internal const int MostGenres = 2;

    /// <summary>The tag of a title: the state of the data as the base's availability, with the share (Partial) and the count (more than one unit monitored). A missing title the person has not requested can be requested.</summary>
    public static (MediaAvailability Availability, int? Percent, (int Have, int Of)? Count) Availability(MediaAvailabilityState state, MediaStateType? requestState, int available, int monitored)
    {
        switch (state)
        {
            case MediaAvailabilityState.Available or MediaAvailabilityState.ProfileAudio or MediaAvailabilityState.OtherAudio or MediaAvailabilityState.PreferredSubtitles:
                return (MediaAvailability.Have, null, null);
            case MediaAvailabilityState.Partial or MediaAvailabilityState.PartialOtherAudio or MediaAvailabilityState.PartialPreferredSubtitles:
                if (monitored <= 1) return (MediaAvailability.Partial, null, null);
                var have = Math.Clamp(available, 0, monitored);
                return (MediaAvailability.Partial, have * 100 / monitored, (have, monitored));
            case MediaAvailabilityState.Downloading: return (MediaAvailability.Downloading, null, null);
            case MediaAvailabilityState.Searching: return (MediaAvailability.Searching, null, null);
            case MediaAvailabilityState.Requested: return (MediaAvailability.Requested, null, null);
            case MediaAvailabilityState.Missing or MediaAvailabilityState.Paused:
                return (requestState == MediaStateType.NotRequested ? MediaAvailability.Requestable : MediaAvailability.Missing, null, null);
            default: return (MediaAvailability.None, null, null);
        }
    }

    /// <summary>The flags of a title's card: what its files sound like or, for a book, are written in, and what they have as subtitles.</summary>
    public static LanguageFlag[] Languages(LibraryItemV1 x, string? first, string? second) => Languages([.. x.AudioLanguages, .. x.ReadingLanguages], x.SubtitleLanguages, first, second);

    /// <summary>The flags of the person's own languages (first, second; at most two): a language in the audio is a flag, one only in the subtitles a flag with <c>Audio: false</c>, one in neither none. The data holds lower-case codes of two letters; a tag like "pt-BR" is read as "pt".</summary>
    public static LanguageFlag[] Languages(string[] audio, string[] subtitles, string? first, string? second)
    {
        var heard = audio.Select(Code).ToHashSet(StringComparer.Ordinal);
        var read = subtitles.Select(Code).ToHashSet(StringComparer.Ordinal);
        return [.. new[] { Code(first), Code(second) }.Where(code => code.Length > 0).Distinct(StringComparer.Ordinal)
            .Select(code => heard.Contains(code) ? new LanguageFlag(code) : read.Contains(code) ? new LanguageFlag(code, false) : (LanguageFlag?)null)
            .OfType<LanguageFlag>().Take(2)];
    }

    /// <summary>What an episode shows: the flags of the person's own languages as on a card (the interface's while they chose none). One that cannot be heard in any of them leads with the language it has, so it is seen at a glance which episode is not there in the own language.</summary>
    public static LanguageFlag[] Spoken(string[] audio, string[] subtitles, string? first, string? second, string own)
    {
        if (Code(first).Length == 0 && Code(second).Length == 0) first = own;
        var flags = Languages(audio, subtitles, first, second);
        return flags.Any(flag => flag.Audio) || audio.Length == 0 ? flags : [new LanguageFlag(Code(audio[0])), .. flags.Take(1)];
    }

    private static string Code(string? language)
    {
        var code = (language ?? "").Trim().ToLowerInvariant();
        if (LanguageLabel.TwoLetter(code) is { } known) return known;      // files name a language with three letters ("ger"), profiles with two
        var at = code.IndexOfAny(['-', '_']);
        return at > 0 ? code[..at] : code;
    }

    /// <summary>The line over a started title: "S1 · F5 · noch 11 Min." (an episode), "noch 44 Min." (a film or audio), "Band 16" or "57 %" (reading); null when nothing is known.
    /// <paramref name="brief"/> for a narrow cover: beside a unit the time alone, as the bar says that it is what is left.</summary>
    public static string? ContinueText(ContinueItemV1 item, TextSet texts, bool brief = false) =>
        ContinueText(texts, item.MediaAssetTypeId, item.WorkUnitTypeId, item.UnitNumber, item.ParentUnitNumber, item.PositionMs, item.DurationMs, item.Progression, brief);

    private static string? ContinueText(TextSet texts, MediaAssetType asset, WorkUnitType? unitType, decimal? unitNumber, decimal? parentNumber, long position, long? length, decimal? progression, bool brief = false)
    {
        var unit = asset == MediaAssetType.Audio ? null : UnitText(texts, unitType, unitNumber, parentNumber);
        var left = LeftText(texts, position, length, brief && unit is not null ? "card.fact" : "card.left");
        if (left is null && unit is null && progression is > 0 and { } share) left = Fill(texts, "card.read_percent", (int)Math.Round(Math.Clamp(share, 0, 1) * 100, MidpointRounding.AwayFromZero));
        return unit is null ? left : left is null ? unit : unit + " · " + left;
    }

    /// <summary>The unit in words: "S1 · F5", "F5", "Band 16", "Kapitel 3", "Titel 4"; null for a title without units.</summary>
    internal static string? UnitText(TextSet texts, WorkUnitType? type, decimal? number, decimal? parent)
    {
        if (type is null || number is null) return null;
        var n = number.Value.ToString("0.###", CultureInfo.InvariantCulture);
        return type switch
        {
            WorkUnitType.Episode when parent is { } season => Fill(texts, "calendar.unit.episode_of", season.ToString("0.###", CultureInfo.InvariantCulture), n),
            WorkUnitType.Episode => Fill(texts, "calendar.unit.episode", n),
            WorkUnitType.Volume => Fill(texts, "calendar.unit.volume", n),
            WorkUnitType.Chapter => Fill(texts, "calendar.unit.chapter", n),
            WorkUnitType.Track => Fill(texts, "calendar.unit.track", n),
            _ => null,
        };
    }

    /// <summary>What is left of a started file: "noch 11 Min.", "noch 1 Std. 5 Min."; null when it was not started or its length is unknown.</summary>
    internal static string? LeftText(TextSet texts, long? positionMs, long? durationMs, string words = "card.left")
    {
        if (durationMs is not > 0 || positionMs is not > 0 || durationMs <= positionMs) return null;
        // whole minutes round up, so a title is never "0 min left" while something remains
        var minutes = (long)Math.Ceiling((durationMs.Value - positionMs.Value) / 60000d);
        return minutes < 60 ? Fill(texts, words + ".minutes", minutes) : minutes % 60 == 0 ? Fill(texts, words + ".hours", minutes / 60) : Fill(texts, words + ".hours_minutes", minutes / 60, minutes % 60);
    }

    /// <summary>The whole percent of a started title (0 to 100): played share for video and audio, the share read for reading; null when unknown or not started.</summary>
    public static int? ContinuePercent(ContinueItemV1 item)
    {
        if (item.DurationMs is > 0 and { } duration && item.PositionMs > 0) return (int)Math.Clamp(item.PositionMs * 100 / duration, 0, 100);
        return item.Progression is > 0 and { } share ? (int)Math.Clamp(Math.Round(share * 100, MidpointRounding.AwayFromZero), 0, 100) : null;
    }

    /// <summary>What of a series a request asks for ("3" is a season, "4x2" an episode), the first few by name; null for the whole title.</summary>
    internal static string? AskedParts(TextSet texts, string[] keys)
    {
        const int shown = 4;
        if (keys.Length == 0) return null;
        var parts = keys.Take(keys.Length > shown + 1 ? shown : keys.Length).Select(key => key.Split('x') is [var season, var episode] ? Fill(texts, "calendar.unit.episode_of", season, episode)
            : key == "0" ? Plain(texts, "title.specials") : Fill(texts, "title.season", key));
        return string.Join(", ", parts) + (keys.Length > shown + 1 ? " +" + (keys.Length - shown).ToString(CultureInfo.InvariantCulture) : "");
    }

    internal static string Plain(TextSet texts, string key) => WebUtility.HtmlDecode(Encoding.UTF8.GetString(texts.Get(key)));

    internal static string Fill(TextSet texts, string key, params object[] args) => string.Format(CultureInfo.InvariantCulture, Plain(texts, key), args);

    internal static string KindWord(TextSet texts, MediaType type, MediaSubtype? subtype) =>
        Plain(texts, subtype is { } sub ? "works.kind." + sub.ToString().ToLowerInvariant() : WorkPage.KindKey(type));

    /// <summary>The icon of a kind: anime, manga and light novels have their own.</summary>
    public static string KindIcon(MediaType? type, MediaSubtype? subtype = null) => subtype switch
    {
        MediaSubtype.Anime => Ic.Star, MediaSubtype.Manga => Ic.Manga, MediaSubtype.LightNovel => Ic.Novel,
        _ => type switch { MediaType.Series => Ic.Tv, MediaType.Book => Ic.Book, MediaType.Music => Ic.Music, MediaType.Game => Ic.Gamepad, _ => Ic.Film },
    };

    private static string? Year(int? year) => year?.ToString(CultureInfo.InvariantCulture);

    // "12 Folgen", "8 Bände", "10 Titel": the units in their plural; a film and a single unit have no such fact
    internal static string[] UnitFact(TextSet texts, MediaType type, int units) => units > 1 && type switch { MediaType.Series => "episodes", MediaType.Book => "volumes", MediaType.Music => "tracks", _ => null } is { } word
        ? [Fill(texts, "card.fact." + word, units)] : [];

    // the one fact of a row that helps to choose: how much there is of it ("24 Folgen", "8 Bände", "10 Titel"), else how long it is ("1 Std. 41 Min."); none when neither is known
    private static string[] Facts(LibraryItemV1 x, TextSet texts)
    {
        if (UnitFact(texts, x.MediaTypeId, x.UnitCount ?? x.MonitoredUnits) is [{ } size]) return [size];
        if (x.RuntimeMinutes is not (> 0 and { } minutes)) return [];
        return [minutes < 60 ? Fill(texts, "card.fact.minutes", minutes) : minutes % 60 == 0 ? Fill(texts, "card.fact.hours", minutes / 60) : Fill(texts, "card.fact.hours_minutes", minutes / 60, minutes % 60)];
    }

    internal static string OneDecimal(TextSet texts, decimal number)
    {
        Span<char> buffer = stackalloc char[Format.BufferSize];
        return new string(buffer[..Format.Number(buffer, (double)number, 1, texts.Format)]);
    }

    // the one key of a row: play, read or listen by the type of the file that is next; none without a file
    internal static LinkButton? Primary(LibraryItemV1 x)
    {
        if (x.PlayAssetId is not { } asset || x.PlayAssetTypeId is not { } type) return null;
        return Key(type, asset, x.ProgressStateId == ProgressStateType.InProgress);
    }

    /// <summary>The same as a line of a menu.</summary>
    internal static MenuItem? PrimaryLine(LibraryItemV1 x) =>
        x is { PlayAssetId: { } asset, PlayAssetTypeId: { } type } ? MenuItem.Link(KeyWord(type, x.ProgressStateId == ProgressStateType.InProgress), PlayHref(type, asset), IsReading(type) ? Ic.Book : "play") : null;

    private static LinkButton Key(MediaAssetType type, long asset, bool started) => new(PlayHref(type, asset), KeyWord(type, started), ButtonKind.Primary) { IconName = IsReading(type) ? Ic.Book : "play" };

    private static string KeyWord(MediaAssetType type, bool started) => IsReading(type) ? started ? "card.action.continue_reading" : "card.action.read"
        : type == MediaAssetType.Audio ? "card.action.listen" : started ? "card.action.continue_watching" : "card.action.play";

    private static bool IsReading(MediaAssetType type) => type is MediaAssetType.Ebook or MediaAssetType.Comic;

    /// <summary>Where a file opens: a film or an episode in the player, music and audiobooks in the bar of the frame, a book in the reader, a game on its screen.</summary>
    internal static string PlayHref(MediaAssetType type, long asset) => type == MediaAssetType.Video ? VideoPage.AddressOf(asset)
        : IsReading(type) ? ReaderPage.AddressOf(asset)
        : type == MediaAssetType.Game ? "/play/" + asset.ToString(CultureInfo.InvariantCulture)
        : ListenPage.AddressOf(asset);

    // An album has a square cover; among other kinds every card keeps the same shape.
    private static MediaShape Shape(MediaType type, bool mixed) => type == MediaType.Music && !mixed ? MediaShape.Square : MediaShape.Poster;

    /// <summary>A card of a title of the library, the watchlist or a collection. <paramref name="mixed"/> (several kinds on one page) shows the kind as an icon.
    /// <paramref name="selected"/> not null is the select mode: the card has a check box <c>id</c> with the work's id (ticked when true) in place of the availability tag.
    /// With <paramref name="back"/> (the page's own address) the cover does what its round key says: it plays or reads what is here and requests what can be requested; the title leads to the details.
    /// <paramref name="library"/>: the page only holds what is there, so only a title that is there in part says so.</summary>
    public static MediaCard Card(LibraryItemV1 x, TextSet texts, bool mixed, string detailsHref, LanguageFlag[]? langs, MediaHeart? heart = null, bool? selected = null, int? rank = null, string? back = null, bool library = false, string? when = null, MenuItem? line = null)
    {
        var (availability, percent, count) = selected is null ? Availability(x.AvailabilityStateId, x.MediaStateTypeId, x.AvailableUnits, x.MonitoredUnits) : (MediaAvailability.None, null, null);
        var play = back is not null && selected is null && (availability is MediaAvailability.Have or MediaAvailability.Partial) && x.PlayAssetId is { } asset && x.PlayAssetTypeId is { } type ? PlayHref(type, asset) : null;
        var asks = back is not null && selected is null && availability == MediaAvailability.Requestable;
        // an album's card plays it whole and can put it on a playlist
        var album = x.MediaTypeId == MediaType.Music && play is not null;
        return new MediaCard(x.Title, detailsHref)
        {
            MenuItems = [.. album ? [MenuItem.Link("listen.add", PlaylistAddPage.Album(x.Id, back!), Ic.Plus, dialog: true)] : Array.Empty<MenuItem>(), .. line is { } more ? [more] : Array.Empty<MenuItem>()], When = when,
            Shape = Shape(x.MediaTypeId, mixed),
            Image = Image(x.PosterUrl, PosterWidth), Sources = Sources(x.PosterUrl, PosterWidth), Kind = KindWord(texts, x.MediaTypeId, x.MediaSubtypeId), KindIcon = KindIcon(x.MediaTypeId, x.MediaSubtypeId), KindAsIcon = mixed, Year = Year(x.ReleaseYear),
            Availability = availability, HaveUnsaid = library, AvailabilityPercent = percent, AvailabilityCount = count, Languages = langs,
            Progress = x.ProgressStateId == ProgressStateType.InProgress ? Math.Clamp(x.ProgressPercent, 0, 100) : null, Heart = heart,
            CoverHref = album ? null : play, CoverPost = asks ? new MediaPost(TitleRequest.Door(x.Id), TitleRequest.Fields(back!)) : album ? new MediaPost(TitlePlayPage.Door(x.Id), ("back", back!)) : null,
            CoverKey = asks ? "media.cover.request" : "media.cover.play",
            OverlayIcon = x.PlayAssetTypeId is { } kind && IsReading(kind) ? Ic.Book : "play",
            Rank = rank, SelectName = selected is null ? null : "id", Value = x.Id.ToString(CultureInfo.InvariantCulture), Selecting = selected is not null, Selected = selected == true,
        };
    }

    /// <summary>A started title: its cover with the key that goes on (<see cref="PlayHref"/>), the heart and a thin bar; how far the person is stands with the title.</summary>
    public static MediaCard Started(ContinueItemV1 x, TextSet texts, bool mixed, string detailsHref, MediaHeart? heart, string? back = null, MenuItem? line = null)
    {
        var reading = x.MediaAssetTypeId is MediaAssetType.Ebook or MediaAssetType.Comic;
        return new MediaCard(x.Title, detailsHref)
        {
            Shape = Shape(x.MediaTypeId, mixed),
            Image = Image(x.PosterUrl, PosterWidth), Sources = Sources(x.PosterUrl, PosterWidth), Kind = KindWord(texts, x.MediaTypeId, x.MediaSubtypeId), KindIcon = KindIcon(x.MediaTypeId, x.MediaSubtypeId), KindAsIcon = true,
            Started = true, ProgressText = ContinueText(x, texts, brief: true),
            Progress = ContinuePercent(x), OverlayIcon = reading ? Ic.Book : "play", Heart = heart,
            MenuItems = [.. x.MediaTypeId == MediaType.Music && back is not null ? [MenuItem.Link("listen.add", PlaylistAddPage.Album(x.WorkId, back), Ic.Plus, dialog: true)] : Array.Empty<MenuItem>(), .. line is { } more ? [more] : Array.Empty<MenuItem>()],
            CoverHref = PlayHref(x.MediaAssetTypeId, x.MediaAssetId),
        };
    }

    /// <summary>A card of a title its catalog recommends: whether it is here, asked for or can be requested.</summary>
    public static MediaCard Card(DiscoverItemV1 x, TextSet texts) => new(x.Title, DetailsHref(x.WorkId))
    {
        Image = Image(x.PosterUrl, PosterWidth), Sources = Sources(x.PosterUrl, PosterWidth), Kind = KindWord(texts, x.MediaTypeId, null), KindIcon = KindIcon(x.MediaTypeId), Year = Year(x.ReleaseYear),
        Availability = x.MediaStateTypeId switch { MediaStateType.Available => MediaAvailability.Have, MediaStateType.Requested => MediaAvailability.Requested, _ => MediaAvailability.Requestable },
    };

    /// <summary>The same title as a list item with everything known about it: rating (scale 10, one decimal in the language's form), at most two genres, description, its length or how much there is of it, how far the person is and the key that goes on.
    /// The title needs its details (<c>includeDetails</c>) for more than the rating and the monitored units. With <paramref name="back"/> (the page's own address) a title that is not here has the key that requests it.</summary>
    public static MediaItem Item(LibraryItemV1 x, TextSet texts, bool mixed, string detailsHref, LanguageFlag[]? langs, MediaHeart? heart = null, int? rank = null, string[]? genres = null, string? back = null, bool? selected = null, bool library = false, string? when = null, MenuItem? line = null)
    {
        var (availability, percent, count) = Availability(x.AvailabilityStateId, x.MediaStateTypeId, x.AvailableUnits, x.MonitoredUnits);
        var started = x.ProgressStateId == ProgressStateType.InProgress;
        var main = selected is null ? Primary(x) : null;
        var asks = selected is null && main is null && back is not null && availability == MediaAvailability.Requestable;
        var genre = string.Join(", ", GenreWords.Shown(texts, x.Genres ?? genres ?? []).Take(MostGenres)) is { Length: > 0 } named ? named : null;
        string[] facts = count is null ? Facts(x, texts) : [];
        // a sign alone in its line says little: with nothing else known the kind is a word
        var said = x.ReleaseYear is not null || genre is not null || Rating(x, texts) is not null || facts.Length > 0;
        return new MediaItem(x.Title, detailsHref)
        {
            Image = Image(x.PosterUrl, PosterWidth), Sources = Sources(x.PosterUrl, PosterWidth), Kind = KindWord(texts, x.MediaTypeId, x.MediaSubtypeId), KindIcon = KindIcon(x.MediaTypeId, x.MediaSubtypeId), KindAsIcon = mixed && said, Year = Year(x.ReleaseYear),
            Rating = Rating(x, texts),
            Rank = rank, Genre = genre, Text = TitleHead.Synopsis(x.Overview) is { Length: > 0 } text ? text : null,
            // "6 of 12" on the tag has said how much there is
            Facts = facts, Primary = main,
            PrimaryPost = asks ? new MediaPost(TitleRequest.Door(x.Id), TitleRequest.Fields(back!)) : null, PrimaryPostKey = asks ? "card.action.request" : null, PrimaryPostIcon = asks ? Ic.Plus : null,
            Availability = library && availability == MediaAvailability.Have ? MediaAvailability.None : availability, AvailabilityPercent = percent, AvailabilityCount = count, Languages = langs,
            Progress = started ? Math.Clamp(x.ProgressPercent, 0, 100) : null,
            ProgressText = started && x.PlayAssetTypeId is { } asset ? ContinueText(texts, asset, x.PlayUnitTypeId, x.PlayUnitNumber, x.PlayParentUnitNumber, x.PositionMs ?? 0, x.DurationMs, x.Progression) : null,
            Heart = heart, When = when, MenuItems = line is { } more ? [more] : null, SelectName = selected is null ? null : "id", Value = x.Id.ToString(CultureInfo.InvariantCulture), Selecting = selected is not null, Selected = selected == true,
        };
    }

    // two to three lines on a wide screen, three to four on a phone
    private const int BannerText = 170;

    /// <summary>The banner of a title: rating, kind, year, at most two genres, the start of its description, the key that fits (play, read or listen to what is here; request what is not) and "Details".
    /// The request leads back to <paramref name="back"/>, the page's own address.</summary>
    public static MediaHero Hero(DiscoverStoredItemV1 x, TextSet texts, string detailsHref, string back)
    {
        var main = Primary(x);
        var ask = main is null && Availability(x.AvailabilityStateId, x.MediaStateTypeId, x.AvailableUnits, x.MonitoredUnits).Availability == MediaAvailability.Requestable
            ? new PostButton(TitleRequest.Door(x.Id), "card.action.request") { Kind = ButtonKind.Primary, Mini = false, IconName = Ic.Plus, Fields = TitleRequest.Fields(back) } : null;
        return new MediaHero(x.Title, Short(TitleHead.Synopsis(x.Overview), BannerText))
        {
            Compact = true, Image = Image(x.BackdropUrl, BannerWidth), Sources = Sources(x.BackdropUrl, BannerWidth), Poster = Image(x.PosterUrl, PosterWidth), PosterSources = Sources(x.PosterUrl, PosterWidth), Rating = Rating(x, texts),
            Facts = [.. new[] { KindWord(texts, x.MediaTypeId, x.MediaSubtypeId), Year(x.ReleaseYear) }.OfType<string>(), .. GenreWords.Shown(texts, x.Genres ?? GenreWords.Of(x.GenreIds)).Take(MostGenres)],
            Primary = main ?? (ask is null ? new LinkButton(detailsHref, "explore.details", ButtonKind.Primary) : null), PrimaryPost = ask,
            Secondary = main is null && ask is null ? null : new LinkButton(detailsHref, "explore.details", ButtonKind.Neutral),
        };
    }

    /// <summary>Whether a title can stand in the banner: it has a wide picture or at least a cover.</summary>
    public static bool HasBanner(DiscoverStoredItemV1 x) => BannerPicture(x) is not null;

    /// <summary>The picture behind a banner's words: the wide one, else the smallest copy of the cover (a book, an album, a game), as <see cref="MediaHero"/> chooses it.</summary>
    public static string? BannerPicture(DiscoverStoredItemV1 x) => Image(x.BackdropUrl, BannerWidth) ?? (Sources(x.PosterUrl, PosterWidth) is [var small, ..] ? small.Src : Image(x.PosterUrl, PosterWidth));

    /// <summary>The start of a text in whole words: up to the last sentence that fits when that is more than two thirds of it, else cut with "…".</summary>
    public static string Short(string text, int longest)
    {
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length <= longest) return text;
        var cut = text[..(longest + 1)];
        var end = cut.LastIndexOfAny(['.', '!', '?']);
        while (end > 0 && end + 1 < cut.Length && cut[end + 1] != ' ') end = cut.LastIndexOfAny(['.', '!', '?'], end - 1);
        if (end > longest * 2 / 3 && end < longest) return cut[..(end + 1)];
        var word = cut.LastIndexOf(' ');
        return cut[..(word > 0 ? word : longest)].TrimEnd(' ', ',', ';', ':', '-', '–') + "…";
    }

    private static string? Rating(LibraryItemV1 x, TextSet texts) => x.Rating is > 0 and { } rating ? OneDecimal(texts, rating) : null;

    /// <summary>A started title as a list item, with the same line and share as its card and the key that goes on.</summary>
    public static MediaItem Item(ContinueItemV1 x, TextSet texts, bool mixed, string detailsHref, MediaHeart? heart = null, MenuItem? line = null)
    {
        var (percent, said) = (ContinuePercent(x), ContinueText(x, texts));
        return new(x.Title, detailsHref)
        {
            Image = Image(x.PosterUrl, PosterWidth), Sources = Sources(x.PosterUrl, PosterWidth), Kind = KindWord(texts, x.MediaTypeId, x.MediaSubtypeId), KindIcon = KindIcon(x.MediaTypeId, x.MediaSubtypeId), KindAsIcon = mixed, Year = Year(x.ReleaseYear),
            // the next episode is not begun: it has no bar to stand beside
            Progress = percent, ProgressText = said, Facts = percent is null && said is not null ? [said] : [], Primary = Key(x.MediaAssetTypeId, x.MediaAssetId, true), Heart = heart, MenuItems = line is { } more ? [more] : null,
        };
    }
}
