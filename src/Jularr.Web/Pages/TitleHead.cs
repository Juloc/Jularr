using System.Globalization;
using System.Text.RegularExpressions;
using Base.Ui;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>What the main button of a title opens. <paramref name="Started"/>: the person was in the middle of it; <paramref name="Done"/>: everything here is finished, so it begins again.</summary>
public sealed record TitleNext(long AssetId, MediaAssetType Asset, WorkUnitType? Unit, decimal? Number, decimal? Parent, string? UnitTitle, long? PositionMs, long? DurationMs, bool Started, bool Done)
{
    /// <summary>The episode, volume or track itself; null for a title that is one file.</summary>
    public long? UnitId { get; init; }

    public bool Reads => Asset is MediaAssetType.Ebook or MediaAssetType.Comic;

    public string Href => (Asset == MediaAssetType.Game ? "/play/" : Reads ? "/Read/" : "/Player/") + AssetId.ToString(CultureInfo.InvariantCulture);
}

/// <summary>The rules of the head of a title's page, apart from the page: which season and file come next, and the words of the banner (tags, progress, main button) out of the data. No database and no markup.</summary>
public static partial class TitleHead
{
    /// <summary>The season the person is in: the last one with a finished episode, or the next one with something here when that is finished; else the first. Specials (season 0) never count.</summary>
    public static int? CurrentSeason(IReadOnlyList<WorkSeasonV1> seasons)
    {
        var numbered = seasons.Where(season => season.SeasonNumber != 0).OrderBy(season => season.SeasonNumber).ToArray();
        if (numbered.Length == 0) return seasons.Count > 0 ? seasons[0].SeasonNumber : null;
        var last = Array.FindLastIndex(numbered, season => season.WatchedCount > 0);
        if (last < 0) return numbered[0].SeasonNumber;
        if (numbered[last].WatchedCount >= numbered[last].EpisodeCount && last + 1 < numbered.Length && numbered[last + 1].AvailableCount > 0) last++;
        return numbered[last].SeasonNumber;
    }

    /// <summary>The episode that plays next in a season: the one in the middle of which the person is, else the first open one after the last finished, else any open one, else the first again. Null when none is here.</summary>
    public static TitleNext? NextEpisode(IReadOnlyList<WorkEpisodeV1> episodes)
    {
        var last = -1;
        for (var i = 0; i < episodes.Count; i++) if (episodes[i].IsCompleted) last = i;
        var here = episodes.Where(episode => episode.MediaAssetId is not null).ToArray();
        var next = here.FirstOrDefault(Started) ?? episodes.Skip(last + 1).FirstOrDefault(Open) ?? here.FirstOrDefault(Open) ?? here.FirstOrDefault();
        return next is null ? null : new TitleNext(next.MediaAssetId!.Value, MediaAssetType.Video, WorkUnitType.Episode, next.Number, next.SeasonNumber, next.Title, next.ResumePositionMs, next.DurationMs, Started(next), next.IsCompleted) { UnitId = next.Id };

        static bool Open(WorkEpisodeV1 episode) => episode.MediaAssetId is not null && !episode.IsCompleted;
        static bool Started(WorkEpisodeV1 episode) => Open(episode) && episode.ResumePositionMs is > 0;
    }

    /// <summary>The file that opens next for a title without seasons (film, volumes, tracks, game): the started one, else the first open one, else the first again. Null when nothing here can be opened.</summary>
    public static TitleNext? NextFile(IEnumerable<WorkAvailabilityV1> files)
    {
        var here = files.Where(file => file.IsAvailable && (file.MediaAssetTypeId != MediaAssetType.Game || file.IsEmulated)).ToArray();
        var next = here.FirstOrDefault(Started) ?? here.FirstOrDefault(file => !file.IsCompleted) ?? here.FirstOrDefault();
        return next is null ? null : new TitleNext(next.Id, next.MediaAssetTypeId, next.WorkUnitTypeId, next.UnitNumber, next.ParentUnitNumber, next.UnitTitle, next.ResumePositionMs, next.DurationMs, Started(next), next.IsCompleted) { UnitId = next.WorkUnitId };

        static bool Started(WorkAvailabilityV1 file) => !file.IsCompleted && (file.HasProgress || file.ResumePositionMs is > 0);
    }

