using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Admin.Instance.V1;
using Jularr.Backend.Data.Admin.Network.V1;
using Jularr.Backend.Service.Admin.Instance.V1;
using Jularr.Backend.Service.Admin.Network.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// The VPN tab: the VPN profiles as a dense table (state, exit country, since when, data, the icons to check and stop a tunnel) and the sources that can go through the VPN as ONE explorer table with one switch each and a group filter in its bar.
/// A source on the VPN is reached only through a verified tunnel; without one it waits and never goes direct (one line above the table says so). Sources that Jularr only reaches on the LAN (SABnzbd, qBittorrent, the media servers, the translation
/// machines) have no switch and are not listed. With the VPN module off the page says so and links to the modules page instead of reading the VPN services (they refuse then).
/// Adding or editing a profile stays on the old page (the "⋮"). The data comes from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 4096)]
public sealed class VpnPage(BaseSessionBridge bridge, ReadInstanceModulesV1 readModules, ReadVpnProfilesV1 readProfiles, ReadVpnSourcesV1 readSources, CheckVpnProfileV1 check, StopVpnProfileV1 stop) : Page
{
    public const string Path = DownloadViews.Vpn;
    public const string OldPage = "/Admin/Network";
    public const string ModulesPage = "/Admin/Instance/Modules";

    private IReadOnlyList<VpnProfileV1> _profiles = [];
    private IReadOnlyList<Source> _sources = [];
    private VpnSourceGroup? _group;
    private string _q = "";
    private bool _moduleOff;

    /// <summary>One source with the key its switch posts to.</summary>
    internal sealed record Source(VpnSourceGroup Group, string Key, string Name, bool On);

