using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Service.Admin.Acquisition.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// Sources, first page "Set up": every source that is set up, in three groups (indexers, subtitle providers, direct sources), each with its state (ready, not tested yet, failing, paused after errors, daily limit reached, off), its priority and, for an
/// indexer with limits, today's use. A row leads to the connection's editor on the old host until the editor moves. "Add" opens the catalogue as a picker (<see cref="SourcesAddPage"/>). The data comes from the backend's services as the mapped account.
/// </summary>
[Page(Path, DownloadsPage.Permission), Budget(Trips = 5)]
public sealed class SourcesPage(BaseSessionBridge bridge, ReadAcquisitionConnectionsV1 read) : Page
{
    public const string Path = SourceViews.SetUp;

    private IReadOnlyList<AcquisitionConnectionDetailsV1> _indexers = [], _subtitles = [], _direct = [];

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            // the backend returns at most one page; a hundred rows per role are far more than a home setup has
            var search = (await read.ExecuteAsync<PageResult<AcquisitionConnectionDetailsV1>>(new ReadAcquisitionConnectionsParametersV1(1, 100, AcquisitionConnectionRole.Search), c.Ct)).Items;
            _indexers = [.. search.Where(x => !Direct(x.AcquisitionConnectionTypeId))];
            _direct = [.. search.Where(x => Direct(x.AcquisitionConnectionTypeId))];
            _subtitles = [.. (await read.ExecuteAsync<PageResult<AcquisitionConnectionDetailsV1>>(new ReadAcquisitionConnectionsParametersV1(1, 100, AcquisitionConnectionRole.Subtitles), c.Ct)).Items];
        }
        catch (SecurityException) { /* the Acquisition module or the right is off: the empty state says so */ }
    }

    private static bool Direct(AcquisitionConnectionType type) => type is AcquisitionConnectionType.Gutenberg or AcquisitionConnectionType.Opds or AcquisitionConnectionType.AnnasArchive or AcquisitionConnectionType.Narou;

    private static bool HasLimits(AcquisitionConnectionType type) => type is AcquisitionConnectionType.Newznab or AcquisitionConnectionType.Nyaa;

    public override void Define(PageBody page)
    {
        page.Title("sources.title");
        page.Action(new LinkButton(SourcesAddPage.Path, "sources.add", ButtonKind.Primary) { IconName = Ic.Plus, Dialog = true });
        page.Add(SourceViews.Tabs(Path));
        if (_indexers.Count + _subtitles.Count + _direct.Count == 0)
        {
            page.Add(new EmptyState(Ic.Globe, "sources.empty", "sources.empty_text", SourcesAddPage.Path, "sources.add") { Dialog = true });
            return;
        }

        Group(page, "sources.group.indexers", _indexers, false);
        Group(page, "sources.group.subtitles", _subtitles, true);
        Group(page, "sources.group.direct", _direct, false);
    }

    private static void Group(PageBody page, string titleKey, IReadOnlyList<AcquisitionConnectionDetailsV1> items, bool subtitles)
    {
        if (items.Count == 0) return;
        page.Add(new Card(titleKey, new RowList(items.Select(item => (IComponent)Row(item, subtitles)).ToArray())) { Flush = true });
    }

    // the editor is still on the old host: the address its list uses for one connection
    private static string EditAddress(AcquisitionConnectionDetailsV1 item, bool subtitles) =>
        (subtitles ? "/Admin/Acquisition/Subtitles" : "/Admin/Acquisition") + "?PageNumber=1&AcquisitionConnectionId=" + item.Id.ToString(CultureInfo.InvariantCulture) + "&edit=true";

    private static ListRow Row(AcquisitionConnectionDetailsV1 item, bool subtitles)
    {
        var line = new Compose((ref Html h) =>
        {
            h.T("sources.kind." + item.AcquisitionConnectionTypeId.ToString().ToLowerInvariant());
            if (Uri.TryCreate(item.BaseUrl, UriKind.Absolute, out var uri)) h.Text(" · " + uri.Host);
            h.Text(" · ");
            h.T("sources.priority", ("n", item.Priority.ToString(CultureInfo.InvariantCulture)));
            if (HasLimits(item.AcquisitionConnectionTypeId))
            {
                h.Text(" · ");
                h.T("sources.today", ("queries", Count(item.QueryCount, item.QueryLimit)), ("grabs", Count(item.GrabCount, item.GrabLimit)));
            }
        });
        var (key, state) = State(item);
        return new ListRow(new Lead(subtitles ? Ic.Globe : Ic.Search, item.IsEnabled ? "accent" : null), new Text(item.Name), line, new StateChip(key, state)) { Href = EditAddress(item, subtitles) };
    }

    private static string Count(int count, int? limit) => limit is { } l ? count.ToString(CultureInfo.InvariantCulture) + "/" + l.ToString(CultureInfo.InvariantCulture) : count.ToString(CultureInfo.InvariantCulture);

    private static bool LimitReached(AcquisitionConnectionDetailsV1 item) =>
        HasLimits(item.AcquisitionConnectionTypeId) && (item.QueryLimit is > 0 and var q && item.QueryCount >= q || item.GrabLimit is > 0 and var g && item.GrabCount >= g);

    // the old list's states, and the daily limit the old page showed as a full bar
    private static (string Key, string State) State(AcquisitionConnectionDetailsV1 item) =>
        !item.IsEnabled ? ("sources.state.off", "paused")
        : item is { IsBackedOff: true, RetryAt: not null } ? ("sources.state.backoff", "fail")
        : item.ErrorKey is not null ? ("sources.state.error", "fail")
        : LimitReached(item) ? ("sources.state.limit", "paused")
        : item.CheckedAt is null ? ("sources.state.unchecked", "wait")
        : ("sources.state.ready", "ok");
}

