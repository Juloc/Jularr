using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Admin.Storage.V1;
using Jularr.Backend.Data.Enums.Storage;
using Jularr.Backend.Service.Admin.Storage.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// The tab "Einstellungen" of the Downloads area (the owner, 21 Dec: five tabs and one for the settings): one list that leads to the download settings. They are still the old host's pages
/// (servers, speed and schedule, external clients, download storage) until they are rebuilt on base; a rebuilt one changes its address here. Above it stands what is set now for each of Jularr's own downloaders: speed limit, how many at the same time, the folders and whether they are complete (read only; changed on the old pages).
/// </summary>
[Budget(Trips = 6)]
[Page(DownloadViews.Settings, DownloadsPage.Permission)]
public sealed class DownloadSettingsPage(BaseSessionBridge bridge, ReadDownloadStorageSettingsV1 read) : Page
{
    private static readonly (string Href, string Icon, string TitleKey, string SubKey)[] Entries =
    [
        ("/Admin/Downloads/Servers", Ic.Globe, "downloads.tab.servers", "downloads.settings.servers_sub"),
        ("/Admin/Downloads/Speed", Ic.Sliders, "downloads.tab.speed", "downloads.settings.speed_sub"),
        ("/Admin/Downloads/Clients", Ic.Download, "downloads.tab.clients", "downloads.settings.clients_sub"),
        ("/Admin/DownloadStorage", Ic.Disk, "downloads.tab.storage", "downloads.settings.storage_sub"),
    ];

    private static readonly DownloadStorageArea[] Areas = [DownloadStorageArea.Usenet, DownloadStorageArea.Torrent, DownloadStorageArea.Direct];

    private readonly List<DownloadStorageSettingsV1> _areas = [];

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        foreach (var area in Areas) _areas.Add(await read.ExecuteAsync<DownloadStorageSettingsV1>(new DownloadStorageParametersV1(area), c.Ct));
    }

    public override void Define(PageBody page)
    {
        DownloadViews.Head(page, DownloadViews.Settings);
        page.Add(new PanelRow([.. _areas.Select(area => (1, (IComponent)Area(area)))]));
        // tiles, not one long list: a computer uses its width (the owner, 22 Dec)
        page.Add(new RowList([.. Entries.Select(e => (IComponent)new ListRow(new Lead(e.Icon, "accent"), new T(e.TitleKey), new T(e.SubKey)) { Href = e.Href })]) { Variant = ListVariant.Tiles });
    }

    private static Card Area(DownloadStorageSettingsV1 area)
    {
        IComponent Folder(string? path) => path is null ? new T("downloads.settings.not_set") : new Text(path.Length == 0 ? "/" : path);
        var limit = new Compose((ref Html h) => { if (area.MaxBytesPerSecond is > 0 and var rate) h.Text(Fmt.Rate(ref h, rate)); else h.T("downloads.settings.no_limit"); });
        var reserve = new Compose((ref Html h) => { if (area.FreeSpaceReserveBytes is { } bytes) h.Text(Fmt.Bytes(ref h, bytes)); else h.T("downloads.settings.not_set"); });
        return new Card("downloads.area." + area.DownloadStorageAreaId.ToString().ToLowerInvariant(),
            new El(Tag.Div, new StateChip(area.IsConfigured ? "downloads.settings.folders_ok" : "downloads.settings.folders_missing", area.IsConfigured ? "ok" : "wait")),
            new Facts(("downloads.settings.speed_limit", limit), ("downloads.settings.parallel", new Text(DownloadViews.Number(area.MaxParallelJobs))), ("downloads.settings.reserve", reserve),
                ("downloads.settings.incomplete", Folder(area.IncompletePath)), ("downloads.settings.complete", Folder(area.CompletePath))));
    }
}
