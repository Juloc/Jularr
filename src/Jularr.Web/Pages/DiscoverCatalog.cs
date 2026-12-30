using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Discover.V1;
using Jularr.Backend.Service.User.Profile.V1;
using Microsoft.AspNetCore.Http;

namespace Jularr.Web.Pages;

/// <summary>
/// The filters of one medium that only its provider can answer (country, status, season, format, source, tags, a game's platform): the address fields <see cref="Names"/>, read against what the
/// medium's scope offers; anything it does not offer is left out, also out of every address the page writes.
/// </summary>
public sealed record CatalogChoice(DiscoverFilterOptionsV1 Offered, bool IsGame)
{
    public static readonly string[] Names = ["country", "status", "season", "format", "source", "tag", "platform"];

    private const int MostValues = 30;

    public string? Country { get; init; }
    public int? Season { get; init; }
    public ReleaseStatus[] Status { get; init; } = [];
    public CatalogFormat[] Format { get; init; } = [];
    public CatalogSource[] Source { get; init; } = [];
    public int[] Tags { get; init; } = [];
    public int[] Platforms { get; init; } = [];

    private bool Offers(DiscoverFilter filter) => Offered.Filters.Contains(filter);

    // a game's sites are its platforms; a film's or an anime's are streaming services, which are not offered here
    public bool HasPlatforms => IsGame && Offers(DiscoverFilter.Site) && Offered.Sites.Count > 0;

    public static CatalogChoice Read(IReadOnlyList<(string Name, string Value)> fields, DiscoverFilterOptionsV1 offered, bool isGame)
    {
        var choice = new CatalogChoice(offered, isGame);
        IEnumerable<string> All(string name) => fields.Where(x => x.Name == name).Select(x => x.Value).Distinct(StringComparer.Ordinal).Take(MostValues);
        T[] Words<T>(DiscoverFilter filter, string name, IEnumerable<T> offeredValues) where T : struct, Enum =>
            !choice.Offers(filter) ? [] : [.. offeredValues.Where(value => All(name).Contains(value.ToString(), StringComparer.Ordinal))];
        int[] Numbers(bool wanted, string name, IEnumerable<int>? known) => !wanted ? [] : [.. All(name)
            .Select(value => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0).Where(number => number > 0 && (known is null || known.Contains(number)))];
        var season = Numbers(choice.Offers(DiscoverFilter.Season), "season", [1, 2, 3, 4]);
        return choice with
        {
            Country = choice.Offers(DiscoverFilter.Country) ? offered.CountryCodes.FirstOrDefault(code => All("country").FirstOrDefault() == code) : null,
            Season = season.Length > 0 ? season[0] : null,
            Status = Words(DiscoverFilter.Status, "status", offered.ReleaseStatusIds),
            Format = Words(DiscoverFilter.Format, "format", offered.CatalogFormatIds),
            Source = Words(DiscoverFilter.Source, "source", offered.CatalogSourceIds),
            // a tag's id is checked by its name's list, which a provider that does not answer leaves empty
            Tags = Numbers(choice.Offers(DiscoverFilter.Tag), "tag", null),
            Platforms = Numbers(choice.HasPlatforms, "platform", offered.Sites.Select(x => x.Id)),
        };
    }

    public IEnumerable<(string Name, string Value)> Pairs()
    {
        if (Country is { } country) yield return ("country", country);
        foreach (var v in Status) yield return ("status", v.ToString());
        if (Season is { } season) yield return ("season", season.ToString(CultureInfo.InvariantCulture));
        foreach (var v in Format) yield return ("format", v.ToString());
        foreach (var v in Source) yield return ("source", v.ToString());
        foreach (var v in Tags) yield return ("tag", v.ToString(CultureInfo.InvariantCulture));
        foreach (var v in Platforms) yield return ("platform", v.ToString(CultureInfo.InvariantCulture));
    }

    public int Count => Pairs().Count();

