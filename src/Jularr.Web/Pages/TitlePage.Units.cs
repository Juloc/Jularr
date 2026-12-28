using System.Globalization;
using Base.Ui;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Media.V1;

namespace Jularr.Web.Pages;

// the panel of what a title is made of: its seasons and episodes, volumes, chapters or tracks; one unit's rules are in TitleUnits
public sealed partial class TitlePage
{
    private IComponent[] UnitList(WorkDetailsV1 work)
    {
        var episodes = _seasons.Count > 0;
        var covers = !episodes && _kind is WorkUnitType.Volume;
        var units = episodes ? [] : _units.Where(unit => unit.WorkUnitTypeId == _kind).ToArray();
        (decimal Number, bool Done)[] numbers = episodes ? [.. _episodes.Select(x => (x.Number, x.IsCompleted))] : [.. units.Select(x => (x.Number, x.IsCompleted))];
        var next = episodes ? Index(_episodes, x => x.MediaAssetId) : Index(units, x => x.MediaAssetId);
        var block = TitleUnits.Block(numbers.Length, _block, next);
        var picture = MediaCards.Image(episodes ? work.BackdropUrl ?? work.PosterUrl : work.PosterUrl, 500);
        var on = new TitleUnitContext(work.Id, Href(), picture, _next?.AssetId, work.ProgressStateId == ProgressStateType.InProgress) { Admin = _admin && work.IsWanted, MayAsk = episodes && MayAskParts(work), Rows = _list, Counted = Counted(), First = _firstLanguage, Second = _secondLanguage };
        var from = block * TitleUnits.BlockSize;
        EpisodeCard[] cards = episodes ? [.. _episodes.Skip(from).Take(TitleUnits.BlockSize).Select((x, at) => TitleUnits.Episode(x, on, _texts, day => Day(_texts, day), from + at == 0))]
            : [.. units.Skip(from).Take(TitleUnits.BlockSize).Select((x, at) => TitleUnits.Unit(x, on, _texts, day => Day(_texts, day), from + at == 0))];

        var word = Word(work);
        SeasonTabs? seasons = null;
        if (episodes && _seasons.Count > 1)
            seasons = new SeasonTabs("title.seasons", [.. _seasons.Select(x => new SeasonTab(Href(season: x.SeasonNumber), SeasonName(x), x.SeasonNumber == _season, Math.Min(x.WatchedCount, x.EpisodeCount), x.EpisodeCount,
                x.SeasonNumber == 0 ? MediaCards.Plain(_texts, "title.specials") : x.SeasonNumber.ToString(CultureInfo.InvariantCulture), SeasonNote(work, x)) { Availability = SeasonState(work, x) })]) { Word = word };
        else if (!episodes && _units.Select(x => x.WorkUnitTypeId).Distinct().ToArray() is { Length: > 1 } kinds)
            seasons = new SeasonTabs("title.seasons", [.. kinds.Select(kind => Kind(kind, [.. _units.Where(x => x.WorkUnitTypeId == kind)]))]) { Word = word };
        var blocks = TitleUnits.Blocks(numbers, block, part => Href(block: part));
        var head = new EpisodeHead(null, episodes ? new Capsule("title.view",
            new NavLink(Href(list: false), "title.view.tiles", !_list, "grid"), new NavLink(Href(list: true), "title.view.list", _list, Ic.List)) { IconsOnly = true } : null)
        {
            Seasons = seasons, Parts = blocks.Length > 0 ? new SeasonTabs("title.blocks", blocks) { Word = word } : null, Sizer = episodes ? MediaSizer.ForEpisodes(_size, MediaSizePage.Path) : null,
        };
        var grid = new EpisodeGrid(cards) { Layout = !episodes && !covers ? EpisodeLayout.Rows : _list && !covers ? EpisodeLayout.List : EpisodeLayout.Tiles, Poster = covers, Size = episodes ? _size : null };
        IComponent list = cards.Length == 0 ? new EmptyState(Ic.Film, "title.no_units") { Compact = true } : grid;
        // how the season stands on AniList is said first; the episodes it counts have its colour
        IComponent? sync = episodes && _body?.AniListState?.Entry is { IsConnected: true } entry && (entry.IsOnList || entry.Parts.Count > 0)
            ? new El(Tag.Div, new AniListLine(entry, _texts) { Target = _body.Href(AniList) + (entry.MediaId is { } id ? "&" + TitleAniList.Which + "=" + id.ToString(CultureInfo.InvariantCulture) : ""), Add = TitleAniList.Add(work.Id, entry.MediaId, on.Here, ButtonKind.Neutral) }).Class("ani-top") : null;
        return seasons is not null || blocks.Length > 0 || episodes ? sync is null ? [head, list] : [head, sync, list] : [list];

        SeasonTab Kind(WorkUnitType kind, WorkUnitItemV1[] all) => new(Href(kind: kind), MediaCards.Plain(_texts, kind == WorkUnitType.Chapter ? "title.tab.chapters" : "title.tab.volumes"), kind == _kind, all.Count(x => x.IsCompleted), all.Length,
            Note: MediaCards.Fill(_texts, "title.kind.new", all.Length));

        int Index<T>(IReadOnlyList<T> all, Func<T, long?> asset)
        {
            for (var i = 0; i < all.Count; i++) if (_next is not null && asset(all[i]) == _next.AssetId) return i;
            return -1;
        }
    }

    // what is not here is asked for once nothing of the season is left to ask for
    private static MediaAvailability SeasonState(WorkDetailsV1 work, WorkSeasonV1 season) => season.EpisodeCount == 0 ? MediaAvailability.None
        : season.AvailableCount >= season.EpisodeCount ? MediaAvailability.Have
        : season.EpisodeCount - season.AvailableCount > season.OpenCount ? Asked(work) == AskKey.Searching ? MediaAvailability.Searching : MediaAvailability.Requested
        : season.AvailableCount > 0 ? MediaAvailability.Partial : MediaAvailability.None;

    private string SeasonNote(WorkDetailsV1 work, WorkSeasonV1 season) => SeasonState(work, season) switch
    {
        MediaAvailability.Searching => MediaCards.Plain(_texts, "media.state.searching"),
        MediaAvailability.Requested => MediaCards.Plain(_texts, "media.state.requested"),
        MediaAvailability.Partial => MediaCards.Fill(_texts, "title.season.some", season.AvailableCount, season.EpisodeCount),
        MediaAvailability.None => MediaCards.Plain(_texts, "title.season.none"),
        _ => MediaCards.Fill(_texts, "title.season.new", season.EpisodeCount),
    };

    private string SeasonName(WorkSeasonV1 season) => season.SeasonNumber == 0 ? MediaCards.Plain(_texts, "title.specials") : MediaCards.Fill(_texts, "title.season", season.SeasonNumber);

    // the episodes of the season that is shown which the person's AniList list counts as seen
    private Func<decimal, bool>? Counted()
    {
        if (_body?.AniListState?.Entry is not { IsConnected: true } entry || _season is not { } season) return null;
        // a title without parts is one entry for its first season
        if (entry.Parts.Count == 0) return entry.IsOnList && season == 1 ? number => number <= entry.Progress : null;
        var parts = entry.Parts.Where(x => x.SeasonNumber == season).OrderByDescending(x => x.EpisodeOffset).ToArray();
        return parts.Length == 0 ? null : number => parts.FirstOrDefault(x => number > x.EpisodeOffset) is { Status: not null } part && number - part.EpisodeOffset <= part.Progress;
    }
}
