using Base.Service;
using Base.Ui;
using Jularr.Web.Pages;

namespace Jularr.Web;

/// <summary>
/// The menu: a person's places (Discover, Library and Favourites as foldable groups with the same media under each, then the single places), the administration as a menu of its own behind "Administration" at the foot
/// (base swaps the side menu and writes the way back; the order is the owner's, docs/plans/admin-menu.md, "On base") and a person's settings areas. A place the person may not open is not shown.
/// </summary>
internal static class JularrMenu
{
    public static Place[] Places =>
    [
        .. Group(DiscoverQuery.Route, "explore.title", Ic.Spark),
        .. Group(MyLibraryPage.Path, "mylibrary.title", Ic.Archive),
        .. Group(FavoritesPageBase.Path, "favorites.title", "heart"),
        new Place(CalendarPage.Path, "calendar.title", Ic.Calendar, Permissions.Session),
        new Place(RequestsPage.Path, "requests.place", Ic.Inbox, Permissions.Session),
        new Place(StatisticsPage.Path, "statistics.title", Ic.Clock, Permissions.Session),
        .. Administration,
        // settings areas of a person: the same data as the old Settings page
        Area(PlaybackSettingsPage.Path, "playback.title", Ic.Video, "playback.sub"),
        Area(LanguageSettingsPage.Path, "languages.title", Ic.Globe, "languages.sub"),
        Area(AniListSettingsPage.Path, "anilist.title", Ic.Link, "anilist.sub"),
        Area(DevicePairPage.Path, "devices.pair.title", Ic.Monitor, "devices.sub"),
        Area(RemotePage.Path, "remote.title", Ic.Phone, "remote.sub"),
    ];

    // the head has the path of the list itself, so its first place, every medium, needs an address of its own ("alles")
    private static IEnumerable<Place> Group(string path, string textKey, string icon)
    {
        yield return new Place(path, textKey, icon, Permissions.Session) { KeepsPlace = true };     // the medium stays when one changes the group
        yield return new Place(LibraryKind.PlaceOf(path, null), "mylibrary.all", icon, Permissions.Session) { Under = path };
        foreach (var kind in LibraryKind.All)
            yield return new Place(LibraryKind.PlaceOf(path, kind), kind.TextKey, icon, Permissions.Session, Check: _ => kind.IsOn) { Under = path };
    }

    // every page of an entry is under its path or in Also, so the administration's menu stays while one works in it
    private static IEnumerable<Place> Administration =>
    [
        Admin(AdminDashboardPage.Path, "dashboard.title", Ic.Grid, "dashboard.sub"),
        Admin(ActivityPage.Path, "activity.title", Ic.Activity, "activity.sub"),
        Admin(WorksPage.Path, "works.title", Ic.Book, "works.sub"),
        Admin(LibraryPage.Path, "library.title", Ic.Folder, "library.sub"),
        Admin(DownloadViews.Overview, "downloads.title", Ic.Download, "downloads.sub"),
        Admin(WantedPage.Path, "wanted.title", Ic.Star, "wanted.sub"),
        Admin(SearchPage.Path, "search.page_title", Ic.Search, "search.sub"),
        Admin(SourcesPage.Path, "sources.title", Ic.Globe, "sources.sub"),
        Admin(ProfilesPage.Path, "profiles.title", Ic.List, "profiles.sub"),
        Admin(ProvidersPage.Path, "integrations.title", Ic.Link, "integrations.sub"),
        Admin(StoragePage.Path, "storage.title", Ic.Disk, "storage.sub"),
        Admin(AiAdminPage.Path, "aiuse.title", Ic.Spark, "aiuse.sub"),
        Admin(RequestReviewPage.Path, "nav.users", Ic.User, "users.sub"),
        Admin(InstancePage.Path, "nav.settings", Ic.Sliders, "instance.sub"),
        Admin(LanguagesPage.Path, "nav.languages", Ic.Globe, "uilanguages.sub"),
        Admin(ServerPage.Path, "nav.maintenance", Ic.Cpu, "maintenance.sub", LogsPage.Path),
    ];

    private static Place Admin(string path, string textKey, string icon, string subKey, params string[] also) =>
        new(path, textKey, icon, DownloadsPage.Permission, also, SettingsGroup: Place.AdminGroup, SubKey: subKey);

    private static Place Area(string path, string textKey, string icon, string subKey) => new(path, textKey, icon, Permissions.Session, SettingsGroup: "settings.group.media", SubKey: subKey);
}