    /// <summary>The controls of the filter sheet; a long list is a dropdown with a search.</summary>
    public FilterSection[] Sections()
    {
        var state = FormState.Empty;
        var sections = new List<FilterSection>();
        void Add(string id, string label, IComponent control) => sections.Add(new(id, label, control));
        FormSelect Many(string name, string label, Choice[] choices, string[] chosen) => new(name, label, state, choices) { Multiple = true, Dropdown = true, Chosen = chosen, HideLabel = true };     // the section's heading names it
        if (Offers(DiscoverFilter.Country) && Offered.CountryCodes.Length > 0)
            Add("country", "dfilter.country", new FormSelect("country", "dfilter.country", state, [new("", "mediafilter.all"), .. Offered.CountryCodes.Select(x => new Choice(x, "dfilter.country." + x.ToLowerInvariant()))])
            { Dropdown = true, HideLabel = true, Chosen = [Country ?? ""] });
        if (Offers(DiscoverFilter.Format) && Offered.CatalogFormatIds.Length > 0)
            Add("format", "dfilter.format", Many("format", "dfilter.format", [.. Offered.CatalogFormatIds.Select(x => new Choice(x.ToString(), Key("format", x.ToString())))], [.. Format.Select(x => x.ToString())]));
        if (Offers(DiscoverFilter.Status) && Offered.ReleaseStatusIds.Length > 0)
            Add("status", "dfilter.status", Many("status", "dfilter.status", [.. Offered.ReleaseStatusIds.Select(x => new Choice(x.ToString(), Key("status", x.ToString())))], [.. Status.Select(x => x.ToString())]));
        if (Offers(DiscoverFilter.Season))
            Add("season", "dfilter.season", new FormSegmented("season", "dfilter.season", state,
                [new("", "mediafilter.all"), .. Enumerable.Range(1, 4).Select(x => new Choice(x.ToString(CultureInfo.InvariantCulture), "dfilter.season." + x.ToString(CultureInfo.InvariantCulture)))],
                Season?.ToString(CultureInfo.InvariantCulture) ?? ""));
        if (Offers(DiscoverFilter.Source) && Offered.CatalogSourceIds.Length > 0)
            Add("source", "dfilter.source", Many("source", "dfilter.source", [.. Offered.CatalogSourceIds.Select(x => new Choice(x.ToString(), Key("source", x.ToString())))], [.. Source.Select(x => x.ToString())]));
        // adult tags stay out, as adult titles do
        var tags = Offered.Tags.Where(x => !x.IsAdult || Tags.Contains(x.Id)).ToArray();
        if (Offers(DiscoverFilter.Tag) && tags.Length > 0)
            Add("tags", "dfilter.tags", Many("tag", "dfilter.tags", [.. tags.Select(x => new Choice(x.Id.ToString(CultureInfo.InvariantCulture), "", Text: x.Name))], [.. Tags.Select(x => x.ToString(CultureInfo.InvariantCulture))]));
        if (HasPlatforms)
            Add("platform", "dfilter.platform", Many("platform", "dfilter.platform", [.. Offered.Sites.Select(x => new Choice(x.Id.ToString(CultureInfo.InvariantCulture), "", Text: x.Name))],
                [.. Platforms.Select(x => x.ToString(CultureInfo.InvariantCulture))]));
        return [.. sections];
    }

    private static string Key(string field, string value) => "dfilter." + field + "." + value.ToLowerInvariant();

    /// <summary>One chip per chosen value, each leading to the address without it.</summary>
    public IEnumerable<Chip> Chips(TextSet texts, Func<(string Name, string Value), string> without) => Pairs().Select(pair =>
    {
        var words = pair.Name switch
        {
            "tag" => Offered.Tags.FirstOrDefault(x => x.Id.ToString(CultureInfo.InvariantCulture) == pair.Value)?.Name ?? MediaCards.Fill(texts, "dfilter.tag-unknown", pair.Value),
            "platform" => Offered.Sites.FirstOrDefault(x => x.Id.ToString(CultureInfo.InvariantCulture) == pair.Value)?.Name ?? pair.Value,
            _ => MediaCards.Plain(texts, Key(pair.Name, pair.Value)),
        };
        return new Chip(without(pair), null, On: true, Text: words, IconName: Ic.X);
    });
}

