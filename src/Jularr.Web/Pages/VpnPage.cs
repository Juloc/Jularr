using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Admin.Network.V1;
using Jularr.Backend.Service.Admin.Network.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// The VPN page (stage 2): the VPN profiles with the state of their tunnels (check, stop), and the sources that can go through the VPN with one switch each. A source on the VPN is reached only through a verified
/// tunnel; without one it waits and never goes direct. Sources that Jularr only reaches on the LAN (SABnzbd, qBittorrent, the media servers, the translation machines) have no switch and are not listed. Adding or editing a
/// profile stays on the old page. The data comes from the backend's services (no SQL here), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 4096)]
public sealed class VpnPage(BaseSessionBridge bridge, ReadVpnProfilesV1 readProfiles, ReadVpnSourcesV1 readSources, CheckVpnProfileV1 check, StopVpnProfileV1 stop) : Page
{
    public const string Path = "/vpn";
    public const string OldPage = "/Admin/Network";

    private IReadOnlyList<VpnProfileV1> _profiles = [];
    private IReadOnlyList<Source> _sources = [];

    /// <summary>One source with the key its switch posts to.</summary>
    internal sealed record Source(VpnSourceGroup Group, string Key, string Name, bool On);

    internal static string KeyOf(VpnSourceV1 source) => source.GroupId switch
    {
        VpnSourceGroup.Browser => "browser",
        VpnSourceGroup.Provider => "provider-" + source.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => "connection-" + source.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)
    };

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _profiles = [.. await readProfiles.ExecuteAsync<BaseDataList<VpnProfileV1>>(new ReadVpnProfilesParametersV1(), c.Ct)];
        _sources = [.. (await readSources.ExecuteAsync<BaseDataList<VpnSourceV1>>(new ReadVpnSourcesParametersV1(), c.Ct)).Select(source => new Source(source.GroupId, KeyOf(source), source.Name, source.UseVpn))];
    }

    // The profile's two buttons post here (PRG back to the page).
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var action = form.Get("do");
        if (action is not ("check" or "stop") || !long.TryParse(form.Get("id"), out var id) || id <= 0) return PageResult.Fail(Error.Invalid("invalid", "Unknown action."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        if (action == "check") await check.ExecuteAsync<VpnTunnelV1>(new VpnProfileParametersV1(id), default(NoData), c.Ct);
        else await stop.ExecuteAsync<UpdateResult>(new VpnProfileParametersV1(id), default(NoData), c.Ct);
        return PageResult.Redirect(Path, "vpn.hint.done");
    }

    public override void Define(PageBody page)
    {
        page.Title("vpn.title");
        page.Action(new LinkButton(OldPage, "vpn.edit_profiles", ButtonKind.Quiet));

        var profiles = _profiles.Select(profile => (IComponent)new Compose((ref Html h) => ProfileRow(ref h, profile))).ToArray();
        page.Add(new Card("vpn.profiles", profiles.Length == 0 ? new Notice(NoticeKind.Warn, new T("vpn.no_profile")) : new RowList(profiles)));

        foreach (var (group, titleKey, warnKey) in Groups)
            page.Add(new Card(titleKey, new Notice(NoticeKind.Warn, new T(warnKey)), SourceTable(_sources.Where(source => source.Group == group).ToArray())));
    }

    // The providers that have a display name in the texts; another provider shows its key.
    private static readonly HashSet<string> ProviderNames = ["tmdb", "tvdb", "openlibrary", "anilist", "syosetu", "musicbrainz", "igdb", "hardcover", "acoustid"];

    private static readonly (VpnSourceGroup Group, string Title, string Warn)[] Groups =
    [
        (VpnSourceGroup.UsenetServer, "vpn.group.usenet", "vpn.warn.usenet"),
        (VpnSourceGroup.Indexer, "vpn.group.indexers", "vpn.warn.indexers"),
        (VpnSourceGroup.DirectSource, "vpn.group.direct", "vpn.warn.direct"),
        (VpnSourceGroup.Provider, "vpn.group.providers", "vpn.warn.providers"),
        (VpnSourceGroup.Browser, "vpn.group.browser", "vpn.warn.browser"),
    ];

    // One switch per source: a small form of the table's switch column that posts to the switch page (PRG back here).
    private static IComponent SourceTable(IReadOnlyList<Source> rows) => new Table<Source>(rows,
        [new Column<Source>("vpn.col.source", static (ref Html h, Source source) => { if (source.Group == VpnSourceGroup.Browser) h.T("vpn.browser"); else if (source.Group == VpnSourceGroup.Provider && ProviderNames.Contains(source.Name)) h.T("vpn.provider." + source.Name); else h.Text(source.Name); })],
        "vpn.group.empty")
    {
        Active = TableActive<Source>.ByKey("vpn.switch", static source => source.On, static source => source.Key, VpnSwitchPage.Start, "", Path)
    };

    // "<phase> · <exit country> · <leases> in use": what the tunnel shows now, never an assumed state.
    private static void ProfileRow(ref Html h, VpnProfileV1 profile)
    {
        var tunnel = profile.Tunnel;
        // A stopped tunnel is not waiting for anything: the quiet badge, not the spinning chip.
        var (phaseKey, tone) = tunnel.Phase switch
        {
            VpnTunnelPhase.Connected => ("vpn.phase.connected", "ok"),
            VpnTunnelPhase.Connecting => ("vpn.phase.connecting", "wait"),
            VpnTunnelPhase.Failed => ("vpn.phase.failed", "fail"),
            _ => ("vpn.phase.stopped", "stopped"),
        };
        IComponent phase = tone == "stopped" ? Badge.No(phaseKey) : new StateChip(phaseKey, tone);
        var pieces = new List<string>();
        if (tunnel.ExitCountryCode is { Length: > 0 } country && tunnel.Phase == VpnTunnelPhase.Connected) pieces.Add(h.Plain("vpn.exit").Replace("{country}", country.ToUpperInvariant(), StringComparison.Ordinal));
        if (tunnel.Leases > 0) pieces.Add(h.Plain("vpn.leases").Replace("{count}", tunnel.Leases.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
        var id = profile.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var sub = new Compose((ref Html w) => w.Text(string.Join(" · ", pieces)));
        new ListRow(null, new Text(profile.Name), pieces.Count == 0 ? null : sub, phase,
            new Menu("vpn.actions", MenuItem.Post("vpn.check", Path, Ic.Refresh, false, [("do", "check"), ("id", id)]),
                MenuItem.Post("vpn.stop", Path, Ic.Pause, false, [("do", "stop"), ("id", id)]))).Write(ref h);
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

        return PageResult.Redirect(VpnPage.Path, "vpn.hint.done");
    }

    public override void Define(PageBody page) => page.Title("vpn.title");
}
