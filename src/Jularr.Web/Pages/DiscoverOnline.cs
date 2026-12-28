using Base.Core;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Discover.V1;
using Jularr.Backend.Service.User.Library.V1;
using Jularr.Backend.Service.User.Profile.V1;
using Microsoft.AspNetCore.Http;

namespace Jularr.Web.Pages;

/// <summary>
/// The last piece of a search on Discover: what the providers of the media find beyond the titles the page shows already. The page's pager asks for it, so the stored titles never wait for another machine; every provider is
/// asked at the same time and gets <see cref="Limit"/>. What was found is kept as any other title, so its card is the same. A line says when a provider did not answer, or that there is nothing more; when none answered the part
/// fails, and the pager offers to try again.
/// </summary>
[Budget(Calls = 40, Trips = 160, Kb = 200, Ms = 700)]
[Part(Route, Base.Service.Permissions.Session)]
public sealed class DiscoverOnline(BaseSessionBridge bridge, IHttpContextAccessor request, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, ReadDiscoverStoredV1 readStored, ReadLibraryV1 readLibrary, ReadDiscoverScopesV1 readScopes,
    SearchDiscoverV1 search, SearchDiscoverCatalogV1 searchCatalog, TextCatalog catalog) : Part
{
    public const string Route = "/discover-online";

    /// <summary>In the page's address: write the answers with the page (the pager's link without script).</summary>
    public const string Field = "net";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    private DiscoverQuery _query = null!;
    private IReadOnlyList<DiscoverStoredItemV1> _titles = [];
    private TextSet _texts = TextSet.Empty;
    private string? _first, _second;
    private bool _incomplete;

    public static Pager Next(DiscoverQuery query) => new(query.Query.Href + "&" + Field + "=1") { Part = query.PartHref(Route), Into = DiscoverEntries.Id };

    public override async ValueTask Load(PageContext c)
    {
        _query = DiscoverQuery.Read(c, LibraryKind.All.FirstOrDefault(k => k.Key == c.Query("kind")), MediaView.SizeOf(c));
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        if (!_query.AsksOnline) { c.Fail(Error.NotFound()); return; }

        // written into the page, c.Request is base's own copy of the request; the session is the one of the request that came in
        await using var scope = await bridge.EnterAsync(request.HttpContext ?? c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct);
            if (who.ProfileId is not { } id) { c.Fail(Error.Forbidden("no_account")); return; }
            var profile = await readProfile.ExecuteAsync<ReadProfileResultV1>(new ReadProfileParametersV1(id), c.Ct);
            (_first, _second) = (profile.FirstContentLanguage, profile.SecondContentLanguage);

            var shown = ReadShownAsync(c.Ct);
            var answers = await Task.WhenAll(await SearchesAsync(c.Ct));
            _incomplete = answers.Any(x => x is null);
            if (answers.Length > 0 && answers.All(x => x is null)) { c.Fail(new Error(ErrorKind.Unavailable, "search_unavailable", "No provider answered.")); return; }

            var have = await shown;
            // the best of each provider first
            var ids = answers.OfType<long[]>().SelectMany(list => list.Select((id, at) => (At: at, Id: id))).OrderBy(x => x.At).Select(x => x.Id).Where(id => !have.Contains(id)).Distinct()
                .Take(MediaListQuery.PageSize).ToArray();
            if (ids.Length == 0) return;
            var found = (await readStored.ExecuteAsync<Jularr.Backend.Data.PageResult<DiscoverStoredItemV1>>(_query.Only(ids), c.Ct)).Items;
            _titles = [.. _query.Fitting<DiscoverStoredItemV1>(_query.Sort.Length > 0 ? found : found.OrderBy(x => Array.IndexOf(ids, x.Id)))];
        }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
        catch (System.Security.SecurityException) { /* the Library module is off or the right is missing: nothing comes */ }
    }

    // what the first page of the search shows
    private async Task<HashSet<long>> ReadShownAsync(CancellationToken ct)
    {
        var own = readLibrary.ExecuteAsync<Jularr.Backend.Data.PageResult<LibraryItemV1>>(_query.Own(), ct);
        var stored = readStored.ExecuteAsync<Jularr.Backend.Data.PageResult<DiscoverStoredItemV1>>(_query.Grid(), ct);
        await Task.WhenAll(own, stored);
        return [.. (await own).Items.Select(x => x.Id), .. (await stored).Items.Select(x => x.Id)];
    }

    // one search per provider: films and series each, every other medium its own catalog
    private async Task<Task<long[]?>[]> SearchesAsync(CancellationToken ct)
    {
        var wanted = _query.ScopesOf(false);
        var scopes = (await readScopes.ExecuteAsync<BaseDataList<DiscoverScopeV1>>(new DiscoverParametersV1(), ct)).Where(x => wanted.Length == 0 || wanted.Contains(x.Slug));
        return [.. scopes.Select(x => AskAsync(async token => x.IsCatalog
            ? (await searchCatalog.ExecuteAsync<BaseDataList<DiscoverCatalogItemV1>>(new SearchDiscoverCatalogDataV1(x.MediaTypeId, _query.Search!, x.MediaSubtypeId), token)).Select(item => item.WorkId).ToArray()
            : (await search.ExecuteAsync<BaseDataList<DiscoverItemV1>>(new SearchDiscoverDataV1(_query.Search!, x.MediaTypeId, needsProvider: true), token)).Select(item => item.WorkId).ToArray(), ct))];
    }

    // null: the provider failed, has no key or answered too late
    private static async Task<long[]?> AskAsync(Func<CancellationToken, Task<long[]>> ask, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit);
        try { return await ask(limit.Token); }
        catch (ServiceUnavailableException) { return null; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
    }

    public override IComponent Define()
    {
        var entries = new List<IComponent>(DiscoverEntries.Of(_titles, _query, _texts, _first, _second));
        if (_incomplete) entries.Add(Line("explore.search.net_part"));
        else if (entries.Count == 0) entries.Add(Line("explore.search.net_none"));
        return new El(Tag.Ul, [.. entries]).Class(_query.Query.List ? "media-items" : "media-list");
    }

    private static El Line(string key) => new El(Tag.Li, new Muted(new T(key))).Class("search-line");
}