    internal static string KeyOf(VpnSourceV1 source) => source.GroupId switch
    {
        VpnSourceGroup.Browser => "browser",
        VpnSourceGroup.Provider => "provider-" + source.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => "connection-" + source.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)
    };

    // The groups: the word of the address, the word of the column "Art".
    private static readonly (VpnSourceGroup Group, string Slug, string Title)[] Groups =
    [
        (VpnSourceGroup.UsenetServer, "usenet", "vpn.group.usenet"),
        (VpnSourceGroup.Indexer, "indexers", "vpn.group.indexers"),
        (VpnSourceGroup.DirectSource, "direct", "vpn.group.direct"),
        (VpnSourceGroup.Provider, "providers", "vpn.group.providers"),
        (VpnSourceGroup.Browser, "browser", "vpn.group.browser"),
    ];

    private static string TitleOf(VpnSourceGroup group) => Groups.First(x => x.Group == group).Title;

    // The providers that have a display name in the texts; another provider shows its key.
    private static readonly HashSet<string> ProviderNames = ["tmdb", "tvdb", "openlibrary", "anilist", "syosetu", "musicbrainz", "igdb", "hardcover", "acoustid"];

    private static string DisplayName(ref Html h, Source source) =>
        source.Group == VpnSourceGroup.Browser ? h.Plain("vpn.browser") : source.Group == VpnSourceGroup.Provider && ProviderNames.Contains(source.Name) ? h.Plain("vpn.provider." + source.Name) : source.Name;

    private static string Address(VpnSourceGroup? group, string q)
    {
        var parts = new List<string>(2);
        if (group is { } g) parts.Add("group=" + Groups.First(x => x.Group == g).Slug);
        if (q.Length > 0) parts.Add("q=" + Uri.EscapeDataString(q));
        return parts.Count == 0 ? Path : Path + "?" + string.Join('&', parts);
    }

    public override async ValueTask Load(PageContext c)
    {
        _q = (c.Query("q") ?? "").Trim();
        if (_q.Length > 100) _q = _q[..100];
        _group = null;
        foreach (var (group, slug, _) in Groups) if (slug == c.Query("group")) _group = group;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _moduleOff = !await VpnModuleOnAsync(c.Ct);
        if (_moduleOff) return;
        _profiles = [.. await readProfiles.ExecuteAsync<BaseDataList<VpnProfileV1>>(new ReadVpnProfilesParametersV1(), c.Ct)];
        _sources = [.. (await readSources.ExecuteAsync<BaseDataList<VpnSourceV1>>(new ReadVpnSourcesParametersV1(), c.Ct)).Select(source => new Source(source.GroupId, KeyOf(source), source.Name, source.UseVpn))];
    }

    // The profile's two icons post here (PRG back to the page).
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var action = form.Get("do");
        var idText = form.Get("id") is { Length: > 0 } fromForm ? fromForm : c.Query("id");
        if (action is not ("check" or "stop") || !long.TryParse(idText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.Invalid("invalid", "Unknown action."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        if (!await VpnModuleOnAsync(c.Ct)) return PageResult.Redirect(Path);
        if (action == "check") await check.ExecuteAsync<VpnTunnelV1>(new VpnProfileParametersV1(id), default(NoData), c.Ct);
        else await stop.ExecuteAsync<UpdateResult>(new VpnProfileParametersV1(id), default(NoData), c.Ct);
        return PageResult.Redirect(Path, "vpn.hint.done");
    }

    /// <summary>Whether the instance has the VPN module on; the VPN services refuse every call while it is off.</summary>
    private async Task<bool> VpnModuleOnAsync(CancellationToken ct) =>
        (await readModules.ExecuteAsync<BaseDataList<InstanceModuleDetailsV1>>(new ReadInstanceModulesParametersV1(), ct)).Any(m => m.Key == "Vpn" && m.IsEnabled);

    public override void Define(PageBody page)
    {
        page.Title("downloads.title");
        page.Add(DownloadViews.Tabs(Path));
        if (_moduleOff) { page.Add(new EmptyState(Ic.Shield, "vpn.module_off", "vpn.module_off_text", ModulesPage, "vpn.module_off_link", Ic.Shield)); return; }

        // ONE main action (check the first tunnel) when there is a profile; adding and editing profiles lead to the old page from the "⋮" (UI-30)
        if (_profiles.Count > 0)
        {
            page.Add(new Form(Path, new HiddenField("do", "check"), new HiddenField("id", DownloadViews.Number(_profiles[0].Id))) { Id = "vpn-check", Layout = "" });
            page.Add(new ActionBar(null, null, new Button("vpn.check_tunnel", ButtonKind.Primary) { FormId = "vpn-check", IconName = Ic.Refresh }, new LinkButton(OldPage, "vpn.edit_profiles", ButtonKind.Quiet)));
        }
        else page.Add(new ActionBar(null, null, new LinkButton(OldPage, "vpn.edit_profiles", ButtonKind.Quiet)));

        if (_profiles.Count == 0) page.Add(new Muted("vpn.no_profile"));
        else page.Add(ProfileTable(_profiles));

        page.Add(new Muted("vpn.rule"));
        page.Add(SourceTable());
    }

    private static IComponent ProfileTable(IReadOnlyList<VpnProfileV1> profiles)
    {
        Column<VpnProfileV1>[] columns =
        [
            new("vpn.col.name", static (ref Html h, VpnProfileV1 p) => h.Text(p.Name)),
            new("vpn.col.state", static (ref Html h, VpnProfileV1 p) => PhaseTag(ref h, p.Tunnel.Phase)) { State = true },
            new("vpn.col.exit", static (ref Html h, VpnProfileV1 p) => h.Text(p.Tunnel is { Phase: VpnTunnelPhase.Connected, ExitCountryCode: { Length: > 0 } country } ? country.ToUpperInvariant() : "–")) { Width = ColumnWidth.Narrow, From = ColumnFrom.M },
            new("vpn.col.since", static (ref Html h, VpnProfileV1 p) =>
            {
                if (p.Tunnel is { Phase: VpnTunnelPhase.Connected, StartedAt: { } at }) h.Ago(new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc))); else h.Text("–");
            }) { Width = ColumnWidth.Medium, From = ColumnFrom.M },
            new("vpn.col.data", static (ref Html h, VpnProfileV1 p) =>
            {
                if (p.Tunnel.Phase != VpnTunnelPhase.Connected) { h.Text("–"); return; }
                h.Text("↓ " + Fmt.Bytes(ref h, p.Tunnel.ReceivedBytes) + " · ↑ " + Fmt.Bytes(ref h, p.Tunnel.SentBytes));
            }) { Width = ColumnWidth.Medium, End = true, From = ColumnFrom.L },
        ];
        return new Table<VpnProfileV1>(profiles, columns, "vpn.no_profile")
        {
            Explorer = true, Key = "vpn-profiles", ShowActionsOnPhone = true,
            Actions = static (ref Html h, VpnProfileV1 p) =>
            {
                var id = DownloadViews.Number(p.Id);
                RowAction.Post(ref h, Path + "?id=", id, "", "vpn.check", Ic.Refresh, RowKind.Quiet, "do", "check", Path);
                if (p.Tunnel.Phase == VpnTunnelPhase.Stopped) RowAction.Gap(ref h);
                else RowAction.Post(ref h, Path + "?id=", id, "", "vpn.stop", Ic.Pause, RowKind.Quiet, "do", "stop", Path);
            },
        };
    }

    // Icon and word, the same width everywhere (UI-08): what the tunnel shows now, never an assumed state.
    private static void PhaseTag(ref Html h, VpnTunnelPhase phase)
    {
        switch (phase)
        {
            case VpnTunnelPhase.Connected: StateTag.Write(ref h, "ok", "vpn.phase.connected"); break;
            case VpnTunnelPhase.Connecting: StateTag.Write(ref h, "waiting", "vpn.phase.connecting"); break;
            case VpnTunnelPhase.Failed: StateTag.Write(ref h, "blocked", "vpn.phase.failed", null, Ic.X); break;
            default: StateTag.Write(ref h, "hidden", "vpn.phase.stopped", null, Ic.Pause); break;
        }
    }

    // One table of every source with one switch each (a small form of the table's switch column that posts to the switch page, PRG back here with the filter kept).
    private IComponent SourceTable()
    {
        var rows = _sources.Where(source => _group is null || source.Group == _group).ToList();
        if (_q.Length > 0) rows = [.. rows.Where(source => source.Name.Contains(_q, StringComparison.OrdinalIgnoreCase))];
        var here = Address(_group, _q);
        var keep = new List<(string, string)>();
        if (_group is { } kept) keep.Add(("group", Groups.First(x => x.Group == kept).Slug));

        var items = new List<MenuItem> { MenuItem.Heading("vpn.filter.group"), MenuItem.Link("downloads.all", Address(null, _q), current: _group is null) };
        foreach (var (group, slug, title) in Groups) items.Add(MenuItem.Link(title, Address(group, _q), current: _group == group));
        var chips = _group is { } on ? new[] { new ToolbarChip("", Address(null, _q), TitleOf(on)) } : [];
        var bar = new Toolbar("vpn.bar", Path) { SearchPlaceholderKey = "vpn.search", SearchValue = _q, Keep = keep, Chips = chips, Menu = new Menu("vpn.filter.group", [.. items]) { IconName = Ic.Grid } };

        Column<Source>[] columns =
        [
            new("vpn.col.source", static (ref Html h, Source source) => h.Text(DisplayName(ref h, source))),
            new("vpn.col.kind", static (ref Html h, Source source) => h.T(TitleOf(source.Group))) { Width = ColumnWidth.Medium },
        ];
        return new Table<Source>(rows, columns, "vpn.sources_empty")
        {
            Explorer = true, Key = "vpn-sources", Head = bar, KeepHeadWhenEmpty = true,
            Empty = new EmptyState(Ic.Globe, "vpn.sources_empty", "vpn.sources_empty_text"),
            Active = TableActive<Source>.ByKey("vpn.switch", static source => source.On, static source => source.Key, VpnSwitchPage.Start, "", here),
        };
    }
}