    /// <summary>Who made a book or an album: they are named under its title.</summary>
    public static bool IsMaker(PersonRole role) => role is PersonRole.Author or PersonRole.Illustrator or PersonRole.Artist;

    /// <summary>The line under the name of a book ("von Ada Morland") or of an album (its artist); null for every other title and when nobody is known.</summary>
    public static string? Byline(WorkDetailsV1 work, IReadOnlyList<WorkCreditV1> credits, TextSet texts)
    {
        if (work.MediaTypeId is not (MediaType.Book or MediaType.Music)) return null;
        var names = string.Join(", ", credits.Where(credit => IsMaker(credit.PersonRoleId)).Select(credit => credit.Name).Distinct().Take(3));
        return names.Length == 0 ? null : work.MediaTypeId == MediaType.Music ? names : MediaCards.Fill(texts, "title.by", names);
    }

    /// <summary>A language in the words of the person's own ("Japanisch"), else as it calls itself, else its code.</summary>
    public static string Language(TextSet texts, string code)
    {
        var known = LanguageLabel.TwoLetter(code) ?? code.ToLowerInvariant();
        return texts.Has("langname." + known) ? MediaCards.Plain(texts, "langname." + known) : LanguageLabel.Name(known) ?? code;
    }

    /// <summary>The summary without what a catalog adds for itself: a closing "(Source: ...)" or "[Written by ...]".</summary>
    public static string Synopsis(string? overview) => overview is null ? "" : CatalogNote().Replace(overview, "").Trim();