/// <summary>
/// The catalogue as a picker, a dialog page (<c>/admin/sources/add</c>): the sources Jularr supports in their groups, each with "Set up" (the editor on the old host, with the entry's kind and address filled in) or the mark that it is set up; the Prowlarr
/// import is the first entry. The primary button sets up every ready source that needs nothing from the person (<see cref="SetUpSourcesV1"/>, as the old page's "set up all"), back to <see cref="SourcesPage"/> with a hint that says whether anything was added.
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 1024), Budget(Trips = 4)]
public sealed class SourcesAddPage(BaseSessionBridge bridge, ReadSourceCatalogV1 read, SetUpSourcesV1 setUp) : Page
{
    public const string Path = SourcesPage.Path + "/add";
    private const string FormId = "sources-add";

    private IReadOnlyList<SourceCatalogItemV1> _catalog = [];

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _catalog = [.. await read.ExecuteAsync<BaseDataList<SourceCatalogItemV1>>(new SourceCatalogParametersV1(), c.Ct)]; }
        catch (SecurityException) { c.Fail(Error.Forbidden()); }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        SourceSetupResultV1 result;
        try { result = await setUp.ExecuteAsync<SourceSetupResultV1>(new SourceCatalogParametersV1(), default(NoData), c.Ct); }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden()); }
        return PageResult.Redirect(SourcesPage.Path, result.Added.Length > 0 ? "sources.hint.added" : "sources.hint.nothing");
    }

    // what the old page offered: only sources Jularr supports can be added (Nyaa, planned in the catalogue, has had its add button on the indexers page)
    private static bool Addable(SourceCatalogItemV1 item) =>
        item.SourceAvailabilityId is SourceAvailability.Ready or SourceAvailability.Account || item.AcquisitionConnectionTypeId == AcquisitionConnectionType.Nyaa;

    private static string EditorAddress(SourceCatalogItemV1 item, AcquisitionConnectionType type) =>
        (item.SourceGroupId == SourceGroup.Subtitles ? "/Admin/Acquisition/Subtitles" : "/Admin/Acquisition") + "?Type=" + type + "&name=" + Uri.EscapeDataString(item.Name)
        + (item.DefaultBaseUrl is { } url ? "&url=" + Uri.EscapeDataString(url) : "");

    public override void Define(PageBody page)
    {
        var groups = new List<IComponent>
        {
            new RowGroup("sources.group.import", new ListRow(new Lead(Ic.Down, null), new T("sources.import_prowlarr"), new T("sources.import_prowlarr_text"),
                new LinkButton("/Admin/Acquisition/Takeover", "sources.set_up", ButtonKind.Quiet) { Mini = true }))
        };
        foreach (var group in _catalog.Where(Addable).GroupBy(x => x.SourceGroupId).OrderBy(x => x.Key))
            groups.Add(new RowGroup("sources.group." + group.Key.ToString().ToLowerInvariant(), group.Select(item => (IComponent)Row(item)).ToArray()));

        page.Title("sources.add").AddDialog(new DialogCard("sources.add_title", SourcesPage.Path,
            [new Muted("sources.add_text"), new RowList(groups) { Variant = ListVariant.Group }, new Form(Path, []) { Id = FormId, Layout = "" }], [],
            [new LinkButton(SourcesPage.Path, "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button("sources.set_up_all", ButtonKind.Primary) { FormId = FormId, IconName = Ic.Plus }], 'l'));
    }

    private static ListRow Row(SourceCatalogItemV1 item)
    {
        var line = new Compose((ref Html h) =>
        {
            for (var i = 0; i < item.Capabilities.Length; i++)
            {
                if (i > 0) h.Text(", ");
                h.T("sources.capability." + item.Capabilities[i].ToLowerInvariant());
            }
        });
        IComponent end = item.IsConfigured ? new StateChip("sources.configured", "ok")
            : item.AcquisitionConnectionTypeId is { } type ? new LinkButton(EditorAddress(item, type), "sources.set_up", ButtonKind.Quiet) { Mini = true }
            : new Muted("sources.with_all") { Inline = true };
        return new ListRow(new Lead(Ic.Globe, item.IsConfigured ? "accent" : null), new Text(item.Name), line, end);
    }
}
