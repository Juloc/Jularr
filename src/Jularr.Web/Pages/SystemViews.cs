using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>
/// The three menu entries of the admin group "System" besides Users (docs/plans/admin-menu.md, "On base"): Settings, Languages and Maintenance, each with its one tab row.
/// Every page has one address here. A page not yet on base keeps the old host's address until it is rebuilt; then its constant changes to the new address and nothing else does.
/// </summary>
internal static class SystemViews
{
    // ---- Settings: Instance, Features (modules and media types), Naming, Replaced files ----
    public const string Instance = "/admin/settings";
    public const string Features = "/admin/settings/features";
    public const string Naming = "/admin/settings/naming";
    public const string ReplacedFiles = "/Admin/Library/Versions";

    // ---- Languages: the interface languages (each opens its text catalog), local translation, speech ----
    public const string Languages = "/admin/languages";
    public const string Translation = "/admin/languages/translation";
    public const string Speech = "/admin/languages/speech";

    // ---- Maintenance: Server, Schedule, Transcoding, Performance, Logs, Backup ----
    public const string Server = "/admin/system";
    public const string Schedule = "/admin/system/schedule";
    public const string Transcoding = "/admin/system/transcoding";
    public const string Performance = "/admin/system/performance";
    public const string Logs = LogsPage.Path;
    public const string Backup = "/admin/system/backup";

    public static IComponent SettingsTabs(string current) => new Tabs("system.settings.tabs",
        new NavLink(Instance, "system.tab.instance", current == Instance),
        new NavLink(Features, "system.tab.features", current == Features),
        new NavLink(Naming, "system.tab.naming", current == Naming),
        new NavLink(ReplacedFiles, "system.tab.replaced", current == ReplacedFiles)) { Wrap = true };

    public static IComponent LanguageTabs(string current) => new Tabs("system.languages.tabs",
        new NavLink(Languages, "system.tab.languages", current == Languages),
        new NavLink(Translation, "system.tab.translation", current == Translation),
        new NavLink(Speech, "system.tab.speech", current == Speech)) { Wrap = true };

    public static IComponent MaintenanceTabs(string current) => new Tabs("system.maintenance.tabs",
        new NavLink(Server, "system.tab.server", current == Server),
        new NavLink(Schedule, "system.tab.schedule", current == Schedule),
        new NavLink(Transcoding, "system.tab.transcoding", current == Transcoding),
        new NavLink(Performance, "system.tab.performance", current == Performance),
        new NavLink(Logs, "system.tab.logs", current == Logs),
        new NavLink(Backup, "system.tab.backup", current == Backup)) { Wrap = true };
}
