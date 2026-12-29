using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Profile.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Backend.Service.User.Profile.V1;

namespace Jularr.Web.Pages;

/// <summary>A film series: its name and every title of it the profile may see, as the library's cards, in the series' own order. Reached from the title page where it names the series.</summary>
// the account, the series, one page of its titles and the person's two languages
[Page(Start + "{id}", Base.Service.Permissions.Session), Budget(Calls = 5, Trips = 14)]
public sealed class SeriesPage(BaseSessionBridge bridge, ReadFranchiseV1 read, ReadFranchiseWorksV1 readWorks, ReadAuthenticationV1 authentication, ReadProfileV1 readProfile, TextCatalog catalog) : Page
{
    private const string Start = "/series/", ListId = "series-titles";
    private const int PageSize = 48, LastPage = 2000;

    private long _id;
    private int _number = 1, _size;
    private string _back = MyLibraryPage.Path;
    private string? _from, _name;
    private TextSet _texts = TextSet.Empty;
    private ReadProfileResultV1? _profile;
    private IReadOnlyList<LibraryItemV1> _works = [];

    public static string AddressOf(long id, string? from = null) =>
        Start + id.ToString(CultureInfo.InvariantCulture) + (from is null ? "" : "?from=" + Uri.EscapeDataString(from));

    public override async ValueTask Load(PageContext c)
    {
        if (!TitlePage.TryId(c.Route("id"), out _id)) { c.Fail(Error.NotFound("series_not_found", "No such series.")); return; }
        _from = RequestChecks.LocalOrNull(c.Query("from"));
        _back = _from ?? MyLibraryPage.Path;
        _number = Math.Clamp(c.QueryInt("p") ?? 1, 1, LastPage);
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        _size = await MediaSizes.OfAsync(c);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            _name = (await read.ExecuteAsync<FranchiseV1>(new FranchiseParametersV1(_id), c.Ct)).Name;
            var page = await readWorks.ExecuteAsync<PageResult<LibraryItemV1>>(new FranchiseWorksParametersV1(_id, _number, PageSize), c.Ct);
            _works = page.Items;
            _profile = await TitleShelf.ProfileAsync(authentication, readProfile, c.Ct);
        }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("series_not_found", "No such series.")); }
        // the module Franchises or Library is off, or the right is missing: the series is not there for this person
        catch (SecurityException) { c.Fail(Error.NotFound("series_not_found", "No such series.")); }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    public override void Define(PageBody page)
    {
        if (_name is not { } name) { page.Title("series.title"); return; }
        page.TitleOf(name).Back(_back);
        page.Place(LibraryKind.PlaceOf(MyLibraryPage.Path, null));
        if (_works.Count == 0) { page.Add(new EmptyState(Ic.Film, "series.none") { Compact = true }); return; }
        page.Add(FavoriteHearts.Script);
        var here = AddressOf(_id, _from);
        page.Add(new MediaRow([.. _works.Select(x => TitleShelf.Card(x, _texts, _profile, here))]) { Wrap = true, Size = _size, EagerFirst = 8, ListId = ListId });
        if (_works.Count == PageSize && _number < LastPage)
            page.Add(new Pager(here + (here.Contains('?') ? "&" : "?") + "p=" + (_number + 1).ToString(CultureInfo.InvariantCulture)) { Into = ListId });
    }
}
