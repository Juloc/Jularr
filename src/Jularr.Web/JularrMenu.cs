using Base.Service;
using Base.Ui;
using Jularr.Web.Pages;

namespace Jularr.Web;

/// <summary>
/// The menu: a person's places (Discover, Library, Favourites, Calendar, Requests and Statistics, each a foldable group with the same media under it; the medium stays when one changes the group; a phone's bar has the first four and "More"), the administration as a menu of its own behind "Administration" at the foot
/// (base swaps the side menu and writes the way back; the order is the owner's, docs/plans/admin-menu.md, "On base") and a person's settings areas. A place the person may not open is not shown.
/// </summary>
internal static class JularrMenu
{
    public static Place[] Places =>
    [
        .. Group(DiscoverQuery.Route, "explore.title", Ic.Spark),
        .. Group(MyLibraryPage.Path, "mylibrary.title", Ic.Library),
        .. Group(FavoritesPageBase.Path, "favorites.title", "heart"),
        .. Group(CalendarPage.Path, "calendar.title", Ic.Calendar),
        .. Group(RequestsPage.Path, "requests.place", Ic.Inbox, phoneBar: false),
        .. Group(StatisticsPage.Path, "statistics.title", Ic.Clock, phoneBar: false),
        .. Administration,
        // settings areas of a person: the same data as the old Settings page
        Area(PlaybackSettingsPage.Path, "playback.title", Ic.Video, "playback.sub"),
        Area(LanguageSettingsPage.Path, "languages.title", Ic.Globe, "languages.sub"),
        Area(AniListSettingsPage.Path, "anilist.title", Ic.Link, "anilist.sub"),
        Area(DevicePairPage.Path, "devices.pair.title", Ic.Monitor, "devices.sub"),
        Area(RemotePage.Path, "remote.title", Ic.Phone, "remote.sub"),
    ];

    // the head has the path of the list itself, so its first place, every medium, needs an address of its own ("alles")
    private static IEnumerable<Place> Group(string path, string textKey, string icon, bool phoneBar = true)
    {
        yield return new Place(path, textKey, icon, Permissions.Session) { KeepsPlace = true, ShowIcon = true, PhoneBar = phoneBar };     // the medium stays when one changes the group; every medium has its icon
        yield return new Place(LibraryKind.PlaceOf(path, null), "mylibrary.all", Ic.Grid, Permissions.Session) { Under = path };
        foreach (var kind in LibraryKind.All)
            yield return new Place(LibraryKind.PlaceOf(path, kind), kind.TextKey, MediaCards.KindIcon(kind.Type, kind.Subtype), Permissions.Session, Check: _ => kind.IsOn) { Under = path };
    }

    // every page of an entry is under its path or in Also, so the administration's menu stays while one works in it
    private static IEnumerable<Place> Administration =>
    [
        Admin(AdminDashboardPage.Path, "dashboard.title", Ic.Grid),
        Admin(ActivityPage.Path, "activity.title", Ic.Activity),
        Admin(WorksPage.Path, "works.title", Ic.Book),
        Admin(LibraryPage.Path, "library.title", Ic.Folder),
        Admin(DownloadViews.Overview, "downloads.title", Ic.Download),
        Admin(WantedPage.Path, "wanted.title", Ic.Star),
        Admin(SearchPage.Path, "search.page_title", Ic.Search),
        Admin(SourcesPage.Path, "sources.title", Ic.Globe),
        Admin(ProfilesPage.Path, "profiles.title", Ic.List),
        Admin(ProvidersPage.Path, "integrations.title", Ic.Link),
        Admin(StoragePage.Path, "storage.title", Ic.Disk),
        Admin(AiAdminPage.Path, "aiuse.title", Ic.Spark),
        Admin(RequestReviewPage.Path, "nav.users", Ic.User),
        Admin(InstancePage.Path, "nav.settings", Ic.Sliders),
        Admin(LanguagesPage.Path, "nav.languages", Ic.Globe),
        Admin(ServerPage.Path, "nav.maintenance", Ic.Cpu, LogsPage.Path),
    ];

    // no description line: sixteen places have to fit, and their names say it
    private static Place Admin(string path, string textKey, string icon, params string[] also) =>
        new(path, textKey, icon, DownloadsPage.Permission, also, SettingsGroup: Place.AdminGroup);

    private static Place Area(string path, string textKey, string icon, string subKey) => new(path, textKey, icon, Permissions.Session, SettingsGroup: "settings.group.media", SubKey: subKey);
}