/// <summary>
/// The titles of Discover narrowed by a filter only the provider knows (<see cref="CatalogChoice"/>): the page stands at once and its pager asks this part, which asks the provider, page by page. A provider that does not
/// answer fails the part, and the pager says so and offers to try again.
/// </summary>
[Budget(Calls = 8, Trips = 60, Kb = 200, Ms = 700)]
[Part(Route, Base.Service.Permissions.Session)]
public sealed class DiscoverFound(BaseSessionBridge bridge, IHttpContextAccessor request, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadDiscoverStoredV1 readStored,
    ReadDiscoverFilterOptionsV1 readOptions, ReadDiscoverFilteredV1 filtered, TextCatalog catalog) : Part
{
    public const string Route = "/discover-found";

    private const int LastPage = 500;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    private DiscoverQuery _query = null!;
    private IReadOnlyList<DiscoverStoredItemV1> _titles = [];
    private TextSet _texts = TextSet.Empty;
    private string? _first, _second;
    private bool _more;

    /// <summary>The pager to page <paramref name="number"/>: with script this part, without it the page itself, which writes the part with it (<see cref="DiscoverOnline.Field"/>).</summary>
    public static Pager Next(DiscoverQuery query, int number)
    {
        var at = query with { Query = query.Query with { Number = number } };
        var page = at.Query.Here;
        return new(page + (page.Contains('?') ? "&" : "?") + DiscoverOnline.Field + "=1") { Part = PartHref(at), Into = DiscoverEntries.Id };
    }

    /// <summary>This part for the page the query is on.</summary>
    public static string PartHref(DiscoverQuery query)
    {
        var here = query.Query.Here;
        var fields = here.Contains('?') ? here[(here.IndexOf('?') + 1)..] : "";
        return Route + "?kind=" + query.Query.Kind!.Key + (fields.Length > 0 ? "&" + fields : "");
    }

    public override async ValueTask Load(PageContext c)
    {
        var kind = LibraryKind.All.FirstOrDefault(k => k.Key == c.Query("kind"));
        _query = DiscoverQuery.Read(c, kind, MediaView.SizeOf(c));
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        if (kind is null) { c.Fail(Error.NotFound()); return; }

        await using var scope = await bridge.EnterAsync(request.HttpContext ?? c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(c.Ct);
        limit.CancelAfter(Limit);
        try
        {
            var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct);
            if (who.ProfileId is not { } id) { c.Fail(Error.Forbidden("no_account")); return; }
            var options = await readOptions.ExecuteAsync<DiscoverFilterOptionsV1>(new ReadDiscoverFilterOptionsDataV1(_query.ScopesOf(false)[0], includesNames: false), c.Ct);
            _query = _query.Narrow(options);
            if (!_query.Narrowed) { c.Fail(Error.NotFound()); return; }
            var profile = await readProfile.ExecuteAsync<ReadProfileResultV1>(new ReadProfileParametersV1(id), c.Ct);
            (_first, _second) = (profile.FirstContentLanguage, profile.SecondContentLanguage);

            var page = await filtered.ExecuteAsync<DiscoverFilteredV1>(_query.Filtered(), limit.Token);
            var ids = page.Items.Select(x => x.WorkId).Concat(page.CatalogItems.Select(x => x.WorkId)).Distinct().Take(MediaListQuery.PageSize).ToArray();
            _more = ids.Length > 0 && _query.Query.Number < LastPage;
            if (ids.Length == 0) return;
            var found = (await readStored.ExecuteAsync<Jularr.Backend.Data.PageResult<DiscoverStoredItemV1>>(new ReadDiscoverStoredDataV1(includeDetails: true, workIds: ids), c.Ct)).Items;
            _titles = [.. found.OrderBy(x => Array.IndexOf(ids, x.Id))];
        }
        catch (ServiceUnavailableException) { c.Fail(new Error(ErrorKind.Unavailable, "search_unavailable", "The provider did not answer.")); }
        catch (OperationCanceledException) when (!c.Ct.IsCancellationRequested) { c.Fail(new Error(ErrorKind.Unavailable, "search_unavailable", "The provider did not answer in time.")); }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
        catch (System.Security.SecurityException) { /* the Library module is off or the right is missing: nothing comes */ }
        catch (KeyNotFoundException) { /* the medium is not offered to this person: nothing comes */ }
    }

    public override IComponent Define()
    {
        var entries = new List<IComponent>(DiscoverEntries.Of(_titles, _query, _texts, _first, _second));
        if (_more) entries.Add(new El(Tag.Li, Next(_query, _query.Query.Number + 1)));
        else if (entries.Count == 0 && _query.Query.Number == 1) entries.Add(new El(Tag.Li, new Muted("dfilter.found-none")));
        return new El(Tag.Ul, [.. entries]).Class(_query.Query.List ? "media-items" : "media-list");
    }
}
