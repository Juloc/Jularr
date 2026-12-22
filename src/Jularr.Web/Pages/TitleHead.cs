using System.Globalization;
using System.Text.RegularExpressions;
using Base.Ui;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>What the main button of a title opens. <paramref name="Started"/>: the person was in the middle of it; <paramref name="Done"/>: everything here is finished, so it begins again.</summary>
public sealed record TitleNext(long AssetId, MediaAssetType Asset, WorkUnitType? Unit, decimal? Number, decimal? Parent, string? UnitTitle, long? PositionMs, long? DurationMs, bool Started, bool Done)
{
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
        return next is null ? null : new TitleNext(next.MediaAssetId!.Value, MediaAssetType.Video, WorkUnitType.Episode, next.Number, next.SeasonNumber, next.Title, next.ResumePositionMs, next.DurationMs, Started(next), next.IsCompleted);

        static bool Open(WorkEpisodeV1 episode) => episode.MediaAssetId is not null && !episode.IsCompleted;
        static bool Started(WorkEpisodeV1 episode) => Open(episode) && episode.ResumePositionMs is > 0;
    }

    /// <summary>The file that opens next for a title without seasons (film, volumes, tracks, game): the started one, else the first open one, else the first again. Null when nothing here can be opened.</summary>
    public static TitleNext? NextFile(IEnumerable<WorkAvailabilityV1> files)
    {
        var here = files.Where(file => file.IsAvailable && (file.MediaAssetTypeId != MediaAssetType.Game || file.IsEmulated)).ToArray();
        var next = here.FirstOrDefault(Started) ?? here.FirstOrDefault(file => !file.IsCompleted) ?? here.FirstOrDefault();
        return next is null ? null : new TitleNext(next.Id, next.MediaAssetTypeId, next.WorkUnitTypeId, next.UnitNumber, next.ParentUnitNumber, next.UnitTitle, next.ResumePositionMs, next.DurationMs, Started(next), next.IsCompleted);

        static bool Started(WorkAvailabilityV1 file) => !file.IsCompleted && (file.HasProgress || file.ResumePositionMs is > 0);
    }

    /// <summary>The summary without what a catalog adds for itself: a closing "(Source: ...)" or "[Written by ...]".</summary>
    public static string Synopsis(string? overview) => overview is null ? "" : CatalogNote().Replace(overview, "").Trim();

    [GeneratedRegex(@"(\s*[\(\[]\s*(source|quelle|written by)\b[^\)\]]*[\)\]])+\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CatalogNote();

    /// <summary>The small tags under the name: kind, year, first genre, size, rating with its catalog, what is here, and a German dub.</summary>
    public static IEnumerable<MediaTag> Tags(WorkDetailsV1 work, int episodes, TextSet texts)
    {
        yield return new MediaTag(MediaCards.KindWord(texts, work.MediaTypeId, work.MediaSubtypeId));
        if (work.ReleaseYear is { } year) yield return new MediaTag(year.ToString(CultureInfo.InvariantCulture));
        if (work.Genres?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault(word => !GenreWords.IsAdult(word)) is { } genre) yield return new MediaTag(GenreWords.Shown(texts, genre));
        if (work.MediaTypeId == MediaType.Movie && work.RuntimeMinutes is > 0 and { } minutes) yield return new MediaTag(Length(texts, minutes));
        else if (MediaCards.UnitFact(texts, work.MediaTypeId, episodes > 0 ? episodes : work.MonitoredUnits) is [{ } size]) yield return new MediaTag(size);
        if (work.Rating is > 0 and { } rating) yield return new MediaTag(rating.ToString("0.0", CultureInfo.GetCultureInfo(texts.Language)), Catalog(work.RatingSource), Ic.Star);
        yield return State(work, texts);
        if (work.HasGermanDub) yield return new MediaTag(MediaCards.Plain(texts, "title.german"));
    }

    private static MediaTag State(WorkDetailsV1 work, TextSet texts)
    {
        var (state, _, _) = MediaCards.Availability(work.AvailabilityStateId, work.IsRequestable ? MediaStateType.NotRequested : null, work.AvailableUnits, work.MonitoredUnits);
        var have = work.MonitoredUnits > 1
            ? MediaCards.Fill(texts, "title.have_count", Math.Clamp(work.AvailableUnits, 0, work.MonitoredUnits), work.MonitoredUnits) : MediaCards.Plain(texts, "title.have");
        return state switch
        {
            MediaAvailability.Have => new MediaTag(have, Dot: MediaDot.Ok),
            MediaAvailability.Partial => new MediaTag(have, Dot: MediaDot.Warn),
            MediaAvailability.Requestable => new MediaTag(MediaCards.Plain(texts, "media.state.requestable"), Dot: MediaDot.Info),
            MediaAvailability.Downloading => new MediaTag(MediaCards.Plain(texts, "media.state.downloading"), Dot: MediaDot.Accent),
            MediaAvailability.Searching => new MediaTag(MediaCards.Plain(texts, "media.state.searching"), Dot: MediaDot.Accent),
            MediaAvailability.Requested => new MediaTag(MediaCards.Plain(texts, "media.state.requested"), Dot: MediaDot.Accent),
            _ => new MediaTag(MediaCards.Plain(texts, "media.state.missing"), Dot: MediaDot.Quiet),
        };
    }

    private static string? Catalog(string? source) => source switch
    {
        "tmdb_movie" or "tmdb_tv" => "TMDB", "tvdb" => "TVDB", "anilist" => "AniList", "openlibrary" => "Open Library", "musicbrainz" => "MusicBrainz", "igdb" => "IGDB", _ => null,
    };

    private static string Length(TextSet texts, int minutes) => minutes < 60 ? MediaCards.Fill(texts, "title.minutes", minutes)
        : minutes % 60 == 0 ? MediaCards.Fill(texts, "title.hours", minutes / 60) : MediaCards.Fill(texts, "title.hours_minutes", minutes / 60, minutes % 60);

    /// <summary>"S1 F4" (as on the main button), "Band 3", or the place in a film as a clock ("0:57"); null when there is nothing to name.</summary>
    private static string? At(TitleNext next, TextSet texts) => MediaCards.UnitText(texts, next.Unit, next.Number, next.Parent)?.Replace(" · ", " ", StringComparison.Ordinal)
        ?? (next.PositionMs is > 0 and { } at ? (at / 3600000).ToString(CultureInfo.InvariantCulture) + ":" + (at / 60000 % 60).ToString("00", CultureInfo.InvariantCulture) : null);

    /// <summary>How far the person is, over the buttons; null for a title not started, and for a game.</summary>
    public static MediaHeroProgress? Progress(WorkDetailsV1 work, IReadOnlyList<WorkSeasonV1> seasons, TitleNext? next, TextSet texts)
    {
        if (work.ProgressStateId == ProgressStateType.NotStarted || work.MediaTypeId == MediaType.Game) return null;
        var percent = Math.Clamp(work.ProgressPercent, 0, 100);
        var counted = seasons.Where(season => season.SeasonNumber != 0).ToArray();
        var title = work.MediaTypeId switch
        {
            MediaType.Series when counted.Sum(season => season.EpisodeCount) is > 0 and var all => MediaCards.Fill(texts, "title.seen_episodes", counted.Sum(season => season.WatchedCount), all),
            MediaType.Book => MediaCards.Fill(texts, "title.read_percent", percent),
            MediaType.Music => MediaCards.Fill(texts, "title.heard_percent", percent),
            _ => MediaCards.Fill(texts, "title.seen_percent", percent),
        };
        if (next is null or { Done: true } || At(next, texts) is not { } at) return new MediaHeroProgress(title, null, percent);
        var detail = MediaCards.Fill(texts, "title.next", at) + (next.Unit is not null && !string.IsNullOrWhiteSpace(next.UnitTitle) ? " „" + next.UnitTitle + "“" : "");
        return new MediaHeroProgress(title, MediaCards.LeftText(texts, next.PositionMs, next.DurationMs) is { } left ? detail + " · " + left : detail, percent);
    }

    /// <summary>The main button for what comes next: "Weiterschauen · S1 F4", "Abspielen", "Lesen", or again when all is done.</summary>
    public static LinkButton Main(WorkDetailsV1 work, TitleNext next, TextSet texts)
    {
        var icon = next.Asset == MediaAssetType.Game ? Ic.Gamepad : next.Reads ? Ic.Book : "play";
        if (next.Asset == MediaAssetType.Game) return new LinkButton(next.Href, "title.game", true) { IconName = icon };
        if (next.Done) return new LinkButton(next.Href, next.Reads ? "title.read_again" : "title.play_again", true) { IconName = icon };
        if (!next.Started && work.ProgressStateId != ProgressStateType.InProgress) return new LinkButton(next.Href, next.Reads ? "title.read" : "title.play", true) { IconName = icon };
        var word = next.Reads ? "title.read_on" : next.Asset == MediaAssetType.Audio ? "title.listen_on" : "title.watch_on";
        return At(next, texts) is { } at ? new LinkButton(next.Href, word, true) { IconName = icon, Words = [("at", at)] } : new LinkButton(next.Href, word + "_plain", true) { IconName = icon };
    }
}