/// <summary>The post door of the switches of <see cref="VpnPage"/>: the key says which source (<c>connection-12</c>, <c>provider-3</c>, <c>browser</c>), <c>active</c> says on or off. The backend refuses a LAN-only source and clears the route caches in the same request.</summary>
[Page(Start + "{key}", DownloadsPage.Permission, MaxBody = 4096)]
public sealed class VpnSwitchPage(BaseSessionBridge bridge, SetConnectionVpnV1 setConnection, SetProviderVpnV1 setProvider, SetBrowserVpnV1 setBrowser) : Page
{
    public const string Start = "/vpn/switch/";

    public override ValueTask Load(PageContext c)
    {
        c.Fail(Error.NotFound("not_found", "This address takes a form only."));
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var key = c.Route("key") ?? "";
        // Exactly "0" or "1": anything else is no switch.
        if (form.Get("active") is not ("0" or "1")) return PageResult.Fail(Error.Invalid("invalid", "The switch must be on or off."));
        var data = new SetSourceVpnDataV1(form.Get("active") == "1");
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            if (key == "browser") await setBrowser.ExecuteAsync<UpdateResult>(new SetBrowserVpnParametersV1(), data, c.Ct);
            else if (key.StartsWith("connection-", StringComparison.Ordinal) && long.TryParse(key["connection-".Length..], out var connection) && connection > 0)
                await setConnection.ExecuteAsync<UpdateResult>(new SetConnectionVpnParametersV1(connection), data, c.Ct);
            else if (key.StartsWith("provider-", StringComparison.Ordinal) && long.TryParse(key["provider-".Length..], out var provider) && provider > 0)
                await setProvider.ExecuteAsync<UpdateResult>(new SetProviderVpnParametersV1(provider), data, c.Ct);
            else return PageResult.Fail(Error.NotFound("not_found", "No such source."));
        }
        catch (DataValidationException exception)
        {
            // A source that has no switch (LAN-only, or nothing routes it): nothing changed.
            return PageResult.Fail(Error.Invalid(exception.Code, "This source cannot go through the VPN."));
        }

        return PageResult.Redirect(DownloadViews.Back(form.Get("next"), VpnPage.Path), "vpn.hint.done");
    }

    public override void Define(PageBody page) => page.Title("vpn.title");
}
