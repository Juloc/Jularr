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
        var on = new TitleUnitContext(work.Id, Href(), picture, _next?.AssetId, work.ProgressStateId == ProgressStateType.InProgress) { Admin = _admin && work.IsWanted, MayAsk = episodes && MayAskParts(work), Rows = _list, First = _firstLanguage, Second = _secondLanguage };
        var from = block * TitleUnits.BlockSize;
        EpisodeCard[] cards = episodes ? [.. _episodes.Skip(from).Take(TitleUnits.BlockSize).Select((x, at) => TitleUnits.Episode(x, on, _texts, day => Day(_texts, day), from + at == 0))]
            : [.. units.Skip(from).Take(TitleUnits.BlockSize).Select((x, at) => TitleUnits.Unit(x, on, _texts, day => Day(_texts, day), from + at == 0))];

        var word = Word(work);
        SeasonTab[] seasons = episodes ? _seasons.Count < 2 ? [] : [.. _seasons.Select(x => new SeasonTab(Href(season: x.SeasonNumber), SeasonName(x), x.SeasonNumber == _season, Math.Min(x.WatchedCount, x.EpisodeCount), x.EpisodeCount,
                x.SeasonNumber == 0 ? MediaCards.Plain(_texts, "title.specials") : x.SeasonNumber.ToString(CultureInfo.InvariantCulture), x.AvailableCount == 0 ? MediaCards.Plain(_texts, "title.season.none") : MediaCards.Fill(_texts, "title.season.new", x.EpisodeCount)))]
            : [.. _units.Select(x => x.WorkUnitTypeId).Distinct().ToArray() is { Length: > 1 } kinds ? kinds.Select(kind => Kind(kind, [.. _units.Where(x => x.WorkUnitTypeId == kind)])) : []];
        var blocks = TitleUnits.Blocks(numbers, block, part => Href(block: part));
        var head = new TitleEpisodeHead(seasons.Length > 0 ? new SeasonTabs("title.seasons", seasons) { Word = word } : null, blocks.Length > 0 ? new SeasonTabs("title.blocks", blocks) { Word = word } : null, episodes ? new Capsule("title.view",
            new NavLink(Href(list: false), "title.view.tiles", !_list, "grid"), new NavLink(Href(list: true), "title.view.list", _list, Ic.List)) { IconsOnly = true } : null, _size)
        {
            Ask = on.MayAsk && _seasons.FirstOrDefault(x => x.SeasonNumber == _season) is { OpenCount: > 0 } open
                ? new PostButton(TitleRequest.Door(work.Id), "title.season.request") { Kind = ButtonKind.Neutral, Mini = false, IconName = Ic.Plus, Fields = TitleRequest.Fields(on.Here, open.Id) } : null,
        };
        var grid = new EpisodeGrid(cards) { Layout = !episodes && !covers ? EpisodeLayout.Rows : _list && !covers ? EpisodeLayout.List : EpisodeLayout.Tiles, Poster = covers };
        IComponent list = cards.Length == 0 ? new EmptyState(Ic.Film, "title.no_units") { Compact = true }
            : episodes ? new SizedEpisodes(grid, _size) : grid;
        return seasons.Length > 0 || blocks.Length > 0 || episodes ? [head, list] : [list];

        SeasonTab Kind(WorkUnitType kind, WorkUnitItemV1[] all) => new(Href(kind: kind), MediaCards.Plain(_texts, kind == WorkUnitType.Chapter ? "title.tab.chapters" : "title.tab.volumes"), kind == _kind, all.Count(x => x.IsCompleted), all.Length,
            Note: MediaCards.Fill(_texts, "title.kind.new", all.Length));

        int Index<T>(IReadOnlyList<T> all, Func<T, long?> asset)
        {
            for (var i = 0; i < all.Count; i++) if (_next is not null && asset(all[i]) == _next.AssetId) return i;
            return -1;
        }
    }

    private string SeasonName(WorkSeasonV1 season) => season.SeasonNumber == 0 ? MediaCards.Plain(_texts, "title.specials") : MediaCards.Fill(_texts, "title.season", season.SeasonNumber);
}
