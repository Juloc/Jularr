using System.Globalization;
using System.Net;
using System.Text;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Library.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The one place that turns Jularr's title data (<see cref="LibraryItemV1"/>, <see cref="ContinueItemV1"/>) into the media parts of the base (<see cref="MediaCard"/>, <see cref="MediaItem"/>), so Discover, Library, Favorites, Calendar and the details
/// map a card the same way: the cover address (the page's CSP allows only its own address), the availability tag, the person's own language flags, the line over a started title and the addresses. It builds no action: the heart is a part the caller gives.
/// </summary>
public static class MediaCards
{
    /// <summary>The address of a title's details: the one place to change when the details page moves (to <see cref="TitlePage"/>, once that page has the episodes).</summary>
    public static string DetailsHref(long workId) => TitlePage.Path + workId.ToString(CultureInfo.InvariantCulture);

    /// <summary>The cover address a page may show: a stored cover stays, a plain http(s) provider address goes through the cover proxy (the CSP is <c>img-src 'self'</c>), anything else is none. <paramref name="width"/> asks for a smaller copy of it.</summary>
    public static string? Image(string? url, int? width = null)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (url.StartsWith(CoverPaths.Prefix, StringComparison.Ordinal)) return width is { } wide ? CoverPaths.Sized(url, wide) : url;
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? CoverPaths.External(url, width) : null;
    }

    // a card is at most about 230 px wide: 500 px stay sharp on a phone's display, and a page of 48 covers never loads the originals
    private const int PosterWidth = 500;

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

    /// <summary>The flags of the person's own languages (first, second; at most two): a language in the audio is a flag, one only in the subtitles a flag with <c>Audio: false</c>, one in neither none. The data holds lower-case codes of two letters; a tag like "pt-BR" is read as "pt".</summary>
    public static LanguageFlag[] Languages(string[] audio, string[] subtitles, string? first, string? second)
    {
        var heard = audio.Select(Code).ToHashSet(StringComparer.Ordinal);
        var read = subtitles.Select(Code).ToHashSet(StringComparer.Ordinal);
        return [.. new[] { Code(first), Code(second) }.Where(code => code.Length > 0).Distinct(StringComparer.Ordinal)
            .Select(code => heard.Contains(code) ? new LanguageFlag(code) : read.Contains(code) ? new LanguageFlag(code, false) : (LanguageFlag?)null)
            .OfType<LanguageFlag>().Take(2)];
    }

    private static string Code(string? language)
    {
        var code = (language ?? "").Trim().ToLowerInvariant();
        var at = code.IndexOfAny(['-', '_']);
        return at > 0 ? code[..at] : code;
    }

    /// <summary>The line over a started title: "S1 · F5 · noch 11 Min." (an episode), "noch 44 Min." (a film or audio), "Band 16" or "57 %" (reading); null when nothing is known.</summary>
    public static string? ContinueText(ContinueItemV1 item, TextSet texts)
    {
        var unit = item.MediaAssetTypeId == MediaAssetType.Audio ? null : UnitText(texts, item.WorkUnitTypeId, item.UnitNumber, item.ParentUnitNumber);
        var left = LeftText(texts, item.PositionMs, item.DurationMs);
        if (left is null && unit is null && item.Progression is > 0 and { } share) left = Fill(texts, "card.read_percent", (int)Math.Round(Math.Clamp(share, 0, 1) * 100, MidpointRounding.AwayFromZero));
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
    internal static string? LeftText(TextSet texts, long? positionMs, long? durationMs)
    {
        if (durationMs is not > 0 || positionMs is not > 0 || durationMs <= positionMs) return null;
        // whole minutes round up, so a title is never "0 min left" while something remains
        var minutes = (long)Math.Ceiling((durationMs.Value - positionMs.Value) / 60000d);
        return minutes < 60 ? Fill(texts, "card.left.minutes", minutes) : minutes % 60 == 0 ? Fill(texts, "card.left.hours", minutes / 60) : Fill(texts, "card.left.hours_minutes", minutes / 60, minutes % 60);
    }

    /// <summary>The whole percent of a started title (0 to 100): played share for video and audio, the share read for reading; null when unknown or not started.</summary>
    public static int? ContinuePercent(ContinueItemV1 item)
    {
        if (item.DurationMs is > 0 and { } duration && item.PositionMs > 0) return (int)Math.Clamp(item.PositionMs * 100 / duration, 0, 100);
        return item.Progression is > 0 and { } share ? (int)Math.Clamp(Math.Round(share * 100, MidpointRounding.AwayFromZero), 0, 100) : null;
    }

    internal static string Plain(TextSet texts, string key) => WebUtility.HtmlDecode(Encoding.UTF8.GetString(texts.Get(key)));

    internal static string Fill(TextSet texts, string key, params object[] args) => string.Format(CultureInfo.InvariantCulture, Plain(texts, key), args);

    internal static string KindWord(TextSet texts, MediaType type, MediaSubtype? subtype) =>
        Plain(texts, subtype is { } sub ? "works.kind." + sub.ToString().ToLowerInvariant() : WorkPage.KindKey(type));

    /// <summary>The icon of a kind: anime, manga and light novels have their own.</summary>
    public static string KindIcon(MediaType? type, MediaSubtype? subtype = null) => subtype switch
    {
        MediaSubtype.Anime => Ic.Spark, MediaSubtype.Manga => Ic.Manga, MediaSubtype.LightNovel => Ic.Novel,
        _ => type switch { MediaType.Series => Ic.Monitor, MediaType.Book => Ic.Book, MediaType.Music => Ic.Music, MediaType.Game => Ic.Gamepad, _ => Ic.Video },
    };

    // "12 Folgen", "8 Bände", "10 Titel": the monitored units in their plural; a film (no units, no length in the data) has no fact
    internal static string[] UnitFact(TextSet texts, MediaType type, int units) => units > 1 && type switch { MediaType.Series => "episodes", MediaType.Book => "volumes", MediaType.Music => "tracks", _ => null } is { } word
        ? [Fill(texts, "card.fact." + word, units)] : [];

    private static string? Year(int? year) => year?.ToString(CultureInfo.InvariantCulture);

    /// <summary>A card of a title of the library, the watchlist or a collection. <paramref name="mixed"/> (several kinds on one page) shows the kind as an icon.</summary>
    public static MediaCard Card(LibraryItemV1 x, TextSet texts, bool mixed, string detailsHref, LanguageFlag[]? langs, MediaHeart? heart = null)
    {
        var (availability, percent, count) = Availability(x.AvailabilityStateId, x.MediaStateTypeId, x.AvailableUnits, x.MonitoredUnits);
        return new MediaCard(x.Title, detailsHref)
        {
            Image = Image(x.PosterUrl, PosterWidth), Kind = KindWord(texts, x.MediaTypeId, x.MediaSubtypeId), KindIcon = KindIcon(x.MediaTypeId, x.MediaSubtypeId), KindAsIcon = mixed, Year = Year(x.ReleaseYear),
            Availability = availability, AvailabilityPercent = percent, AvailabilityCount = count, Languages = langs,
            Progress = x.ProgressStateId == ProgressStateType.InProgress ? Math.Clamp(x.ProgressPercent, 0, 100) : null, Heart = heart,
        };
    }

    /// <summary>A card of a started title: the cover plays or reads it (<c>/Player/</c> or <c>/Read/</c> of the asset), the title leads to the details.</summary>
    public static MediaCard Card(ContinueItemV1 x, TextSet texts, bool mixed, string detailsHref, LanguageFlag[]? langs = null, MediaHeart? heart = null)
    {
        var reading = x.MediaAssetTypeId is MediaAssetType.Ebook or MediaAssetType.Comic;
        return new MediaCard(x.Title, detailsHref)
        {
            Image = Image(x.PosterUrl, PosterWidth), Kind = KindWord(texts, x.MediaTypeId, x.MediaSubtypeId), KindIcon = KindIcon(x.MediaTypeId, x.MediaSubtypeId), KindAsIcon = mixed, Year = Year(x.ReleaseYear), Languages = langs,
            Progress = ContinuePercent(x), Overlay = ContinueText(x, texts), OverlayIcon = reading ? Ic.Book : "play", Heart = heart,
            CoverHref = (reading ? "/Read/" : "/Player/") + x.MediaAssetId.ToString(CultureInfo.InvariantCulture),
        };
    }

    /// <summary>The same title as a list item, with its rating (scale 10, one decimal) and its facts (how many units are monitored, as the unit word in the plural, when more than one).</summary>
    public static MediaItem Item(LibraryItemV1 x, TextSet texts, bool mixed, string detailsHref, LanguageFlag[]? langs, MediaHeart? heart = null)
    {
        var (availability, percent, count) = Availability(x.AvailabilityStateId, x.MediaStateTypeId, x.AvailableUnits, x.MonitoredUnits);
        return new MediaItem(x.Title, detailsHref)
        {
            Image = Image(x.PosterUrl, PosterWidth), Kind = KindWord(texts, x.MediaTypeId, x.MediaSubtypeId), KindIcon = KindIcon(x.MediaTypeId, x.MediaSubtypeId), KindAsIcon = mixed, Year = Year(x.ReleaseYear),
            Rating = x.Rating is > 0 and { } rating ? rating.ToString("0.0", CultureInfo.InvariantCulture) : null,
            Facts = UnitFact(texts, x.MediaTypeId, x.MonitoredUnits),
            Availability = availability, AvailabilityPercent = percent, AvailabilityCount = count, Languages = langs,
            Progress = x.ProgressStateId == ProgressStateType.InProgress ? Math.Clamp(x.ProgressPercent, 0, 100) : null, Heart = heart,
        };
    }
}
