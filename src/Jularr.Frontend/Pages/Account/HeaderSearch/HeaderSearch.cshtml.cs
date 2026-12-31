using System.Globalization;
using System.Text.RegularExpressions;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Service.User.Discover.V1;
using Jularr.Frontend.Framework;
using Microsoft.AspNetCore.Mvc;

namespace Jularr.Frontend.Pages.Account.HeaderSearch
{
    // What opens under the header search of the pages that stay here while typing (Pages/Shared/HeaderSearch.ts): the titles Discover keeps, grouped by type in the
    // service's order, each opening its title page, then all results on base's Discover. Only the handler answers; the search itself is Discover's.
    public sealed class HeaderSearchModel(ReadDiscoverScopesV1 readScopes, SuggestDiscoverV1 suggest, UiText texts, FrontendAssets assets) : JularrPage
    {
        [BindProperty(SupportsGet = true, Name = "q")]
        public string? Query { get; set; }

        [BindProperty(SupportsGet = true, Name = "type")]
        public string[]? TypeSlugs { get; set; }

        protected override void Define(Page page) { }

        public IActionResult OnGet() => NotFound();

        public async Task<IActionResult> OnGetSuggestionsAsync()
        {
            if (!texts.CanReadMedia()) return Forbid();
            if (string.IsNullOrWhiteSpace(Query)) return Partial("_UiComponent", new Div().Class("app-search__results"));

            // The types of the active mode, unless the chip widens the search to every mode; one asked type narrows it further.
            var all = await readScopes.ExecuteAsync<BaseDataList<DiscoverScopeV1>>(new DiscoverParametersV1(), HttpContext.RequestAborted);
            IReadOnlyList<DiscoverScopeV1> listed = texts.SearchesAllModes ? [.. all] : [.. all.Where(scope => texts.Mode.Slugs.Contains(scope.Slug))];
            var asked = (TypeSlugs ?? []).SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToHashSet();
            var chosen = listed.Where(scope => asked.Contains(scope.Slug)).ToList();
            var scopes = chosen.Count > 0 ? chosen : listed;

            var found = await suggest.ExecuteAsync<BaseDataList<DiscoverSuggestionV1>>(new SuggestDiscoverDataV1(Query, scopes.Count == 1 ? scopes[0].Slug : null), HttpContext.RequestAborted);
            var groups = found.Where(item => scopes.Any(scope => scope.Slug == item.ScopeSlug)).GroupBy(item => item.ScopeSlug).Select(group => new Div([
                new A(new Icon(MediaAreas.Icons.GetValueOrDefault(group.Key, "search"), assets, 16), new Span(new Text("discover.type." + group.Key)).Class("app-search__type"),
                    new Span(new Text("common.seeAll"), new Icon("chevron-right", assets, 14)).Class("app-search__more"))
                    .Class("app-search__head").Attribute("href", Results(group.Key)),
                .. group.Select(Suggestion)]).Class("app-search__group"));
            var everything = new A(new ValueText(string.Format(CultureInfo.CurrentCulture, texts["search.all"], Query.Trim()))).Class("app-search__all")
                .Attribute("href", Results(asked.Count > 0 ? string.Join(',', asked) : null));
            return Partial("_UiComponent", new Div([.. groups, everything]).Class("app-search__results").Attribute("aria-label", texts["discover.suggestions"]));
        }

        // The old address of a search; it leads on to base's page of it (OldPageAddresses).
        private string Results(string? type) =>
            "/?" + (type is null ? "" : "type=" + type + "&") + "q=" + Uri.EscapeDataString(Query!.Trim()) + (texts.SearchesAllModes ? "&scope=all" : "");

        private IUiComponent Suggestion(DiscoverSuggestionV1 item)
        {
            IUiComponent poster = item.PosterUrl is { } url
                ? new Img().Class("app-search__poster").Attribute("data-no-cover", "poster").Attribute("src", CoverPaths.Sized(url, 120)).Attribute("alt", "").Attribute("loading", "lazy")
                : new NoCover(assets, NoCoverKind.Poster, "app-search__poster");
            // Year, genre and rating as on the cards; whatever is unknown is left out.
            var facts = new List<IUiComponent>();
            if (item.ReleaseYear is { } year) facts.Add(new Span(new ValueText(year.ToString(CultureInfo.InvariantCulture))).Class("app-search__fact"));
            if (item.Genre is { } genre) facts.Add(new Span(new ValueText(genre)).Class("app-search__fact"));
            if (item.Rating is { } rating) facts.Add(new Span(new Icon("star", assets, 11), new ValueText(rating.ToString("0.0", CultureInfo.CurrentCulture))).Class("app-search__fact"));
            if (item.MediaStateTypeId == MediaStateType.Available) facts.Add(new Span(new Text("discover.known")).Class("app-search__known"));
            return new A(poster, new Span(new Strong([.. Highlighted(item.Title)]), new Span([.. facts]).Class("app-search__facts")).Class("app-search__text"))
                .Class("app-search__hit").Attribute("href", "/title/" + item.WorkId.ToString(CultureInfo.InvariantCulture));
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
    }
}
