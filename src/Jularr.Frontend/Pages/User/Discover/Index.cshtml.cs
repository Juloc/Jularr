using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Home.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.User.Discover.V1;
using Jularr.Backend.Service.User.Home.V1;
using Jularr.Backend.Service.User.Library.V1;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Backend.Service.User.Profile.V1;
using Jularr.Frontend.Framework;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jularr.Frontend.Pages.User.Discover
{
    public sealed partial class IndexModel(ReadDiscoverScopesV1 readScopes, ReadDiscoverShelvesV1 readShelves, SuggestDiscoverV1 suggest, ReadDiscoverFeedV1 feeds, SearchDiscoverV1 search,
        SearchDiscoverCatalogV1 catalogSearch, ReadDiscoverCatalogFeedV1 catalogFeeds, ReadContinueV1 continuation, ReadLibraryV1 library, ReadHomeLayoutV1 readLayout, UiText texts, FrontendAssets assets,
        IAntiforgery antiforgery, ILogger<IndexModel> log, ReadWorkAvailabilityStatesV1 readAvailability, ReadDiscoverFilteredV1 filtered, ReadDiscoverFilterOptionsV1 filterOptions, ReadWatchlistV1 readWatchlist, ReadDiscoverTasteV1 readTaste)
        : JularrPage
    {
        // Shelves of providers are asked together, a few at a time, and none holds the page longer than this; slower ones are logged.
        private const int ShelfConcurrency = 6;
        private static readonly TimeSpan ShelfLimit = TimeSpan.FromSeconds(8);
        // A search never waits longer than this for one provider: kept titles are on the page at once, each type's answer joins them or is given up with a quiet note.
        private static readonly TimeSpan SearchLimit = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan HeroLimit = TimeSpan.FromSeconds(2.5);
        private static readonly TimeSpan SlowShelf = TimeSpan.FromMilliseconds(700);
        private const int SearchRowSize = 20;

        // Recommendation shelves arrive a few at a time: about two screens first, the next ones as the page nears them.
        private const int ShelvesPerPart = 4;
        // A part beyond every list reads none.
        private const int MaximumPart = 500;

        private const string HeroPreferences = "discover-hero";

        // The most highlights of one type a device can choose to show.
        private const int HeroPerType = 5;

        // The lists by their address, in the order of the feed chips; AniList's lists first.
        private static readonly (DiscoverFeedType Feed, string Slug)[] FeedSlugs =
        [
            (DiscoverFeedType.Trending, "trending"), (DiscoverFeedType.Season, "season"), (DiscoverFeedType.NextSeason, "next-season"), (DiscoverFeedType.Popular, "popular"),
            (DiscoverFeedType.Manhwa, "manhwa"), (DiscoverFeedType.Top100, "top100"), (DiscoverFeedType.Top, "top"), (DiscoverFeedType.New, "new"), (DiscoverFeedType.Upcoming, "upcoming"),
            (DiscoverFeedType.Classics, "classics"), (DiscoverFeedType.Retro, "retro")
        ];

        // The orders of a ranking by their address.
        private static readonly (DiscoverSort Sort, string Slug)[] SortSlugs =
        [
            (DiscoverSort.Trending, "trending"), (DiscoverSort.Popularity, "popularity"), (DiscoverSort.Score, "score"), (DiscoverSort.Favourites, "favourites"),
            (DiscoverSort.Added, "added"), (DiscoverSort.Released, "released"), (DiscoverSort.Title, "title")
        ];

        // Narō's catalog name: its titles are web novels, not published light novels.
        private const string WebNovelSource = "syosetu";

        private readonly List<(MediaType Type, DiscoverFeedType Feed, IReadOnlyList<DiscoverItemV1> Items)> _shelves = [];
        private readonly List<(DiscoverScopeV1 Scope, DiscoverFeedType Feed, IReadOnlyList<DiscoverCatalogItemV1> Items)> _catalogShelves = [];
        private IReadOnlyList<DiscoverItemV1>? _results;
        private IReadOnlyList<(DiscoverScopeV1 Scope, DiscoverCatalogItemV1 Item)>? _catalog;
        private IReadOnlyList<ContinueItemV1> _continue = [];
        private string? _csrf;
        private IReadOnlyList<HeroSlide> _hero = [];
        private IReadOnlyList<LibraryItemV1> _recent = [];
        private IReadOnlyList<LibraryItemV1> _watchlist = [];
        private readonly Dictionary<long, WorkAvailabilityStateV1> _availabilityByWork = [];
        private IReadOnlyList<HomeShelfV1> _layout = [.. Enum.GetValues<HomeShelfType>().Select(type => new HomeShelfV1(type, false))];
        private bool _providerUnavailable;
        private IReadOnlyList<DiscoverScopeV1> _pending = [];
        private IReadOnlyList<DiscoverSuggestionV1> _known = [];
        private string _providerNotice = "discover.providerUnavailable";
        private IReadOnlyList<DiscoverScopeV1>? _scopes;
        private string? _feed;
        private string? _sort;
        private string? _availability;
        private bool _recommendationsRead;
        private bool _moreShelves;

        // The types whose first shelf is in the part read, so each type is named once, above its first shelf.
        private readonly List<Row> _rowOrder = [];
        private readonly Dictionary<DiscoverScopeV1, Task<IReadOnlyList<DiscoverItemV1>?>> _heroLists = [];
        // A genre row's first page of each of its types.
        private readonly Dictionary<Row, IReadOnlyList<(DiscoverScopeV1 Scope, IReadOnlyList<DiscoverItemV1> Items, IReadOnlyList<DiscoverCatalogItemV1> Catalog)>> _genreAnswers = [];
        private IReadOnlyList<DiscoverTasteShelfV1> _taste = [];
        // A genre row with fewer titles than this is left out.
        private const int MinimumGenreTitles = 5;

        // One or more scope slugs, as a comma list or repeated; none or every listed one means all.
        [BindProperty(SupportsGet = true, Name = "type")]
        public string[]? TypeSlugs { get; set; }

        [BindProperty(SupportsGet = true, Name = "view")]
        public DiscoverFeedType? View { get; set; }

        // Unknown or empty values mean no choice, as for a reset form.
        [BindProperty(SupportsGet = true, Name = "feed")]
        public string? Feed { get => _feed; set => _feed = Known(value, [.. FeedSlugs.Select(feed => feed.Slug), "continue"]); }

        // Another order than the ranking's own; only a ranking's grid has one.
        [BindProperty(SupportsGet = true, Name = "sort")]
        public string? Sort { get => _sort; set => _sort = Known(value, [.. SortSlugs.Select(sort => sort.Slug)]); }

        [BindProperty(SupportsGet = true, Name = "availability")]
        public string? Availability { get => _availability; set => _availability = Known(value, "local", "request"); }

        [BindProperty(SupportsGet = true, Name = "q")]
        public string? Query { get; set; }

        [BindProperty(SupportsGet = true, Name = "p")]
        public int PageNumber { get; set; } = 1;

        // The profile's listed types and subtypes only.
        private IEnumerable<DiscoverScopeV1> Listed => _scopes ?? [];

        private HashSet<string> Requested => [.. (TypeSlugs ?? []).SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))];

        private bool IsAll
        {
            get
            {
                var chosen = Listed.Count(scope => Requested.Contains(scope.Slug));
                return chosen == 0 || chosen == Listed.Count();
            }
        }

        // The scopes shown: every listed one, or the chosen ones.
        private IReadOnlyList<DiscoverScopeV1> Chosen => [.. Listed.Where(scope => IsAll || Requested.Contains(scope.Slug))];

        // Set when exactly one scope is chosen, or when the mode holds only one type: rankings, catalog search and the back link need a single one.
        private DiscoverScopeV1? Selected => Chosen.Count == 1 && (!IsAll || Narrowed) ? Chosen[0] : null;

        private DiscoverFeedType? FeedType => FeedSlugs.Where(feed => feed.Slug == Feed).Select(feed => (DiscoverFeedType?)feed.Feed).FirstOrDefault();

        // The order the open ranking is read in, when its scope offers it and it is not the ranking's own.
        private DiscoverSort? ChosenSort => Selected is { } scope && View is { } view && SortSlugs.Where(sort => sort.Slug == Sort).Select(sort => (DiscoverSort?)sort.Sort).FirstOrDefault() is { } chosen
            && scope.Sorts.Contains(chosen) && chosen != OwnSort(scope, view) ? chosen : null;

        private static DiscoverSort? OwnSort(DiscoverScopeV1 scope, DiscoverFeedType feed) => Array.IndexOf(scope.Feeds, feed) is >= 0 and var index ? scope.FeedSorts[index] : null;

        private bool ContinueOnly => Feed == "continue";

        protected override void Define(Page page)
        {
            page.Title("discover.title");
            page.Navigation("nav.home");
            if (!texts.CanReadMedia())
            {
                page.Content.Add(new P(new Text("media.notForProfile")).Attribute("role", "status"));
                return;
            }

            page.Asset("Pages/User/Discover/Index.entry.scss");
            page.Asset("Pages/User/Discover/Index.entry.ts");
            page.Asset("Pages/User/Discover/Controls.entry.ts");
            page.Asset("Pages/User/Discover/FilterRow.entry.ts");
            page.Asset("Pages/User/Discover/FilterRow.entry.scss");
            page.Asset("Framework/Components/Drawer.entry.ts");
            page.Asset("Framework/Components/LiveProgress.entry.ts");
            page.Asset("Framework/Components/ChoiceSelect.entry.ts");
            page.Asset("Framework/Components/LiveSearch.entry.ts");

            // One server-rendered result region.
            var body = new Page();
            DefineContent(body);
            body.Content.Add(new P().Class("discover-feedback").Attribute("role", "status"));
            page.Content.Add(new Div([.. body.Content]).Attribute("id", "discover-results").Class("discover-results")
                .Attribute("data-load-error", texts["discover.loadFailed"]).Attribute("data-search-slow", texts["discover.search.slow"]).Attribute("data-touch-previews", "off")
                .Attribute("data-provider-unavailable", _providerUnavailable ? "true" : "false"));
        }

        private void DefineContent(Page page)
        {
            var selected = Selected;
            var searching = !string.IsNullOrWhiteSpace(Query);

            // One row: the media types, then the filters as pills; a ranking opened from its shelf names itself and leads back.
            page.Content.Add(TypeBar());
            // A list opened from its tab or its shelf is a grid under its name, with its order where it has more than one.
            if (selected is not null && View is { } view && !searching)
            {
                var heading = new List<IUiComponent> { new H2(new Text(FeedLabel(selected, view))) };
                if (selected.Sorts.Length > 0) heading.Add(SortSelect(selected, view));
                page.Content.Add(new Div([.. heading]).Class("discover-view-heading"));
            }

            if (_providerUnavailable && (_results is not null || _catalog is not null))
            {
                page.Content.Add(new P(new Text(_providerNotice)).Attribute("role", "status"));
            }

            // A search of several types shows each type as its own row.
            if (searching && selected is null)
            {
                var rows = SearchRows();
                if (rows.Count == 0) page.Content.Add(new P(new Text("discover.noResults")).Attribute("role", "status"));
                page.Content.AddRange(rows);
                // Said only when every place that waited has answered with nothing.
                if (_pending.Count > 0) page.Content.Add(new P(new Text("discover.noResults")).Class("discover-search-none").Attribute("role", "status").Attribute("hidden", "hidden"));
                return;
            }

            // Every result is a Work and opens its page; a filter's grid stands in place of the highlights and the rows.
            if (_catalog is not null || _results is not null)
            {
                var cards = new List<IUiComponent>();
                cards.AddRange(Filtered(_results ?? []).Select(Card));
                cards.AddRange(Filtered(_catalog ?? []).Select(entry => CatalogCard(entry.Scope, entry.Item)));
                // A ranking pages on while its provider answers, a page the filter empties included, and says where it ends; a search pages while its page is full.
                var browsing = (View is not null || Filtering) && !searching;
                if (cards.Count == 0 && (PageNumber == 1 || !browsing))
                {
                    page.Content.Add(new P(new Text(searching ? "discover.noResults" : "discover.empty")).Attribute("role", "status"));
                    if (PageNumber > 1) page.Content.Add(new A(new Text("common.previous")).Class("button").Attribute("href", Address(Current with { Page = PageNumber - 1 })));
                    return;
                }

                page.Content.Add(new Div([.. cards]).Class("media-grid"));

                var answered = (_results?.Count ?? 0) + (_catalog?.Count ?? 0);
                if (browsing || _catalog is null)
                {
                    var paging = new List<IUiComponent>();
                    if (PageNumber > 1) paging.Add(new A(new Text("common.previous")).Class("button").Attribute("href", Address(Current with { Page = PageNumber - 1 })));
                    if (!_providerUnavailable && PageNumber < 500 && (browsing ? answered > 0 : answered >= 20))
                    {
                        paging.Add(new A(new Text("list.loadMore")).Class("button").Attribute("data-discover-next", "true").Attribute("data-navigation", "full")
                            .Attribute("data-retry-label", texts["discover.retry"]).Attribute("href", Address(Current with { Page = PageNumber + 1 })));
                    }
                    else if (browsing && !_providerUnavailable)
                    {
                        paging.Add(new P(new Text("discover.end")).Class("discover-end").Attribute("role", "status"));
                    }

                    var nav = new Nav([.. paging]).Class("discover-paging").Attribute("aria-label", texts["discover.pages"]);
                    if (paging.Count > 0) nav.Attribute("data-automatic", "");
                    page.Content.Add(nav);
                }

                return;
            }

            // A mode of which the profile lists no type has nothing to show.
            if (Narrowed && !Listed.Any())
            {
                page.Content.Add(new P(new Text("mode.hidden")).Class("discover-mode-note"));
                return;
            }

            // The highlights are part of the initial response, never a late insertion above the shelves; they keep their place when nothing is highlighted.
            page.Content.Add(new HeroCarousel(assets, _hero, HeroPreferences, "discover.hero.empty"));

            if (texts.Mode.Key == "hear" && Narrowed) page.Content.Add(new P(new Icon("info", assets, 16), new Span(new Text("mode.hear.audiobooks"))).Class("discover-mode-note"));
            if (texts.CanRequest()) page.Content.Add(MediaAvailability.RequestTemplates(assets));

            // The mode's popular genres as chips, each opening that genre's grid; a list opened from its tab shows only that list.
            if (FeedType is null && !ContinueOnly && GenreChips() is { } chips) page.Content.Add(chips);

            // Watching, listening and reading continue on their own shelves, in the profile's order.
            var continuing = _continue.Where(item => MediaTypeChosen(item.MediaTypeId, item.MediaSubtypeId)).ToList();
            var canPlay = texts.CanPlay();
            var csrf = antiforgery.GetAndStoreTokens(HttpContext).RequestToken;
            // The watchlist follows the continue shelves, before the lists.
            var watchlist = new MediaShelf(assets, "discover.watchlist", "/Favorites", [.. _watchlist.Where(item => MediaTypeChosen(item.MediaTypeId, item.MediaSubtypeId)).Select(item => MediaCard.For(assets, item)
                .Bookmark(new MediaBookmark(assets, item.Id, true, Request.Path + Request.QueryString, csrf)))]);
            var watchlistShown = Feed is not null;
            foreach (var shelf in _layout.Where(shelf => !shelf.IsHidden))
            {
                // A feed shows only its own lists: Continue the continue shelves, the others the recommendations.
                var isContinue = shelf.HomeShelfTypeId is HomeShelfType.ContinueWatching or HomeShelfType.ContinueListening or HomeShelfType.ContinueReading;
                if (!isContinue && !watchlistShown)
                {
                    page.Content.Add(watchlist);
                    watchlistShown = true;
                }

                var isRecommendations = shelf.HomeShelfTypeId is not (HomeShelfType.ContinueWatching or HomeShelfType.ContinueListening or HomeShelfType.ContinueReading or HomeShelfType.RecentlyAdded);
                if (ContinueOnly ? !isContinue : Feed is not null && !isRecommendations)
                {
                    continue;
                }

                page.Content.Add(shelf.HomeShelfTypeId switch
                {
                    HomeShelfType.ContinueWatching => ContinueShelf("discover.continueWatching", canPlay ? continuing.Where(item => item.MediaAssetTypeId == MediaAssetType.Video) : []),
                    HomeShelfType.ContinueListening => ContinueShelf("discover.continueListening", canPlay ? continuing.Where(item => item.MediaAssetTypeId == MediaAssetType.Audio) : []),
                    HomeShelfType.ContinueReading => ContinueShelf("media.continueReading",
                        texts.CanRead() ? continuing.Where(item => ReadableMedia.IsReadable(item.MediaAssetTypeId)) : []),
                    HomeShelfType.RecentlyAdded => new MediaShelf(assets, "discover.recentlyAdded", "/Library", [.. _recent.Where(item => MediaTypeChosen(item.MediaTypeId, item.MediaSubtypeId)).Select(item => MediaCard.For(assets, item)
                        .Bookmark(new MediaBookmark(assets, item.Id, item.IsWatchlisted, Request.Path + Request.QueryString, csrf)))]),
                    _ => Recommendations()
                });
            }

            if (!watchlistShown) page.Content.Add(watchlist);
        }

        // Discover's bar: the mode's media types as text tabs, the lists (For you, Trending, …) beside them and the settings at the end;
        // below, the filters the chosen type has, each with its name above, and the chosen ones as removable tags with the order.
        private IUiComponent TypeBar()
        {
            var searching = !string.IsNullOrWhiteSpace(Query);
            var top = new List<IUiComponent> { TypeTabs() };
            if (!searching && (View is null || Selected is not null))
            {
                // A type chosen alone opens a list as its whole grid; several types show the list's row of each.
                var alone = Selected;
                var feeds = FeedOptions(Chosen).Select(option =>
                {
                    var list = alone is not null && option.Slug is not null && option.Slug != "continue" ? alone.Feeds.FirstOrDefault(feed => FeedSlug(feed) == option.Slug) : (DiscoverFeedType?)null;
                    var href = list is { } grid
                        ? Address(Current with { Feed = null, View = grid, Sort = null, Filters = false, Page = 1 })
                        : Address(Current with { Feed = option.Slug, View = null, Sort = null, Filters = false, Page = 1 });
                    var active = !Filtering && (list is { } shown ? View == shown : View is null && Feed == option.Slug);
                    return new NavigationTab(option.Slug is null ? "discover.forYou" : option.LabelKey, href, active);
                }).ToList();
                if (feeds.Count > 1) top.Add(new NavigationTabs(feeds, "discover.feeds", "chips"));
            }

            var tools = new List<IUiComponent>();
            // Tablets and phones keep every filter behind one button that opens them all at once; wide screens show the fields under the bar.
            if (Offered is not null && !searching)
            {
                var all = (Availability is not null ? 1 : 0) + FilterCount;
                var label = new List<IUiComponent> { new Icon("filter", assets, 16), new Span(new Text("discover.filter.title")) };
                if (all > 0) label.Add(new Span(new ValueText(all.ToString(CultureInfo.CurrentCulture))).Class("discover-bar__count"));
                tools.Add(Drawer.Opener(new Button([.. label]).Class("button discover-bar__filters"), "discover-panel", "filter"));
            }

            if (Offered is null || searching)
            {
                var narrowed = (Availability is not null ? 1 : 0) + FilterCount;
                var filter = new List<IUiComponent> { new Icon("filter", assets, 16) };
                if (narrowed > 0) filter.Add(new Span(new ValueText(narrowed.ToString(CultureInfo.CurrentCulture))).Class("discover-bar__badge"));
                tools.Add(Drawer.Opener(new Button([.. filter]).IconOnly(texts["discover.filter.open"]).Class("button button--icon discover-bar__tool"), "discover-panel", "filter"));
            }

            // The vertical feed of the chosen types, one title at a time with its trailer.
            if (!searching)
            {
                var feedTypes = TypeParameter([.. Chosen.Select(scope => scope.Slug)]);
                tools.Add(new A(new Icon("play", assets, 16), new Span(new Text("discover.explore.title"))).Class("button discover-bar__explore")
                    .Attribute("href", "/Discover/Feed" + (feedTypes is null ? "" : "?type=" + Uri.EscapeDataString(feedTypes).Replace("%2C", ","))));
            }

            tools.Add(Drawer.Opener(new Button(new Icon("settings", assets, 16)).IconOnly(texts["discover.view.open"]).Class("button button--icon discover-bar__tool"), "discover-panel", "view"));
            top.Add(new Div([.. tools]).Class("discover-bar__tools"));

            var parts = new List<IUiComponent> { new Div([.. top]).Class("discover-bar__top") };
            if (FilterRow() is { } filters) parts.Add(filters);
            if (ChosenFilters() is { } chosen) parts.Add(chosen);
            parts.Add(new Drawer(assets, "discover-panel", [FilterPane(), ViewPane()]));
            return new Div([.. parts]).Class("discover-bar");
        }

        // All of the mode's types, then each one alone; a mode of one type names it.
        private IUiComponent TypeTabs()
        {
            var listed = Listed.ToList();
            var tabs = new List<NavigationTab>();
            if (listed.Count > 1) tabs.Add(new NavigationTab("discover.all", TypeAddress([]), IsAll));
            tabs.AddRange(listed.Select(scope => new NavigationTab("discover.type." + scope.Slug, TypeAddress([scope.Slug]), listed.Count == 1 || !IsAll && Chosen.Count == 1 && Chosen[0].Slug == scope.Slug)));
            return new NavigationTabs(tabs, "discover.mediaTypes", "types");
        }

        private string TypeAddress(IReadOnlyList<string> types) => Address(Current with { Types = types, Feed = null, View = null, Sort = null, Filters = false, Page = 1 });

        // The orders a ranking's scope offers; its own order is the empty choice, so its address stays short. Every other choice stays as a hidden field.
        private ChoiceSelect SortSelect(DiscoverScopeV1 scope, DiscoverFeedType view)
        {
            var own = OwnSort(scope, view);
            var shown = ChosenSort ?? own;
            var keep = new Dictionary<string, string> { ["type"] = scope.Slug, ["view"] = view.ToString() };
            if (Availability is not null) keep["availability"] = Availability;
            KeepFilters(keep);
            return new ChoiceSelect("/", "sort", "discover.sort", [.. SortSlugs.Where(sort => scope.Sorts.Contains(sort.Sort))
                .Select(sort => new ChoiceOption("discover.sort." + sort.Sort, sort.Sort == own ? "" : sort.Slug, sort.Sort == shown))], keep);
        }

        // The lists of the feed chips and of the filter: all, then each one a chosen type has, then Continue when something continues.
        private List<(string? Slug, string LabelKey)> FeedOptions(IEnumerable<DiscoverScopeV1> scopes)
        {
            var options = new List<(string? Slug, string LabelKey)> { (null, "discover.all") };
            var chosen = scopes.ToList();
            // One type keeps its own lists in its own order and names; several share the lists of all of them under the common names.
            if (chosen.Count == 1)
            {
                options.AddRange(chosen[0].Feeds.Select(feed => ((string?)FeedSlug(feed), FeedLabel(chosen[0], feed))));
            }
            else
            {
                var supported = chosen.SelectMany(scope => scope.Feeds).ToHashSet();
                options.AddRange(FeedSlugs.Where(entry => supported.Contains(entry.Feed)).Select(entry => ((string?)entry.Slug, "discover.feed." + entry.Feed)));
            }

            if (_continue.Count > 0) options.Add(("continue", "discover.feed.Continue"));
            return options;
        }

        // A type's own name of a list where it has one (films' New is what plays in cinemas), else the common one.
        private string FeedLabel(DiscoverScopeV1 scope, DiscoverFeedType feed) => texts.Has("discover.feed." + scope.Slug + "." + feed) ? "discover.feed." + scope.Slug + "." + feed : "discover.feed." + feed;

        // The types a ranking exists for, as the script of the filter needs them; none for all and Continue, which every type has.
        private string? FeedScopes(string? feedSlug) => feedSlug is null or "continue" ? null
            : string.Join(',', Listed.Where(scope => scope.Feeds.Any(feed => FeedSlug(feed) == feedSlug)).Select(scope => scope.Slug));

        private static string FeedSlug(DiscoverFeedType feed) => FeedSlugs.First(entry => entry.Feed == feed).Slug;

        // Types per area, availability, release year and feed; one GET form, so the address holds the choice.
        private DrawerPane FilterPane()
        {
            var chosen = Chosen.Select(scope => scope.Slug).ToHashSet();
            var chooser = new List<IUiComponent>
            {
                new Span(new Text("discover.chooseMedia")).Class("drawer__field-title"),
                new Button(new Icon("grid", assets, 16), new Text("discover.allTypes")).Class("button discover-all").Attribute("data-discover-all", "").Attribute("aria-pressed", IsAll ? "true" : "false")
            };
            foreach (var area in MediaAreas.All)
            {
                var members = area.Slugs.Where(slug => Listed.Any(scope => scope.Slug == slug)).ToList();
                if (members.Count == 0) continue;

                var all = members.All(chosen.Contains);
                chooser.Add(new ChoiceGroup(assets, area.LabelKey, "type", [.. members.Select(slug => new ChoicePick(slug, chosen.Contains(slug), "discover.type." + slug))],
                    new ChoiceOptions(true, ChoiceLayout.Section, area.Icon, "discover.selected",
                        Aside: [new Button(new Text(all ? "discover.clearAll" : "discover.pickAll")).Class("button button--compact discover-pick").Attribute("data-discover-pick", "")
                            .Attribute("data-pick-label", texts["discover.pickAll"]).Attribute("data-clear-label", texts["discover.clearAll"])])));
            }

            // The media types come first, then the local availability and the filters the chosen types have data for (the row's own travel along hidden),
            // then the rankings of the types (those a chosen type lacks leave the list as the types change).
            // A mode names its types in the bar already; only a search across every mode chooses them here.
            var body = new List<IUiComponent>();
            if (!Narrowed) body.Add(new Div([.. chooser]).Class("drawer__section"));
            else if (TypeParameter(Current.Types) is { } types) body.Add(new Input().Attribute("type", "hidden").Attribute("name", "type").Attribute("value", types));
            body.Add(new ChoiceGroup(assets, "discover.filter.availability", "availability", [new("", Availability is null, "discover.all"), new("local", Availability == "local", "discover.known"),
                new("request", Availability == "request", "discover.availability.request")]));
            body.AddRange(MoreFilters());
            var feedOptions = FeedOptions(Chosen);
            if (feedOptions.Count > 1)
            {
                body.Add(new ChoiceGroup(assets, "discover.filter.feed", "feed", [.. feedOptions.Select(option => new ChoicePick(option.Slug ?? "", Feed == option.Slug, option.LabelKey,
                    FeedScopes(option.Slug)))]));
            }

            if (!string.IsNullOrWhiteSpace(Query)) body.Add(new Input().Attribute("type", "hidden").Attribute("name", "q").Attribute("value", Query.Trim()));

            return new DrawerPane("filter", "discover.tab.filter", "discover.filter.title", "filter", body,
            [
                new A(new Text("discover.reset")).Class("button").Attribute("href", Address(new State([], null, null, null, false, Query?.Trim(), null, 1))),
                new Button(new Icon("check", assets, 16), new Text("discover.applyClose")).Primary().Submit()
            ], "/");
        }

        // How many highlights show and whether they turn are the device's own choice.
        private DrawerPane ViewPane() => new("view", "discover.tab.view", "discover.view.title", "sliders",
        [
            new Div(
                new ChoiceGroup(assets, "discover.hero.perType", "hero-perType", [.. Enumerable.Range(1, HeroPerType).Select(count => new ChoicePick(count.ToString(CultureInfo.InvariantCulture), count == 3))],
                    new ChoiceOptions(Attributes: new Dictionary<string, string> { ["data-hero-pref"] = "perType" })),
                new Div(HeroToggle("discover.hero.continue", "withContinue"), HeroToggle("discover.hero.auto", "auto")).Class("discover-switches")).Class("drawer__section")
        ],
        [
            new Button(new Text("discover.reset")).Attribute("data-hero-reset", ""),
            new Button(new Icon("check", assets, 16), new Text("discover.applyClose")).Primary().Attribute("data-drawer-close", "")
        ]);

        private static IUiComponent HeroToggle(string labelKey, string preference)
        {
            var toggle = new Toggle(labelKey);
            toggle.Control.Attribute("data-hero-pref", preference);
            return toggle;
        }

        private IUiComponent Recommendations()
        {
            var recommendations = new Page();
            DefineRecommendations(recommendations);
            return new Div([.. recommendations.Content]).Attribute("id", "discover-recommendations");
        }

        // The heading a row shows, the same before and after its titles arrive.
        private string RowTitle(Row row)
        {
            if (row.Genre is { } genre) return texts["discover.genre." + genre];
            if (IsTop(row.Scope, row.Feed)) return string.Format(CultureInfo.CurrentCulture, texts["discover.top10"], texts["discover.type." + row.Scope.Slug]);
            return Chosen.Count > 1 ? texts[FeedLabel(row.Scope, row.Feed)] + " · " + texts["discover.type." + row.Scope.Slug] : texts[FeedLabel(row.Scope, row.Feed)];
        }

        private MediaShelf ContinueShelf(string titleKey, IEnumerable<ContinueItemV1> items) => new(assets, titleKey, null, [.. items.Select(item =>
        {
            var readable = ReadableMedia.IsReadable(item.MediaAssetTypeId);
            var (unit, left) = ContinueDetail.Parts(key => texts[key], item);
            var card = new MediaCard(assets, item.Title, "/Details/" + item.WorkId.ToString(CultureInfo.InvariantCulture), item.PosterUrl)
                .Facts(item.ReleaseYear, MediaTypeLabel.Key(item.MediaTypeId, item.MediaSubtypeId), null).Resume(left ?? unit, left is null ? null : unit)
                .Action("media.continue", (readable ? "/Read/" : "/Player/") + item.MediaAssetId.ToString(CultureInfo.InvariantCulture))
                .Bookmark(new MediaBookmark(assets, item.WorkId)).HoverPreview(MediaPreviewAddress.Work(item.WorkId))
                .Menu(new ContinueMenu(assets, item.WorkId, item.WorkUnitId, item.IsWatchlisted, item.MediaAssetTypeId, Csrf, Request.Path + Request.QueryString));
            return readable ? card.ContinueReading(item.Progression) : card.Continue(item.PositionMs, item.DurationMs);
        })]);

        private void DefineRecommendations(Page page)
        {
            if (_providerUnavailable) page.Content.Add(new P(new Text("discover.providerUnavailable")).Attribute("role", "status"));

            // The rows in the page's order; several types name each row's type, a top 10 shows its ten with their ranks. The profile's own rows stand before the first genre row.
            var several = Chosen.Count > 1;
            var tasteShown = false;
            foreach (var row in _rowOrder)
            {
                if (row.Genre is { } rowGenre)
                {
                    if (!tasteShown)
                    {
                        AddTaste(page);
                        tasteShown = true;
                    }

                    // A genre's row opens the grid of the types it holds; a row that came back with too few titles is left out.
                    var shown = GenreCards(row);
                    if (shown.Count >= MinimumGenreTitles)
                    {
                        var genreTitle = texts["discover.genre." + rowGenre];
                        page.Content.Add(new MediaShelf(assets, "discover.filter.genres", GenreAddress(row.Scopes, rowGenre), shown, title: genreTitle));
                    }

                    continue;
                }

                var (scope, feed) = (row.Scope, row.Feed);
                var cards = scope.IsCatalog
                    ? _catalogShelves.Where(shelf => shelf.Scope == scope && shelf.Feed == feed).SelectMany(shelf => Filtered(shelf.Items.Select(item => (scope, item))).Select(entry => CatalogCard(scope, entry.Item))).ToList()
                    : _shelves.Where(shelf => shelf.Type == scope.MediaTypeId && shelf.Feed == feed).SelectMany(shelf => Filtered(shelf.Items).Select(Card)).ToList();
                var ranking = Current with { Types = [scope.Slug], Feed = null, View = feed, Page = 1 };
                if (IsTop(scope, feed))
                {
                    var top = string.Format(CultureInfo.CurrentCulture, texts["discover.top10"], texts["discover.type." + scope.Slug]);
                    page.Content.Add(new MediaShelf(assets, "discover.top10", Address(ranking), [.. cards.Take(10)], ranked: true, title: top));
                    continue;
                }

                // A shelf goes on with the next pages of its ranking.
                var name = several ? texts[FeedLabel(scope, feed)] + " · " + texts["discover.type." + scope.Slug] : null;
                page.Content.Add(new MediaShelf(assets, FeedLabel(scope, feed), Address(ranking), [.. cards], Address(ranking with { Page = 2 }), title: name));
            }

            if (!tasteShown) AddTaste(page);

            // The next part: the page's script loads it as the page nears it, without script it is a link. Every row still to come waits as a grey shelf under its real heading,
            // so the page has its whole height before they arrive and a switch of the mode only changes pictures.
            if (_recommendationsRead ? _moreShelves : !_providerUnavailable)
            {
                var next = (_recommendationsRead ? Math.Clamp(PageNumber, 1, MaximumPart) : 0) * ShelvesPerPart;
                var waiting = Rows().Skip(next).Select(row => MediaShelf.Waiting(RowTitle(row), row.Genre is null && IsTop(row.Scope, row.Feed))).ToList();
                if (waiting.Count > 0) page.Content.Add(new Div([.. waiting]).Class("discover-waiting").Attribute("aria-hidden", "true"));
                var address = Address(Current with { View = null, Page = _recommendationsRead ? Math.Clamp(PageNumber, 1, MaximumPart) + 1 : 1 });
                page.Content.Add(new Nav(new A(new Text(_recommendationsRead ? "list.loadMore" : "discover.loadRecommendations")).Class("button")
                    .Attribute("data-discover-recommendations", "true").Attribute("data-navigation", "full").Attribute("data-retry-label", texts["discover.retry"])
                    .Attribute("href", address + (address.Contains('?') ? "&" : "?") + "handler=Recommendations")).Class("discover-paging").Attribute("data-automatic", ""));
            }
        }

        public async Task<IActionResult> OnGetAsync()
        {
            await LoadDataAsync();

            // The filter form sends repeated and empty values; the address is shown in its shortest form.
            var canonical = Address(Current);
            if (Listed.Any() && Request.Query["handler"].Count == 0 && Request.Path.Value + Request.QueryString.Value != canonical)
            {
                return Redirect(canonical);
            }
            var availability = Stopwatch.GetTimestamp();
            await LoadAvailabilityAsync();
            Step("availability", availability);
            PreparePage();
            return Page();
        }

        // Each step of the page in Server-Timing after its shell and data parts, so a slow part shows on the live instance.
        // Only the plain page names them: its parts (Recommendations, Results) keep their own entries.
        private void Step(string name, long started)
        {
            if (Request.Query.ContainsKey("handler")) return;
            PageBudgets.Step(HttpContext, name, Stopwatch.GetElapsedTime(started));
        }

        private async Task<TResult?> Timed<TResult>(string name, Task<TResult?> read) where TResult : class
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                return await read;
            }
            finally
            {
                Step(name, started);
            }
        }

        public async Task<IActionResult> OnGetResultsAsync()
        {
            if (!texts.CanReadMedia()) return Forbid();

            await LoadDataAsync();
            await LoadAvailabilityAsync();
            PreparePage();
            return Partial("_UiComponent", Definition.Content[0]);
        }

        // Titles Discover keeps, while typing in the header search: grouped by type in the service's order, each opening its Work, then all results.
        public async Task<IActionResult> OnGetSuggestionsAsync()
        {
            if (!texts.CanReadMedia()) return Forbid();
            if (string.IsNullOrWhiteSpace(Query)) return Partial("_UiComponent", new Div().Class("app-search__results"));

            await LoadListedAsync();
            var found = await suggest.ExecuteAsync<BaseDataList<DiscoverSuggestionV1>>(new SuggestDiscoverDataV1(Query, Selected?.Slug), HttpContext.RequestAborted);
            var groups = found.Where(item => Chosen.Any(scope => scope.Slug == item.ScopeSlug)).GroupBy(item => item.ScopeSlug).Select(group => new Div([
                new A(new Icon(MediaAreas.Icons.GetValueOrDefault(group.Key, "search"), assets, 16), new Span(new Text("discover.type." + group.Key)).Class("app-search__type"),
                    new Span(new Text("common.seeAll"), new Icon("chevron-right", assets, 14)).Class("app-search__more"))
                    .Class("app-search__head").Attribute("href", Address(Current with { Types = [group.Key], Page = 1 })),
                .. group.Select(Suggestion)]).Class("app-search__group"));
            var all = new A(new ValueText(string.Format(CultureInfo.CurrentCulture, texts["search.all"], Query.Trim()))).Class("app-search__all").Attribute("href", Address(Current with { Page = 1 }));
            return Partial("_UiComponent", new Div([.. groups, all]).Class("app-search__results").Attribute("aria-label", texts["discover.suggestions"]));
        }

        private IUiComponent Suggestion(DiscoverSuggestionV1 item)
        {
            IUiComponent poster = item.PosterUrl is { } url
                ? new Img().Class("app-search__poster").Attribute("data-no-cover", "poster").Attribute("src", CoverPaths.Sized(url, 120)).Attribute("alt", "").Attribute("loading", "lazy")
                : new NoCover(assets, NoCoverKind.Poster, "app-search__poster");
            // Year · genre · rating as on the cards; whatever is unknown is left out.
            var facts = new List<IUiComponent>();
            if (item.ReleaseYear is { } year) facts.Add(new Span(new ValueText(year.ToString(CultureInfo.InvariantCulture))).Class("app-search__fact"));
            if (item.Genre is { } genre) facts.Add(new Span(new ValueText(genre)).Class("app-search__fact"));
            if (item.Rating is { } rating) facts.Add(new Span(new Icon("star", assets, 11), new ValueText(rating.ToString("0.0", CultureInfo.CurrentCulture))).Class("app-search__fact"));
            if (item.MediaStateTypeId == MediaStateType.Available) facts.Add(new Span(new Text("discover.known")).Class("app-search__known"));
            return new A(poster, new Span(new Strong([.. Highlighted(item.Title)]), new Span([.. facts]).Class("app-search__facts")).Class("app-search__text"))
                .Class("app-search__hit").Attribute("href", "/Details/" + item.WorkId.ToString(CultureInfo.InvariantCulture));
        }

        // The typed words marked in a title, each where it begins a word of the title, else where it first appears.
        private IEnumerable<IUiComponent> Highlighted(string title)
        {
            var marks = new List<(int Start, int End)>();
            foreach (var word in Regex.Matches(Query!, @"[\p{L}\p{N}]+").Select(match => match.Value))
            {
                var first = title.IndexOf(word, StringComparison.CurrentCultureIgnoreCase);
                var at = first;
                while (at > 0 && char.IsLetterOrDigit(title[at - 1])) at = title.IndexOf(word, at + 1, StringComparison.CurrentCultureIgnoreCase);
                var start = at >= 0 ? at : first;
                if (start >= 0) marks.Add((start, Math.Min(start + word.Length, title.Length)));
            }

            var written = 0;
            foreach (var (start, end) in marks.OrderBy(mark => mark.Start))
            {
                if (end <= written) continue;
                var from = Math.Max(start, written);
                if (from > written) yield return new ValueText(title[written..from]);
                yield return new Mark(new ValueText(title[from..end]));
                written = end;
            }

            if (written < title.Length) yield return new ValueText(title[written..]);
        }

        public async Task<IActionResult> OnGetRecommendationsAsync()
        {
            if (!texts.CanReadMedia()) return Forbid();
            Response.Headers.Vary = "X-Jularr-Fragment";
            await LoadRecommendationsAsync();

            // Native navigation keeps full SSR.
            if (Request.Headers["X-Jularr-Fragment"] != "recommendations")
            {
                await LoadDataAsync();
                await LoadAvailabilityAsync();
                PreparePage();
                return Page();
            }

            await LoadAvailabilityAsync();
            var recommendations = new Page();
            DefineRecommendations(recommendations);
            return Partial("_UiComponent", new Div([.. recommendations.Content]).Attribute("id", "discover-recommendations"));
        }

        protected override async Task LoadDataAsync()
        {
            if (!texts.CanReadMedia())
            {
                return;
            }

            var started = Stopwatch.GetTimestamp();
            await LoadListedAsync();
            Step("listed", started);
            started = Stopwatch.GetTimestamp();
            await LoadFilterOptionsAsync();
            Step("filters", started);

            var selected = Selected;
            try
            {
                if (!string.IsNullOrWhiteSpace(Query))
                {
                    await SearchAsync(selected);
                    return;
                }

                // Filtered titles replace the shelves; the first page keeps the highlights, read below.
                if (Filtering)
                {
                    await LoadFilteredAsync();
                    if (PageNumber > 1) return;
                }
                else if (selected is { IsCatalog: true } && View is { } catalogView && selected.Feeds.Contains(catalogView))
                {
                    _catalog = [.. (await catalogFeeds.ExecuteAsync<BaseDataList<DiscoverCatalogItemV1>>(new ReadDiscoverCatalogFeedDataV1(selected.MediaTypeId, catalogView, selected.MediaSubtypeId,
                        PageNumber, ChosenSort), HttpContext.RequestAborted)).Select(item => (selected, item))];
                    return;
                }

                if (!Filtering && selected is not null && View is { } view && selected.Feeds.Contains(view))
                {
                    _results = await feeds.ExecuteAsync<BaseDataList<DiscoverItemV1>>(new ReadDiscoverFeedDataV1(selected.MediaTypeId, view, PageNumber, ChosenSort), HttpContext.RequestAborted);
                    return;
                }
            }
            catch (ServiceUnavailableException exception)
            {
                // A search of series alone names the missing TheTVDB key.
                _providerUnavailable = true;
                if (exception.Code == "tvdb_key_missing") _providerNotice = "discover.tvdbKeyMissing";
                _results = selected is { IsCatalog: true } ? null : [];
                _catalog = selected is { IsCatalog: true } ? [] : null;
                return;
            }

            // Local shelves never wait for the provider; what does not depend on another read is read together.
            if (texts.CanArrangeHome())
            {
                started = Stopwatch.GetTimestamp();
                _layout = await readLayout.ExecuteAsync<BaseDataList<HomeShelfV1>>(new HomeLayoutParametersV1(), HttpContext.RequestAborted);
                Step("layout", started);
            }

            // The highlights continue and fill up from the same reads as the shelves, also while those shelves are hidden.
            var hero = View is null && !Filtering && string.IsNullOrWhiteSpace(Query);
            var shown = _layout.Where(shelf => !shelf.IsHidden).Select(shelf => shelf.HomeShelfTypeId).ToHashSet();
            var continueTask = Timed("continue", ReadWhenAsync((texts.CanPlay() || texts.CanRead()) && (hero || shown.Overlaps([HomeShelfType.ContinueWatching, HomeShelfType.ContinueListening, HomeShelfType.ContinueReading])),
                () => continuation.ExecuteAsync<BaseDataList<ContinueItemV1>>(new ReadContinueParametersV1(), HttpContext.RequestAborted)));

            // The chosen types narrow the read: a type without its subtypes, a subtype across its types.
            var recentTypes = IsAll && !Narrowed ? null : Chosen.Where(scope => scope.MediaSubtypeId is null).Select(scope => scope.MediaTypeId).ToArray();
            var recentSubtypes = IsAll && !Narrowed ? null : Chosen.Where(scope => scope.MediaSubtypeId is not null).Select(scope => scope.MediaSubtypeId!.Value).ToArray();
            var recentTask = Timed("recent", ReadWhenAsync(hero || shown.Contains(HomeShelfType.RecentlyAdded),
                () => library.ExecuteAsync<PageResult<LibraryItemV1>>(new ReadLibraryParametersV1(recentTypes, pageSize: 20, mediaSubtypeIds: recentSubtypes), HttpContext.RequestAborted)));
            // The watchlist shelf of the chosen types, on the page of all lists.
            var watchlistTask = Timed("watchlist", ReadWhenAsync(Feed is null && View is null && !Filtering && string.IsNullOrWhiteSpace(Query),
                () => readWatchlist.ExecuteAsync<PageResult<LibraryItemV1>>(new ReadWatchlistParametersV1(1, 20, recentTypes, recentSubtypes), HttpContext.RequestAborted)));
            var heroFeed = Feed is null ? DiscoverFeedType.Trending : FeedType;
            var keptTask = Timed("kept", ReadWhenAsync(hero && heroFeed is not null,
                () => readShelves.ExecuteAsync<BaseDataList<DiscoverShelfV1>>(new ReadDiscoverShelvesDataV1(selected?.Slug, [heroFeed!.Value]), HttpContext.RequestAborted)));
            // Series, which no catalog keeps whole, ask their list beside the other reads instead of after them.
            if (hero && heroFeed is { } listFeed)
            {
                foreach (var scope in Chosen.Where(scope => IsSeriesList(scope) && scope.Feeds.Contains(listFeed)))
                {
                    _heroLists[scope] = ReadHeroFeedAsync(scope, listFeed);
                }
            }

            await Task.WhenAll(continueTask, recentTask, keptTask, watchlistTask);
            _watchlist = (await watchlistTask)?.Items ?? _watchlist;

            _continue = (await continueTask) ?? _continue;
            _recent = (await recentTask)?.Items ?? _recent;
            if (hero)
            {
                started = Stopwatch.GetTimestamp();
                await LoadHeroAsync(await keptTask);
                Step("hero", started);
            }
        }

        // A read that is only started when its shelf is shown; otherwise null.
        private static async Task<TResult?> ReadWhenAsync<TResult>(bool shown, Func<Task<TResult>> read) where TResult : class => shown ? await read() : null;

        // Provider metadata stays cached; current local status is one bounded read for all cards.
        private async Task LoadAvailabilityAsync()
        {
            var ids = (_results ?? []).Concat(_shelves.SelectMany(shelf => shelf.Items)).Select(item => item.WorkId)
                .Concat(_genreAnswers.Values.SelectMany(columns => columns).SelectMany(column => column.Items.Select(item => item.WorkId).Concat(column.Catalog.Select(item => item.WorkId))))
                .Concat((_catalog ?? []).Select(entry => entry.Item.WorkId))
                .Concat(_catalogShelves.SelectMany(shelf => shelf.Items).Select(item => item.WorkId))
                .Concat(_known.Select(item => item.WorkId))
                .Distinct().ToArray();
            foreach (var batch in ids.Chunk(500))
            {
                var states = await readAvailability.ExecuteAsync<BaseDataList<WorkAvailabilityStateV1>>(new ReadWorkAvailabilityStatesParametersV1(batch), HttpContext.RequestAborted);
                foreach (var state in states) _availabilityByWork[state.Id] = state;
            }
        }

        // One type searches its own catalog or TMDB and pages as a grid; several show what Jularr keeps at once and every type with a provider as a place of its own
        // that SearchGroup fills when that provider answers, so no provider holds the page or another provider.
        private async Task SearchAsync(DiscoverScopeV1? selected)
        {
            // One type asked alone needs its answer for its grid, within the same short limit; a slow answer says so like any unavailable provider.
            if (selected is not null)
            {
                using var single = new SemaphoreSlim(1);
                if (selected.IsCatalog)
                {
                    var catalog = await SearchLimitedAsync(single, SearchLimit, async token =>
                        (await catalogSearch.ExecuteAsync<BaseDataList<DiscoverCatalogItemV1>>(new SearchDiscoverCatalogDataV1(selected.MediaTypeId, Query!, selected.MediaSubtypeId), token))
                            .Select(item => (selected, item)).ToList());
                    _catalog = catalog ?? throw new ServiceUnavailableException("discover_search_slow");
                    return;
                }

                _results = await SearchLimitedAsync(single, SearchLimit, token => search.ExecuteAsync<BaseDataList<DiscoverItemV1>>(new SearchDiscoverDataV1(Query!, selected.MediaTypeId, PageNumber), token))
                    ?? throw new ServiceUnavailableException("discover_search_slow");
                return;
            }

            _known = await suggest.ExecuteAsync<BaseDataList<DiscoverSuggestionV1>>(new SuggestDiscoverDataV1(Query!), HttpContext.RequestAborted);
            _pending = [.. Chosen.Where(HasSearchProvider)];
        }

        private static bool HasSearchProvider(DiscoverScopeV1 scope) => scope.IsCatalog || scope.MediaTypeId is MediaType.Movie or MediaType.Series;

        // One type's provider answers for its place in the search rows: its cards, none, or "failed" when it did not answer within the limit.
        public async Task<IActionResult> OnGetSearchGroupAsync(string? group)
        {
            if (!texts.CanReadMedia()) return Forbid();
            if (string.IsNullOrWhiteSpace(Query)) return new NoContentResult();

            await LoadListedAsync();
            if (Chosen.FirstOrDefault(scope => scope.Slug == group && HasSearchProvider(scope)) is not { } scope) return NotFound();

            using var gate = new SemaphoreSlim(1);
            IReadOnlyList<IUiComponent>? cards = null;
            if (scope.IsCatalog)
            {
                var found = await SearchLimitedAsync(gate, SearchLimit, async token => (await catalogSearch.ExecuteAsync<BaseDataList<DiscoverCatalogItemV1>>(
                    new SearchDiscoverCatalogDataV1(scope.MediaTypeId, Query!, scope.MediaSubtypeId), token)).Select(item => (scope, item)).ToList());
                if (found is not null)
                {
                    _catalog = found;
                    await LoadAvailabilityAsync();
                    cards = [.. Filtered(found).OrderBy(entry => Relevance(entry.Item.Title)).Take(SearchRowSize).Select(entry => CatalogCard(scope, entry.Item))];
                }
            }
            else
            {
                var found = await SearchLimitedAsync(gate, SearchLimit, token => search.ExecuteAsync<BaseDataList<DiscoverItemV1>>(new SearchDiscoverDataV1(Query!, scope.MediaTypeId), token));
                if (found is not null)
                {
                    _results = [.. found.Where(item => item.MediaTypeId == scope.MediaTypeId)];
                    await LoadAvailabilityAsync();
                    cards = [.. Filtered(_results).OrderBy(item => Relevance(item.Title)).Take(SearchRowSize).Select(Card)];
                }
            }

            var state = cards is null ? "failed" : cards.Count == 0 ? "empty" : "cards";
            return Partial("_UiComponent", new Div([.. cards ?? []]).Class("discover-search-answer").Attribute("data-state", state));
        }

        // The best match first: the exact title, then the titles that begin with the words.
        private int Relevance(string title)
        {
            var text = Query!.Trim();
            return title.Equals(text, StringComparison.CurrentCultureIgnoreCase) ? 0 : title.StartsWith(text, StringComparison.CurrentCultureIgnoreCase) ? 1 : 2;
        }

        // One provider's search within a limit; null when it failed or answered too late.
        private async Task<TResult?> SearchLimitedAsync<TResult>(SemaphoreSlim gate, TimeSpan within, Func<CancellationToken, Task<TResult>> read) where TResult : class
        {
            var requestAborted = HttpContext.RequestAborted;
            await gate.WaitAsync(requestAborted);
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
                limit.CancelAfter(within);
                return await read(limit.Token).WaitAsync(within + TimeSpan.FromMilliseconds(500), requestAborted);
            }
            catch (Exception exception) when (exception is ServiceUnavailableException || exception is TimeoutException || exception is OperationCanceledException && !requestAborted.IsCancellationRequested)
            {
                log.LogWarning("Discover search answered nothing: {Reason}", exception.Message);
                return null;
            }
            finally
            {
                gate.Release();
            }
        }

        // Each chosen type's kept titles as one row, the best match first and titles Jularr holds before others that match as well (a chosen sort replaces this); a type
        // with a provider that has no kept title yet is a row of grey cards. The rows keep their places while the providers answer: those with kept titles lead by their
        // best match, then the order of the media-type bar, then the others. See all searches that type alone.
        private List<IUiComponent> SearchRows()
        {
            var rows = Chosen.Select((scope, order) =>
            {
                var hits = _known.Where(item => item.ScopeSlug == scope.Slug
                        && Fits(item.MediaStateTypeId == MediaStateType.Available, item.MediaStateTypeId is null or MediaStateType.NotRequested, item.ReleaseYear))
                    .Select(item => (item.WorkId, item.Title, item.ReleaseYear, Local: item.MediaStateTypeId == MediaStateType.Available, Card: KnownCard(scope, item)))
                    .DistinctBy(hit => hit.WorkId);
                var ordered = (Sort switch
                {
                    "newest" => hits.OrderByDescending(hit => hit.ReleaseYear),
                    "az" => hits.OrderBy(hit => hit.Title, StringComparer.CurrentCultureIgnoreCase),
                    _ => hits.OrderBy(hit => Relevance(hit.Title)).ThenBy(hit => !hit.Local)
                }).Take(SearchRowSize).ToList();
                return (Scope: scope, Order: order, Hits: ordered, Waiting: _pending.Contains(scope));
            }).Where(row => row.Hits.Count > 0 || row.Waiting)
                .OrderBy(row => row.Hits.Count == 0 ? 1 : 0).ThenBy(row => row.Hits.Count == 0 ? 0 : row.Hits.Min(hit => Relevance(hit.Title))).ThenBy(row => row.Order);

            return [.. rows.Select(row =>
            {
                var cards = row.Hits.Select(hit => hit.Card).ToList();
                if (row.Waiting)
                {
                    var wait = new List<IUiComponent>();
                    for (var index = 0; index < 6; index++) wait.Add(new Div().Class("media-skeleton"));
                    cards.Add(new Div([.. wait]).Class("discover-skeletons discover-skeletons--shelf").Attribute("aria-hidden", "true")
                        .Attribute("data-search-group", row.Scope.Slug).Attribute("data-search-src", Address(Current with { Page = 1 }) + "&handler=SearchGroup&group=" + Uri.EscapeDataString(row.Scope.Slug)));
                }

                return (IUiComponent)new MediaShelf(assets, "discover.type." + row.Scope.Slug, Address(Current with { Types = [row.Scope.Slug], Page = 1 }), cards);
            })];
        }

        // The active mode narrows what the profile lists, except while a search asks for every mode.
        private bool Narrowed => !(texts.SearchesAllModes && !string.IsNullOrWhiteSpace(Query));

        private async Task LoadListedAsync()
        {
            if (_scopes is not null) return;
            var all = await readScopes.ExecuteAsync<BaseDataList<DiscoverScopeV1>>(new DiscoverParametersV1(), HttpContext.RequestAborted);
            _scopes = Narrowed ? [.. all.Where(scope => texts.Mode.Slugs.Contains(scope.Slug))] : all;
        }

        // Per chosen type its continued titles, then its best titles of the feed, then what the library added last, each title once; the device shows the first few
        // of each type, one place after the other across the types. Read from the whole catalogs; series, which TheTVDB never gives whole, from Discover's series list
        // (kept or asked live); one source of the first other type answers when none was found.
        private async Task LoadHeroAsync(BaseDataList<DiscoverShelfV1>? kept)
        {
            var featured = new Dictionary<DiscoverScopeV1, List<(long WorkId, HeroSlide Slide)>>();
            var feed = Feed is null ? DiscoverFeedType.Trending : FeedType;
            if (feed is { } heroFeed && kept is not null)
            {
                foreach (var scope in Chosen.Where(scope => scope.Feeds.Contains(heroFeed)))
                {
                    // Titles with artwork lead; the others fill up.
                    if (kept.FirstOrDefault(shelf => shelf.ScopeSlug == scope.Slug && shelf.DiscoverFeedTypeId == heroFeed) is { } shelf)
                    {
                        featured[scope] = scope.IsCatalog
                            ? [.. Filtered(shelf.CatalogItems.Select(item => (scope, item))).Select(entry => entry.Item).OrderBy(item => item.PosterUrl is null).Take(HeroPerType)
                                .Select(item => (item.WorkId, CatalogSlide(scope, item, heroFeed)))]
                            : [.. Filtered(shelf.Items).OrderBy(item => item.BackdropUrl is null && item.PosterUrl is null).Take(HeroPerType).Select(item => (item.WorkId, ItemSlide(scope, item, heroFeed)))];
                    }
                    else if (IsSeriesList(scope) && await (_heroLists.GetValueOrDefault(scope) ?? ReadHeroFeedAsync(scope, heroFeed)) is { } listed)
                    {
                        featured[scope] = [.. Filtered(listed).OrderBy(item => item.BackdropUrl is null && item.PosterUrl is null).Take(HeroPerType).Select(item => (item.WorkId, ItemSlide(scope, item, heroFeed)))];
                    }
                }

                // The series list does not stand in for the other types.
                if (heroFeed == DiscoverFeedType.Trending && !featured.Any(entry => entry.Value.Count > 0 && !IsSeriesList(entry.Key)))
                {
                    await AddFallbackSlidesAsync(featured);
                }
            }

            // Continued titles count only while the device shows them, so a type keeps enough others to fill its places; Pass is the place within the type.
            var perScope = new List<List<HeroSlide>>();
            foreach (var scope in Chosen)
            {
                var own = new List<(long WorkId, HeroSlide Slide)>();
                if (Feed is null or "continue")
                {
                    own.AddRange(_continue.Where(item => InScope(scope, item.MediaTypeId, item.MediaSubtypeId)).Take(HeroPerType).Select(item => (item.WorkId, ContinueSlide(scope, item))));
                }

                own.AddRange(featured.GetValueOrDefault(scope) ?? []);
                if (Feed is null)
                {
                    own.AddRange(_recent.Where(item => InScope(scope, item.MediaTypeId, item.MediaSubtypeId) && Fits(true, item.MediaStateTypeId == MediaStateType.NotRequested, item.ReleaseYear))
                        .Select(item => (item.Id, RecentSlide(scope, item))));
                }

                var unique = own.DistinctBy(entry => entry.WorkId).Select(entry => entry.Slide).ToList();
                perScope.Add([.. unique.Where(slide => slide.IsContinue).Concat(unique.Where(slide => !slide.IsContinue).Take(HeroPerType)).Select((slide, pass) => slide with { Pass = pass })]);
            }

            var slides = new List<HeroSlide>();
            for (var pass = 0; perScope.Any(own => own.Count > pass); pass++)
            {
                slides.AddRange(perScope.Where(own => own.Count > pass).Select(own => own[pass]));
            }

            _hero = slides;
        }

        // Series come from TMDB's lists as TheTVDB's titles, never from a catalog read whole.
        private static bool IsSeriesList(DiscoverScopeV1 scope) => scope is { IsCatalog: false, MediaTypeId: MediaType.Series };

        // Discover's own list of the type: the kept one while the Caching module keeps lists, else the provider's answer; a provider that answers late never holds the page.
        private async Task<IReadOnlyList<DiscoverItemV1>?> ReadHeroFeedAsync(DiscoverScopeV1 scope, DiscoverFeedType feed)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(HttpContext.RequestAborted);
            limit.CancelAfter(HeroLimit);
            try
            {
                return await feeds.ExecuteAsync<BaseDataList<DiscoverItemV1>>(new ReadDiscoverFeedDataV1(scope.MediaTypeId, feed), limit.Token);
            }
            catch (Exception exception) when (exception is ServiceUnavailableException || exception is OperationCanceledException && !HttpContext.RequestAborted.IsCancellationRequested)
            {
                return null;
            }
        }

        // Without a catalog read whole, the first other type that has trending titles asks its provider; the series list was asked already.
        private async Task AddFallbackSlidesAsync(Dictionary<DiscoverScopeV1, List<(long WorkId, HeroSlide Slide)>> featured)
        {
            var scope = Chosen.FirstOrDefault(scope => scope.Feeds.Contains(DiscoverFeedType.Trending) && !IsSeriesList(scope));
            if (scope is null)
            {
                return;
            }

            // A provider that answers late never holds the page's HTML.
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(HttpContext.RequestAborted);
            limit.CancelAfter(HeroLimit);
            try
            {
                if (scope.IsCatalog)
                {
                    var items = await catalogFeeds.ExecuteAsync<BaseDataList<DiscoverCatalogItemV1>>(
                        new ReadDiscoverCatalogFeedDataV1(scope.MediaTypeId, DiscoverFeedType.Trending, scope.MediaSubtypeId), limit.Token);
                    featured[scope] = [.. Filtered(items.Select(value => (scope, value))).Select(entry => entry.Item).OrderBy(value => value.PosterUrl is null).Take(HeroPerType)
                        .Select(item => (item.WorkId, CatalogSlide(scope, item, DiscoverFeedType.Trending)))];
                    return;
                }

                var results = await feeds.ExecuteAsync<BaseDataList<DiscoverItemV1>>(new ReadDiscoverFeedDataV1(scope.MediaTypeId, DiscoverFeedType.Trending), limit.Token);
                featured[scope] = [.. Filtered(results).OrderBy(value => value.BackdropUrl is null && value.PosterUrl is null).Take(HeroPerType)
                    .Select(item => (item.WorkId, ItemSlide(scope, item, DiscoverFeedType.Trending)))];
            }
            catch (Exception exception) when (exception is ServiceUnavailableException || exception is OperationCanceledException && !HttpContext.RequestAborted.IsCancellationRequested)
            {
                // Optional highlights must never prevent local shelves from rendering.
            }
        }

        private string Overline(DiscoverScopeV1 scope, string feedKey) => texts["discover.type." + scope.Slug] + " · " + texts[feedKey];

        // The title opens its Work, where one nobody asked for yet is requested.
        private HeroSlide CatalogSlide(DiscoverScopeV1 scope, DiscoverCatalogItemV1 item, DiscoverFeedType feed)
        {
            var href = CatalogHref(item);
            var requestable = item.MediaStateTypeId == MediaStateType.NotRequested && texts.CanRequest();
            return new HeroSlide(item.Title, null, item.PosterUrl, Overline(scope, FeedLabel(scope, feed)), item.Author, requestable ? "discover.action.request" : "media.details", href,
                requestable ? "plus" : null, requestable ? href : null, scope.Slug, 0);
        }

        private HeroSlide ItemSlide(DiscoverScopeV1 scope, DiscoverItemV1 item, DiscoverFeedType feed)
        {
            var (actionKey, actionHref) = Action(item);
            return new HeroSlide(item.Title, item.BackdropUrl, item.PosterUrl, Overline(scope, FeedLabel(scope, feed)), item.Overview, ShortKey(actionKey) ?? "media.details", actionHref ?? DetailsHref(item),
                actionKey switch { "request.create" => "plus", "media.watch" => "play", _ => null }, actionKey is null ? null : DetailsHref(item), scope.Slug, 0);
        }

        private HeroSlide ContinueSlide(DiscoverScopeV1 scope, ContinueItemV1 item)
        {
            var readable = ReadableMedia.IsReadable(item.MediaAssetTypeId);
            var listening = item.MediaAssetTypeId == MediaAssetType.Audio;
            return new HeroSlide(item.Title, null, item.PosterUrl, Overline(scope, "discover.feed.Continue"), null,
                readable ? "discover.action.continueRead" : listening ? "discover.action.continueHear" : "media.continue",
                (readable ? "/Read/" : "/Player/") + item.MediaAssetId.ToString(CultureInfo.InvariantCulture), readable ? "book" : "play",
                "/Details/" + item.WorkId.ToString(CultureInfo.InvariantCulture), scope.Slug, 0, true);
        }

        // A title the library added lately opens its Work.
        private HeroSlide RecentSlide(DiscoverScopeV1 scope, LibraryItemV1 item) =>
            new(item.Title, null, item.PosterUrl, Overline(scope, "discover.recentlyAdded"), null, "media.details", "/Details/" + item.Id.ToString(CultureInfo.InvariantCulture), null, null, scope.Slug, 0);

        // One shelf of a provider: what it answered, or that it did not answer in time.
        // A row of the page: a list of one type, or a genre of the types that know it (the list is then unused).
        private sealed record Row(IReadOnlyList<DiscoverScopeV1> Scopes, DiscoverFeedType Feed, Genre? Genre = null)
        {
            public DiscoverScopeV1 Scope => Scopes[0];
        }

        private sealed record ShelfAnswer(DiscoverScopeV1 Scope, DiscoverFeedType Feed, IReadOnlyList<DiscoverItemV1>? Items, IReadOnlyList<DiscoverCatalogItemV1>? Catalog, bool Failed);

        // The rows of each mode with all its types: a top 10 first where the mode has one, then its lists in the order a viewer looks for them.
        private static readonly IReadOnlyDictionary<string, (string Scope, DiscoverFeedType Feed)[]> ModeRows = new Dictionary<string, (string, DiscoverFeedType)[]>(StringComparer.Ordinal)
        {
            ["watch"] = [("movies", DiscoverFeedType.Trending), ("series", DiscoverFeedType.Trending), ("movies", DiscoverFeedType.New), ("series", DiscoverFeedType.New),
                ("movies", DiscoverFeedType.Upcoming), ("series", DiscoverFeedType.Upcoming), ("movies", DiscoverFeedType.Top), ("series", DiscoverFeedType.Top)],
            ["animanga"] = [("anime", DiscoverFeedType.Season), ("anime", DiscoverFeedType.Trending), ("manga", DiscoverFeedType.Trending), ("anime", DiscoverFeedType.NextSeason),
                ("lightnovels", DiscoverFeedType.Trending), ("manga", DiscoverFeedType.New), ("anime", DiscoverFeedType.Top100), ("manga", DiscoverFeedType.Top100)],
            ["read"] = [("books", DiscoverFeedType.Trending), ("books", DiscoverFeedType.Popular), ("books", DiscoverFeedType.New), ("books", DiscoverFeedType.Classics)],
            ["hear"] = [("music", DiscoverFeedType.Popular), ("music", DiscoverFeedType.New)],
            ["play"] = [("games", DiscoverFeedType.Popular), ("games", DiscoverFeedType.New), ("games", DiscoverFeedType.Upcoming), ("games", DiscoverFeedType.Top), ("games", DiscoverFeedType.Retro)]
        };

        // The top 10 of each mode: the list a viewer asks about first.
        private static readonly IReadOnlyDictionary<string, (string Scope, DiscoverFeedType Feed)> ModeTop = new Dictionary<string, (string, DiscoverFeedType)>(StringComparer.Ordinal)
        {
            ["watch"] = ("movies", DiscoverFeedType.Trending),
            ["animanga"] = ("anime", DiscoverFeedType.Trending),
            ["read"] = ("books", DiscoverFeedType.Trending),
            ["hear"] = ("music", DiscoverFeedType.Popular),
            ["play"] = ("games", DiscoverFeedType.Popular)
        };

        // The rows of the page of all lists: the mode's own rows when all its types are chosen, else each chosen type's lists in its order;
        // one list alone (a feed tab) shows that list of every chosen type.
        private IReadOnlyList<Row> Rows()
        {
            if (FeedType is { } only) return [.. Chosen.Where(scope => scope.Feeds.Contains(only)).Select(scope => new Row([scope], only))];
            var lists = Chosen.SelectMany(scope => scope.Feeds.Select(feed => new Row([scope], feed))).ToList();
            if (IsAll && Narrowed && ModeRows.TryGetValue(texts.Mode.Key, out var rows))
            {
                var mode = rows.Select(row => (Scope: Chosen.FirstOrDefault(scope => scope.Slug == row.Scope), row.Feed))
                    .Where(row => row.Scope is not null && row.Scope.Feeds.Contains(row.Feed)).Select(row => new Row([row.Scope!], row.Feed)).ToList();
                if (mode.Count > 0) lists = mode;
            }

            return [.. lists, .. GenreRows()];
        }

        // A strip of the genre rows' names above the rows, as streaming sites have it: each links to that genre's grid. It keeps its height and slides sideways.
        private IUiComponent? GenreChips()
        {
            var rows = GenreRows().ToList();
            if (rows.Count == 0) return null;
            return new Nav([.. rows.Select(row => new A(new Text("discover.genre." + row.Genre)).Class("discover-genres__chip").Attribute("href", GenreAddress(row.Scopes, row.Genre!.Value)))])
                .Class("discover-genres").Attribute("aria-label", texts["discover.filter.genres"]);
        }

        // The mode's popular genres after its lists, each for the chosen types that know it.
        private IEnumerable<Row> GenreRows() => !Narrowed || FeedType is not null ? [] : DiscoverGenreRows.For(texts.Mode.Key)
            .Select(entry => (entry.Genre, Scopes: Chosen.Where(scope => entry.Scopes.Contains(scope.Slug)).ToList())).Where(entry => entry.Scopes.Count > 0)
            .Select(entry => new Row(entry.Scopes, DiscoverFeedType.Trending, entry.Genre));

        // The grid of one genre: the types of its row, with the filter's own address.
        private string GenreAddress(IReadOnlyList<DiscoverScopeV1> scopes, Genre genre)
        {
            var types = TypeAddress([.. scopes.Select(scope => scope.Slug)]);
            return types + (types.Contains('?') ? "&" : "?") + "genre=" + genre;
        }

        // Whether a row is its mode's top 10 on the page of all the mode's types; a type chosen alone shows its lists whole.
        private bool IsTop(DiscoverScopeV1 scope, DiscoverFeedType feed) => FeedType is null && IsAll && Narrowed
            && ModeTop.TryGetValue(texts.Mode.Key, out var top) && top == (scope.Slug, feed);

        // "For you", then a row for each genre the profile likes; each mixes its types one after the other.
        private void AddTaste(Page page)
        {
            foreach (var row in _taste.GroupBy(shelf => shelf.GenreId))
            {
                var columns = row.Select(shelf => Chosen.FirstOrDefault(scope => scope.Slug == shelf.ScopeSlug) is { } scope
                    ? (scope.IsCatalog ? Filtered(shelf.CatalogItems.Select(item => (scope, item))).Select(entry => CatalogCard(scope, entry.Item)) : Filtered(shelf.Items).Select(Card)).ToList()
                    : []).ToList();
                var cards = Enumerable.Range(0, columns.Count == 0 ? 0 : columns.Max(column => column.Count))
                    .SelectMany(index => columns.Where(column => index < column.Count).Select(column => column[index])).Take(20).ToList();
                var title = row.Key is { } genre ? string.Format(CultureInfo.CurrentCulture, texts["discover.becauseGenre"], texts["discover.genre." + genre]) : texts["discover.forYou"];
                page.Content.Add(new MediaShelf(assets, "discover.forYou", null, cards, title: title));
            }
        }

        // The part of the recommendation shelves the address names (p): the page's rows in their order.
        private async Task LoadRecommendationsAsync()
        {
            await LoadListedAsync();
            var started = Stopwatch.GetTimestamp();
            var all = Rows();
            var first = (Math.Clamp(PageNumber, 1, MaximumPart) - 1) * ShelvesPerPart;
            var part = all.Skip(first).Take(ShelvesPerPart).ToList();
            var lists = part.Where(row => row.Genre is null).ToList();
            _recommendationsRead = true;
            _moreShelves = all.Count > first + ShelvesPerPart;
            _rowOrder.AddRange(part);

            // The profile's own rows come before the genre rows (the part that holds the first genre row), or close the page when it has none; read locally beside that part.
            var firstGenre = all.ToList().FindIndex(row => row.Genre is not null);
            var tastePart = firstGenre >= 0 ? firstGenre >= first && firstGenre < first + ShelvesPerPart : !_moreShelves;
            var taste = tastePart && FeedType is null && Chosen.Count > 0
                ? readTaste.ExecuteAsync<BaseDataList<DiscoverTasteShelfV1>>(new ReadDiscoverTasteDataV1([.. Chosen.Select(scope => scope.Slug)]), HttpContext.RequestAborted)
                : Task.FromResult(new BaseDataList<DiscoverTasteShelfV1>([]));

            // Catalogs read whole answer the part's shelves of each type in one read; the others ask their providers shelf by shelf, together.
            var reads = lists.GroupBy(shelf => shelf.Scope).Select(group => readShelves.ExecuteAsync<BaseDataList<DiscoverShelfV1>>(
                new ReadDiscoverShelvesDataV1(group.Key.Slug, [.. group.Select(shelf => shelf.Feed)]), HttpContext.RequestAborted)).ToList();
            var whole = (await Task.WhenAll(reads)).SelectMany(shelves => shelves).ToList();
            var wholeMilliseconds = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            using var gate = new SemaphoreSlim(ShelfConcurrency);
            var genres = part.Where(row => row.Genre is not null).Select(row => ReadGenreRowAsync(row, gate)).ToList();
            var answers = lists.Select(shelf => whole.FirstOrDefault(kept => kept.ScopeSlug == shelf.Scope.Slug && kept.DiscoverFeedTypeId == shelf.Feed) is { } kept
                ? Task.FromResult(new ShelfAnswer(shelf.Scope, shelf.Feed, shelf.Scope.IsCatalog ? null : kept.Items, shelf.Scope.IsCatalog ? kept.CatalogItems : null, false))
                : ReadProviderShelfAsync(shelf.Scope, shelf.Feed, gate)).ToList();

            _taste = await taste;
            await Task.WhenAll(genres);

            // In the order of the media-type bar.
            foreach (var answer in await Task.WhenAll(answers))
            {
                if (answer.Failed) _providerUnavailable = true;
                else if (answer.Catalog is not null) _catalogShelves.Add((answer.Scope, answer.Feed, answer.Catalog));
                else if (answer.Items is not null) _shelves.Add((answer.Scope.MediaTypeId, answer.Feed, answer.Items));
            }

            var total = Stopwatch.GetElapsedTime(started);
            HttpContext.Response.Headers.Append("Server-Timing", $"local;dur={wholeMilliseconds}, shelves;dur={(long)total.TotalMilliseconds}");
            if (total > SlowShelf) log.LogInformation("Discover shelves: {Shelves} shelves in {Milliseconds} ms ({Local} ms for the local ones)", answers.Count, (long)total.TotalMilliseconds, wholeMilliseconds);
        }

        // A genre row's cards, the types taking turns title by title.
        private List<IUiComponent> GenreCards(Row row)
        {
            if (!_genreAnswers.TryGetValue(row, out var answers)) return [];
            var perType = answers.Select(column => column.Scope.IsCatalog
                ? Filtered(column.Catalog.Select(item => (column.Scope, item))).Select(entry => CatalogCard(column.Scope, entry.Item)).ToList()
                : Filtered(column.Items).Select(Card).ToList()).ToList();
            return [.. Enumerable.Range(0, perType.Count == 0 ? 0 : perType.Max(column => column.Count))
                .SelectMany(index => perType.Where(column => index < column.Count).Select(column => column[index])).Take(20)];
        }

        // The first page of a genre for each type of its row, together; a type that does not answer leaves the others.
        private async Task ReadGenreRowAsync(Row row, SemaphoreSlim gate)
        {
            var requestAborted = HttpContext.RequestAborted;
            var columns = await Task.WhenAll(row.Scopes.Select(async scope =>
            {
                await gate.WaitAsync(requestAborted);
                var started = Stopwatch.GetTimestamp();
                try
                {
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
                    limit.CancelAfter(ShelfLimit);
                    var page = await filtered.ExecuteAsync<DiscoverFilteredV1>(new ReadDiscoverFilteredDataV1(scope.Slug, 1, null, [row.Genre!.Value]), limit.Token);
                    return (Scope: scope, Items: (IReadOnlyList<DiscoverItemV1>)page.Items, Catalog: (IReadOnlyList<DiscoverCatalogItemV1>)page.CatalogItems);
                }
                catch (Exception exception) when (exception is ServiceUnavailableException or KeyNotFoundException or DataValidationException || exception is OperationCanceledException && !requestAborted.IsCancellationRequested)
                {
                    return (Scope: scope, Items: (IReadOnlyList<DiscoverItemV1>)[], Catalog: (IReadOnlyList<DiscoverCatalogItemV1>)[]);
                }
                finally
                {
                    gate.Release();
                    var elapsed = Stopwatch.GetElapsedTime(started);
                    if (elapsed > SlowShelf) log.LogWarning("Slow Discover genre row {Scope}/{Genre}: {Milliseconds} ms", scope.Slug, row.Genre, (long)elapsed.TotalMilliseconds);
                }
            }));
            lock (_genreAnswers) _genreAnswers[row] = columns;
        }

        private async Task<ShelfAnswer> ReadProviderShelfAsync(DiscoverScopeV1 scope, DiscoverFeedType feed, SemaphoreSlim gate)
        {
            var requestAborted = HttpContext.RequestAborted;
            await gate.WaitAsync(requestAborted);
            var started = Stopwatch.GetTimestamp();
            var outcome = "answered";
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
                limit.CancelAfter(ShelfLimit);
                if (scope.IsCatalog)
                {
                    return new ShelfAnswer(scope, feed, null, await catalogFeeds.ExecuteAsync<BaseDataList<DiscoverCatalogItemV1>>(new ReadDiscoverCatalogFeedDataV1(scope.MediaTypeId, feed, scope.MediaSubtypeId), limit.Token), false);
                }

                return new ShelfAnswer(scope, feed, await feeds.ExecuteAsync<BaseDataList<DiscoverItemV1>>(new ReadDiscoverFeedDataV1(scope.MediaTypeId, feed), limit.Token), null, false);
            }
            catch (Exception exception) when (exception is ServiceUnavailableException or KeyNotFoundException || exception is OperationCanceledException && !requestAborted.IsCancellationRequested)
            {
                // Other shelves remain useful; a list its provider does not know is one that did not answer.
                outcome = exception is OperationCanceledException ? "timed out" : "unavailable";
                return new ShelfAnswer(scope, feed, null, null, true);
            }
            finally
            {
                gate.Release();
                var elapsed = Stopwatch.GetElapsedTime(started);
                if (elapsed > SlowShelf) log.LogWarning("Slow Discover shelf {Scope}/{Feed}: {Outcome} after {Milliseconds} ms", scope.Slug, feed, outcome, (long)elapsed.TotalMilliseconds);
            }
        }

        // The availability and year choices narrow what is listed; the provider or the catalog orders it.
        private IEnumerable<DiscoverItemV1> Filtered(IEnumerable<DiscoverItemV1> items) =>
            items.Where(item => Fits(item.MediaStateTypeId == MediaStateType.Available, item.MediaStateTypeId == MediaStateType.NotRequested, item.ReleaseYear));

        private IEnumerable<(DiscoverScopeV1 Scope, DiscoverCatalogItemV1 Item)> Filtered(IEnumerable<(DiscoverScopeV1 Scope, DiscoverCatalogItemV1 Item)> items) =>
            items.Where(entry => Fits(entry.Item.MediaStateTypeId == MediaStateType.Available, entry.Item.MediaStateTypeId == MediaStateType.NotRequested, entry.Item.ReleaseYear));

        private bool Fits(bool isLocal, bool canBeRequested, int? releaseYear) =>
            (Availability != "local" || isLocal) && (Availability != "request" || canBeRequested);

        // The token of the quick request on the cards, taken once per request.
        private string Csrf => _csrf ??= antiforgery.GetAndStoreTokens(HttpContext).RequestToken ?? "";

        // A Work belongs to the scope of its subtype, else of its type: series without anime, books without manga and light novels.
        private bool MediaTypeChosen(MediaType type, MediaSubtype? subtype) => IsAll && !Narrowed || Chosen.Any(scope => InScope(scope, type, subtype));

        private static bool InScope(DiscoverScopeV1 scope, MediaType type, MediaSubtype? subtype) => scope.Slug == LibraryScopes.Slug(type, subtype);

        private IUiComponent Card(DiscoverItemV1 item)
        {
            var (actionKey, actionHref) = Action(item);
            var card = MediaCard.For(assets, item, DetailsHref(item));
            if (_availabilityByWork.TryGetValue(item.WorkId, out var state))
                card.Availability(new MediaAvailability(assets, state.AvailabilityStateId, state.AvailableUnits, state.MonitoredUnits));
            if (actionKey == "media.request") card.Request(item.WorkId, Csrf);
            else if (item.MediaStateTypeId == MediaStateType.Requested && texts.CanRequest()) card.Request(item.WorkId, null, AcquisitionRequestStatusType.Open);
            else if (actionKey is not null && actionHref is not null) card.Action(ShortKey(actionKey)!, actionHref);
            return card.Bookmark(new MediaBookmark(assets, item.WorkId));
        }

        // The title opens its Work, where one nobody asked for yet is requested.
        private IUiComponent CatalogCard(DiscoverScopeV1 scope, DiscoverCatalogItemV1 item)
        {
            var href = CatalogHref(item);
            // A Narō web novel says so beside the published light novels; a catalog that names the format shows it instead of the type.
            var label = item.Namespace == WebNovelSource ? "discover.webNovel"
                : item.CatalogFormatId is { } format ? "discover.format." + format : MediaTypeLabel.Key(scope.MediaTypeId, scope.MediaSubtypeId);
            var card = new MediaCard(assets, item.Title, href, item.PosterUrl).Facts(item.ReleaseYear, label, item.Rating)
                .HoverPreview(MediaPreviewAddress.Work(item.WorkId)).State(item.MediaStateTypeId);
            // An anime with a German dub says so on its cover: "DE", the full words for screen readers.
            if (item.HasGermanDub)
                card.Label(new Span(new Icon("globe", assets, 11), new ValueText("DE")).Class("media-card__dub").Attribute("aria-label", texts["media.germanDub"]));
            if (_availabilityByWork.TryGetValue(item.WorkId, out var availability))
                card.Availability(new MediaAvailability(assets, availability.AvailabilityStateId, availability.AvailableUnits, availability.MonitoredUnits));
            if (item.MediaStateTypeId == MediaStateType.NotRequested && texts.CanRequest()) card.Request(item.WorkId, Csrf);
            else if (item.MediaStateTypeId == MediaStateType.Requested && texts.CanRequest()) card.Request(item.WorkId, null, AcquisitionRequestStatusType.Open);
            return card.Bookmark(new MediaBookmark(assets, item.WorkId));
        }

        // A kept title found by the search, shown like a catalog card.
        private IUiComponent KnownCard(DiscoverScopeV1 scope, DiscoverSuggestionV1 item)
        {
            var href = "/Details/" + item.WorkId.ToString(CultureInfo.InvariantCulture);
            var state = item.MediaStateTypeId ?? MediaStateType.NotRequested;
            var card = new MediaCard(assets, item.Title, href, item.PosterUrl).Facts(item.ReleaseYear, MediaTypeLabel.Key(scope.MediaTypeId, scope.MediaSubtypeId), item.Rating)
                .HoverPreview(MediaPreviewAddress.Work(item.WorkId)).State(state);
            if (_availabilityByWork.TryGetValue(item.WorkId, out var availability))
                card.Availability(new MediaAvailability(assets, availability.AvailabilityStateId, availability.AvailableUnits, availability.MonitoredUnits));
            if (state == MediaStateType.NotRequested && texts.CanRequest()) card.Action("discover.action.request", href);
            return card.Bookmark(new MediaBookmark(assets, item.WorkId));
        }

        // An anime entry opens its series at its season.
        private static string CatalogHref(DiscoverCatalogItemV1 item) =>
            "/Details/" + item.WorkId.ToString(CultureInfo.InvariantCulture) + (item.SeasonNumber is { } season ? "?season=" + season.ToString(CultureInfo.InvariantCulture) : "");

        // The word on an action is short: the icon and the verb.
        private static string? ShortKey(string? key) => key switch
        {
            "request.create" => "discover.action.request",
            "media.watch" => "discover.action.watch",
            _ => key
        };

        // The canonical next step: use what exists, request what is missing.
        private (string? Key, string? Href) Action(DiscoverItemV1 item) => item.MediaStateTypeId switch
        {
            MediaStateType.Available when item.PlexUrl is { } plex && !texts.CanPlay() => ("media.openInPlex", plex),
            MediaStateType.Available => ("media.watch", DetailsHref(item)),
            MediaStateType.NotRequested when texts.CanRequest() => ("media.request", DetailsHref(item)),
            _ => (null, null)
        };

        private static string DetailsHref(DiscoverItemV1 item) => "/Details/" + item.WorkId.ToString(CultureInfo.InvariantCulture);

        // Everything the address holds; links change one part and keep the rest.
        // Filters keeps the chosen filters; another media type starts without them.
        private sealed record State(IReadOnlyList<string> Types, string? Feed, string? Sort, string? Availability, bool Filters, string? Query, DiscoverFeedType? View, int Page, bool AllModes = false);

        private State Current => new(IsAll ? [] : [.. Chosen.Select(scope => scope.Slug)], Feed,
            (ChosenSort ?? FilterSort) is { } sort ? SortSlugs.First(entry => entry.Sort == sort).Slug : null, Availability, true, Query?.Trim(), View, PageNumber,
            texts.SearchesAllModes);

        private static string? Known(string? value, params string[] allowed) => allowed.Contains(value) ? value : null;

        // Types are left out for all of them.
        private string? TypeParameter(IReadOnlyList<string> types) => types.Count == 0 || Listed.All(scope => types.Contains(scope.Slug)) ? null : string.Join(',', types);

        private string Address(State state, (string Name, string? Value)? without = null)
        {
            var values = new List<string>();
            if (TypeParameter(state.Types) is { } types) values.Add("type=" + Uri.EscapeDataString(types).Replace("%2C", ","));
            var searching = !string.IsNullOrWhiteSpace(state.Query);
            if (state.Feed is not null && !searching && state.View is null) values.Add("feed=" + Uri.EscapeDataString(state.Feed));
            if (state.View is not null && !searching) values.Add("view=" + state.View);
            if (state.Sort is not null && (state.View is not null || state.Filters && Filtering) && !searching) values.Add("sort=" + Uri.EscapeDataString(state.Sort));
            if (state.Availability is not null) values.Add("availability=" + Uri.EscapeDataString(state.Availability));
            if (state.Filters) values.AddRange(FilterValues(without));
            if (searching) values.Add("q=" + Uri.EscapeDataString(state.Query!));
            if (searching && state.AllModes) values.Add("scope=all");
            if (state.Page > 1) values.Add("p=" + state.Page.ToString(CultureInfo.InvariantCulture));
            return values.Count == 0 ? "/" : "/?" + string.Join('&', values);
        }
    }
}
