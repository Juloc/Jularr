using Base.Service;
using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>
/// The tab "Einstellungen" of the Downloads area (the owner, 21 Dec: five tabs and one for the settings): one list that leads to the download settings. They are still the old host's pages
/// (servers, speed and schedule, external clients, download storage) until they are rebuilt on base; a rebuilt one changes its address here.
/// </summary>
[Page(DownloadViews.Settings, DownloadsPage.Permission)]
public sealed class DownloadSettingsPage : Page
{
    /// <summary>The news servers of Jularr's own downloads, and the external download programs.</summary>
    internal const string Servers = "/Admin/Downloads/Servers", Clients = "/Admin/Downloads/Clients";

    private static readonly (string Href, string Icon, string TitleKey, string SubKey)[] Entries =
    [
        (Servers, Ic.Globe, "downloads.tab.servers", "downloads.settings.servers_sub"),
        ("/Admin/Downloads/Speed", Ic.Sliders, "downloads.tab.speed", "downloads.settings.speed_sub"),
        (Clients, Ic.Download, "downloads.tab.clients", "downloads.settings.clients_sub"),
        ("/Admin/DownloadStorage", Ic.Disk, "downloads.tab.storage", "downloads.settings.storage_sub"),
    ];

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override void Define(PageBody page)
    {
        DownloadViews.Head(page, DownloadViews.Settings);
        // tiles, not one long list: a computer uses its width (the owner, 22 Dec)
        page.Add(new RowList([.. Entries.Select(e => (IComponent)new ListRow(new Lead(e.Icon, "accent"), new T(e.TitleKey), new T(e.SubKey)) { Href = e.Href })]) { Variant = ListVariant.Tiles });
    }
}