    [GeneratedRegex(@"(\s*[\(\[]\s*(source|quelle|written by)\b[^\)\]]*[\)\]])+\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CatalogNote();

    /// <summary>The line of facts under the name: kind, year, first genre, size, rating with its catalog (a link to the title on AniList where it is known there) and a German dub. What is there of it is the banner's own part.</summary>
    public static IEnumerable<MediaTag> Tags(WorkDetailsV1 work, int units, TextSet texts)
    {
        yield return new MediaTag(MediaCards.KindWord(texts, work.MediaTypeId, work.MediaSubtypeId));
        if (work.ReleaseYear is { } year) yield return new MediaTag(year.ToString(CultureInfo.InvariantCulture));
        if (work.Genres?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault(word => !GenreWords.IsAdult(word)) is { } genre) yield return new MediaTag(GenreWords.Shown(texts, genre));
        if (Size(work, units, texts) is { } size) yield return new MediaTag(size);
        if (work.Rating is > 0 and { } rating) yield return new MediaTag(MediaCards.OneDecimal(texts, rating), Catalog(work.RatingSource), Ic.Star, Href: work.RatingSource == "anilist" ? AniListHref(work) : null);
        if (work.HasGermanDub) yield return new MediaTag(MediaCards.Plain(texts, "title.german"));
    }

    /// <summary>How long or how much a title is: "1 Std. 41 Min.", "25 Folgen", "18 Bände"; null when nobody says.</summary>
    public static string? Size(WorkDetailsV1 work, int units, TextSet texts) =>
        work.MediaTypeId == MediaType.Movie ? work.RuntimeMinutes is > 0 and { } minutes ? Length(texts, minutes) : null
            : MediaCards.UnitFact(texts, work.MediaTypeId, units > 0 ? units : work.MonitoredUnits) is [{ } size] ? size : null;

    /// <summary>The title's page on AniList; null when AniList does not know it.</summary>
    public static string? AniListHref(WorkDetailsV1 work) => work.AniListId is not { } id ? null
        : "https://anilist.co/" + (work.MediaTypeId == MediaType.Book ? "manga/" : "anime/") + id.ToString(CultureInfo.InvariantCulture);

    internal static string? Catalog(string? source) => source switch
    {
        "tmdb_movie" or "tmdb_tv" => "TMDB", "tvdb" => "TVDB", "anilist" => "AniList", "openlibrary" => "Open Library", "musicbrainz" => "MusicBrainz", "igdb" => "IGDB", _ => null,
    };

    internal static string Length(TextSet texts, int minutes) => minutes < 60 ? MediaCards.Fill(texts, "title.minutes", minutes)
        : minutes % 60 == 0 ? MediaCards.Fill(texts, "title.hours", minutes / 60) : MediaCards.Fill(texts, "title.hours_minutes", minutes / 60, minutes % 60);

    /// <summary>"S1 F4" (as on the main button), "Band 3", or the place in a film as a clock ("0:57"); null when there is nothing to name.</summary>
    private static string? At(TitleNext next, TextSet texts) => MediaCards.UnitText(texts, next.Unit, next.Number, next.Parent)?.Replace(" · ", " ", StringComparison.Ordinal)
        ?? (next.PositionMs is > 0 and { } at ? (at / 3600000).ToString(CultureInfo.InvariantCulture) + ":" + (at / 60000 % 60).ToString("00", CultureInfo.InvariantCulture) : null);

    /// <summary>How far the person is, over the buttons. A title that can be marked always has it, also one nobody has begun: so nothing moves when it is marked. Null for a game and for one without anything to open or mark.</summary>
    public static MediaHeroProgress? Progress(WorkDetailsV1 work, IReadOnlyList<WorkSeasonV1> seasons, TitleNext? next, TextSet texts, bool markable = false)
    {
        var begun = work.ProgressStateId != ProgressStateType.NotStarted;
        if (!begun && !markable || work.MediaTypeId == MediaType.Game) return null;
        var percent = begun ? Math.Clamp(work.ProgressPercent, 0, 100) : 0;
        var counted = seasons.Where(season => season.SeasonNumber != 0).ToArray();
        var title = work.MediaTypeId switch
        {
            MediaType.Series when counted.Sum(season => season.EpisodeCount) is > 0 and var all => MediaCards.Fill(texts, "title.seen_episodes", counted.Sum(season => season.WatchedCount), all),
            _ when !begun => MediaCards.Plain(texts, work.MediaTypeId switch { MediaType.Book => "title.read_none", MediaType.Music => "title.heard_none", _ => "title.seen_none" }),
            _ when work.ProgressStateId == ProgressStateType.Finished => MediaCards.Plain(texts, work.MediaTypeId switch { MediaType.Book => "title.one_read", MediaType.Music => "title.one_heard", _ => "title.one_seen" }),
            MediaType.Book => MediaCards.Fill(texts, "title.read_percent", percent),
            MediaType.Music => MediaCards.Fill(texts, "title.heard_percent", percent),
            _ => MediaCards.Fill(texts, "title.seen_percent", percent),
        };
        if (!begun || work.ProgressStateId == ProgressStateType.Finished || next is null or { Done: true } || At(next, texts) is not { } at) return new MediaHeroProgress(title, null, percent);
        var detail = MediaCards.Fill(texts, "title.next", at) + (next.Unit is not null && !string.IsNullOrWhiteSpace(next.UnitTitle) ? " „" + next.UnitTitle + "“" : "");
        return new MediaHeroProgress(title, MediaCards.LeftText(texts, next.PositionMs, next.DurationMs) is { } left ? detail + " · " + left : detail, percent);
    }

    /// <summary>The main button for what comes next: "Weiterschauen · S1 F4", "Abspielen", "Lesen", or again when all is done.</summary>
    public static LinkButton Main(WorkDetailsV1 work, TitleNext next, TextSet texts)
    {
        var icon = next.Asset == MediaAssetType.Game ? Ic.Gamepad : next.Reads ? Ic.Book : "play";
        if (next.Asset == MediaAssetType.Game) return new LinkButton(next.Href, "title.game", true) { IconName = icon };
        // a finished title is finished, also where a second file of it (an extra) was never opened
        if (next.Done || work.ProgressStateId == ProgressStateType.Finished && !next.Started) return new LinkButton(next.Href, next.Reads ? "title.read_again" : "title.play_again", true) { IconName = icon };
        if (!next.Started && work.ProgressStateId != ProgressStateType.InProgress) return new LinkButton(next.Href, next.Reads ? "title.read" : "title.play", true) { IconName = icon };
        var word = next.Reads ? "title.read_on" : next.Asset == MediaAssetType.Audio ? "title.listen_on" : "title.watch_on";
        return At(next, texts) is { } at ? new LinkButton(next.Href, word, true) { IconName = icon, Words = [("at", at)] } : new LinkButton(next.Href, word + "_plain", true) { IconName = icon };
    }
}
