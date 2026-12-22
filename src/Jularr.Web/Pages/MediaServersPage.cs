using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Instance.V1;
using Jularr.Backend.Data.Admin.Provider.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Provider;
using Jularr.Backend.Service.Admin.Instance.V1;
using Jularr.Backend.Service.Admin.Provider.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// Media servers (the second tab of Integrations), first slice: one card per server (Plex, Jellyfin, Emby) with its state, the last sync, "Sync now" and "Disconnect" (the question is <see cref="MediaServerDisconnectPage"/>).
/// Jellyfin and Emby: the address and the key in ONE form with ONE save (the owner, 2026-12-20): <see cref="SaveMediaServerV1"/> for each server whose address changed or whose key was typed, and the sync interval of the instance
/// settings (<see cref="UpdateInstanceSettingsV1"/>, only that field, against the version the form was shown with). The backend's save also tests the server and stores it only when it answers, so "Test" is the same call for
/// one server (a server that answers is stored). A key field never shows the stored key; empty keeps it (the service keeps the stored key on none). Plex is read-only here: its state, "Sync now", "Disconnect" and a link to <see cref="PlexConnectPage"/> (the connection in steps). The user mapping is a table under the cards (read-only here: confirming a profile is still on the old page). Jellyfin and Emby need the modules ProgressSync and Library.
/// The buttons inside the form post the form with <c>do=...</c> (a form cannot hold a form); Plex's stand outside it as post buttons.
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 16384), Budget(Trips = 14)]
public sealed class MediaServersPage(BaseSessionBridge bridge, ReadInstanceModulesV1 readModules, ReadMediaServerV1 read, SaveMediaServerV1 save, SyncMediaServerV1 sync, ReadMediaServerLinksV1 readLinks,
    ReadPlexServerV1 readPlex, SyncPlexServerV1 syncPlex, ReadInstanceSettingsV1 readSettings, UpdateInstanceSettingsV1 updateSettings) : Page
{
    public const string Path = IntegrationViews.Servers;
    private const string FormId = "servers-form";
    private const int MaxLinks = 200;
    private static readonly MediaServerType[] Types = [MediaServerType.Jellyfin, MediaServerType.Emby];

    private bool _modulesOn;
    private PlexServerDetailsV1? _plex;
    private InstanceSettingsDetailsV1? _settings;
    private readonly Dictionary<MediaServerType, MediaServerDetailsV1> _servers = [];
    private readonly List<LinkRow> _links = [];

    private sealed record LinkRow(string Server, MediaServerLinkV1 Link);

    private async Task LoadAsync(CancellationToken ct)
    {
        _modulesOn = await ModulesOnAsync(ct);
        _plex = await readPlex.ExecuteAsync<PlexServerDetailsV1>(new PlexServerParametersV1(), ct);
        _settings = await readSettings.ExecuteAsync<InstanceSettingsDetailsV1>(new ReadInstanceSettingsParametersV1(), ct);
        _servers.Clear();
        _links.Clear();
        if (!_modulesOn) return;
        foreach (var type in Types)
        {
            var parameters = new MediaServerParametersV1(type);
            _servers[type] = await read.ExecuteAsync<MediaServerDetailsV1>(parameters, ct);
            foreach (var link in await readLinks.ExecuteAsync<BaseDataList<MediaServerLinkV1>>(parameters, ct)) _links.Add(new LinkRow(type.ProviderKey(), link));
        }
    }

    private async Task<bool> ModulesOnAsync(CancellationToken ct)
    {
        var modules = await readModules.ExecuteAsync<BaseDataList<InstanceModuleDetailsV1>>(new ReadInstanceModulesParametersV1(), ct);
        return new[] { "ProgressSync", "Library" }.All(key => modules.Any(m => m.Key == key && m.IsEnabled));
    }

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        await LoadAsync(c.Ct);
    }

    private static string UrlField(MediaServerType type) => "url-" + type.ProviderKey();
    private static string KeyField(MediaServerType type) => "key-" + type.ProviderKey();

    // the same address (the backend stores it with a closing slash)
    // the same server: scheme, host and port (another path on it is the same host); a stored key may only go to the same server
    internal static bool SameServer(string typed, string? stored)
    {
        if (Same(typed, stored)) return true;
        return Uri.TryCreate(typed, UriKind.Absolute, out var a) && Uri.TryCreate(stored, UriKind.Absolute, out var b)
            && a.Scheme == b.Scheme && a.Port == b.Port && string.Equals(a.IdnHost, b.IdnHost, StringComparison.OrdinalIgnoreCase);
    }

    private static bool Same(string typed, string? stored) => string.Equals(typed.TrimEnd('/'), (stored ?? "").TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var action = form.Get("do");
        var verb = action.Split(':', 2);
        var wanted = verb.Length == 2 ? MediaServerTypes.FromProviderKey(verb[1]) : null;
        var testing = verb[0] == "test" && wanted is not null;
        try
        {
            if (action == "plex-sync")
            {
                var result = await syncPlex.ExecuteAsync<PlexSyncResultV1>(new PlexServerParametersV1(), default(NoData), c.Ct);
                return PageResult.Redirect(Path, "mediasrv.hint.plex_synced", [("linked", result.LinkedCount), ("created", result.CreatedCount)]);
            }

            var modulesOn = await ModulesOnAsync(c.Ct);
            if (verb[0] == "sync" && wanted is { } syncType && modulesOn)
            {
                var result = await sync.ExecuteAsync<MediaServerSyncResultV1>(new MediaServerParametersV1(syncType), default(NoData), c.Ct);
                return PageResult.Redirect(Path, "mediasrv.hint.synced", [("local", result.LocalCount), ("remote", result.RemoteCount)]);
            }

            // what was typed, checked here; the backend checks again
            var wrong = new Dictionary<string, string>();
            var interval = 0;
            if (!testing)
            {
                var text = form.Get("interval").Trim();
                if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out interval)) wrong["interval"] = text.Length == 0 ? "required" : "invalid";
                else if (interval is < 5 or > 1440) wrong["interval"] = "out_of_range";
            }

            if (!long.TryParse(form.Get("version"), NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
            var changes = new List<(MediaServerType Type, string Url, string? Key)>();
            if (modulesOn)
                foreach (var type in Types)
                {
                    if (testing && wanted != type) continue;
                    var stored = await read.ExecuteAsync<MediaServerDetailsV1>(new MediaServerParametersV1(type), c.Ct);
                    var url = form.Get(UrlField(type)).Trim();
                    var key = form.Get(KeyField(type)).Trim();
                    if (url.Length > 500) wrong[UrlField(type)] = "too_long";
                    else if (url.Length == 0 && (key.Length > 0 || testing)) wrong[UrlField(type)] = "required";
                    if (key.Length > 500) wrong[KeyField(type)] = "too_long";
                    // a stored key is never sent to another server: a changed server needs the key typed again (a save and a test alike)
                    else if (key.Length == 0 && url.Length > 0 && !string.IsNullOrEmpty(stored.BaseUrl) && !SameServer(url, stored.BaseUrl)) wrong[KeyField(type)] = "required";
                    // an unchanged address with no new key is not sent again (a save calls the server); a test always asks it
                    if (!wrong.ContainsKey(UrlField(type)) && !wrong.ContainsKey(KeyField(type)) && url.Length > 0 && (testing || key.Length > 0 || !Same(url, stored.BaseUrl)))
                        changes.Add((type, url, key.Length == 0 ? null : key));
                }

            if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));

            var users = 0;
            foreach (var (type, url, key) in changes)
            {
                try { users = (await save.ExecuteAsync<MediaServerTestV1>(new MediaServerParametersV1(type), new SaveMediaServerDataV1(url, key), c.Ct)).UserCount; }
                catch (DataValidationException exception) when (exception.Field is nameof(SaveMediaServerDataV1.BaseUrl) or nameof(SaveMediaServerDataV1.ApiKey))
                {
                    var field = exception.Field == nameof(SaveMediaServerDataV1.BaseUrl) ? UrlField(type) : KeyField(type);
                    return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", new Dictionary<string, string> { [field] = exception.Code }));
                }
            }

            if (testing) return PageResult.Redirect(Path, "mediasrv.hint.tested", [("count", users)]);

            // the sync interval: ONE update of the instance settings with this field only, against the version the form was shown with
            var s = await readSettings.ExecuteAsync<InstanceSettingsDetailsV1>(new ReadInstanceSettingsParametersV1(), c.Ct);
            if (interval != s.ProviderSyncIntervalMinutes)
                await updateSettings.ExecuteAsync<UpdateResult>(new UpdateInstanceSettingsParametersV1(), new UpdateInstanceSettingsDataV1(s.Name, s.UiLocaleId, version, publicUrl: s.PublicUrl, providerSyncIntervalMinutes: interval), c.Ct);
        }
        catch (DataValidationException exception)
        {
            // the settings changed meanwhile, or a value the backend refuses
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The servers could not be saved.", TextKey: "mediasrv.err.changed"));
        }
        catch (ServiceUnavailableException exception)
        {
            return PageResult.Again(new Error(ErrorKind.Unavailable, exception.Code, "The server did not answer.", TextKey: "mediasrv.err." + exception.Code));
        }

        return PageResult.Redirect(Path, "mediasrv.hint.saved");
    }

    public override void Define(PageBody page)
    {
        page.Title("mediasrv.title").Layout("narrow stack");
        page.Add(IntegrationViews.Tabs(Path));
        var plex = _plex!;
        page.Add(new Card("mediasrv.name.plex", new Muted("mediasrv.hint.plex"), State(plex.IsEnabled && plex.ExternalId is not null), FactsOf(plex.SyncedAt, ("mediasrv.linked", Plain(plex.LinkedCount.ToString("N0", CultureInfo.CurrentCulture)))),
            new Compose((ref Html h) =>
            {
                if (plex.ExternalId is not null) PostButton.Write(ref h, Path, "mediasrv.sync", ButtonKind.Quiet, Ic.Refresh, false, ("do", "plex-sync"));
                if (plex.ExternalId is not null) new LinkButton(MediaServerDisconnectPage.Address("plex"), "mediasrv.disconnect", ButtonKind.QuietDanger) { IconName = Ic.Trash }.Write(ref h);
                new LinkButton(PlexConnectPage.Path, "mediasrv.plex_connect", ButtonKind.Quiet).Write(ref h);
            })) { Id = "server-plex" });

        var children = new List<IComponent>();
        if (!_modulesOn) children.Add(new Card("mediasrv.name.others", new Muted("mediasrv.modules_off"), new LinkButton(SystemViews.Features, "mediasrv.modules_action", ButtonKind.Quiet)));
        else foreach (var (type, server) in _servers) children.Add(CardOf(type, server));
        children.Add(new Card("mediasrv.sync", new Muted("mediasrv.sync_hint"),
            new FormControl("interval", "mediasrv.interval", Form, ControlKind.Number, 0, _settings!.ProviderSyncIntervalMinutes.ToString(CultureInfo.InvariantCulture)).Required().Range("5", "1440").Hint("mediasrv.interval_hint"),
            new HiddenField("version", _settings.Version.ToString(CultureInfo.InvariantCulture))));
        children.Add(new ActionBar(null, null, new Button("common.save", ButtonKind.Primary)) { Pill = true, ShowOnChangeOf = FormId });
        page.Add(new Form(Path, [.. children]) { Id = FormId });

        if (_modulesOn) page.Add(new Card("mediasrv.links", new Muted("mediasrv.links_hint"), new Table<LinkRow>([.. _links.Take(MaxLinks)], LinkColumns, "mediasrv.links_none") { LabelKey = "mediasrv.links" }) { Flush = true });
    }

    private static readonly Column<LinkRow>[] LinkColumns =
    [
        new("mediasrv.user", static (ref Html h, LinkRow r) => h.Text(r.Link.ExternalName)),
        new("mediasrv.server", static (ref Html h, LinkRow r) => h.T("mediasrv.name." + r.Server)),
        new("mediasrv.profile", static (ref Html h, LinkRow r) => h.Text(r.Link.ProfileName ?? "–")),
        new("mediasrv.link_state", static (ref Html h, LinkRow r) => h.T(r.Link.ProfileName is null ? "mediasrv.unlinked" : r.Link.IsConfirmed ? "mediasrv.linked_state" : "mediasrv.proposed")),
    ];

    private IComponent CardOf(MediaServerType type, MediaServerDetailsV1 server)
    {
        var key = type.ProviderKey();
        var connected = server.IsEnabled && server.ExternalId is not null;
        var field = new FormControl(KeyField(type), "mediasrv.key", Form, ControlKind.Password, 500).Raw().Hints("new-password").Hint(server.HasSecret ? "mediasrv.key_stored" : "mediasrv.key_missing");
        if (server.HasSecret) field = field.Placeholder("mediasrv.stored");
        return new Card("mediasrv.name." + key, State(connected), FactsOf(server.SyncedAt),
            new FormControl(UrlField(type), "mediasrv.url", Form, ControlKind.Text, 500, server.BaseUrl ?? "").Raw().Hint("mediasrv.url_hint"),
            field.NoEcho(),
            new Muted("mediasrv.test_hint"),
            new Compose((ref Html h) =>
            {
                new Button("mediasrv.test", ButtonKind.Quiet) { Name = "do", Value = "test:" + key, NoValidate = true, IconName = Ic.Check }.Write(ref h);
                if (connected) new Button("mediasrv.sync", ButtonKind.Quiet) { Name = "do", Value = "sync:" + key, NoValidate = true, IconName = Ic.Refresh }.Write(ref h);
                if (connected) new LinkButton(MediaServerDisconnectPage.Address(key), "mediasrv.disconnect", ButtonKind.QuietDanger) { IconName = Ic.Trash }.Write(ref h);
            })) { Id = "server-" + key };
    }

    private static IComponent Plain(string text) => new Compose((ref Html h) => h.Text(text));
    private static IComponent State(bool connected) => connected ? new StateChip("mediasrv.state.connected", "ok") : new StateChip("mediasrv.state.off", "paused");

    private static IComponent FactsOf(DateTime? syncedAt, params (string KeyText, IComponent Value)[] more) => new Facts([("mediasrv.synced_at", syncedAt is { } at
        ? new Compose((ref Html h) => h.Ago(BackupPage.Stamp(at))) : new Muted("mediasrv.never")), .. more]);
}

/// <summary>The question before a media server is disconnected (DIALOG-01): its key is deleted and the links go; the progress in Jularr stays.</summary>
[Page(MediaServersPage.Path + "/{kind}/disconnect", DownloadsPage.Permission, MaxBody = 1024), Budget(Trips = 5)]
public sealed class MediaServerDisconnectPage(BaseSessionBridge bridge, DisconnectMediaServerV1 disconnect, DisconnectPlexServerV1 disconnectPlex) : Page
{
    internal static string Address(string kind) => MediaServersPage.Path + "/" + kind + "/disconnect";

    private string _kind = "plex";

    private static bool Known(string? kind) => kind == "plex" || MediaServerTypes.FromProviderKey(kind ?? "") is not null;

    public override async ValueTask Load(PageContext c)
    {
        if (!Known(c.Route("kind"))) { c.Fail(Error.NotFound("server_not_found", "No such server.")); return; }
        _kind = c.Route("kind")!;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) c.Fail(Error.Forbidden("no_account"));
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var kind = c.Route("kind");
        if (!Known(kind)) return PageResult.Fail(Error.NotFound("server_not_found", "No such server."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        if (kind == "plex") await disconnectPlex.ExecuteAsync<UpdateResult>(new PlexServerParametersV1(), default(NoData), c.Ct);
        else await disconnect.ExecuteAsync<UpdateResult>(new MediaServerParametersV1(MediaServerTypes.FromProviderKey(kind!)!.Value), default(NoData), c.Ct);
        return PageResult.Redirect(MediaServersPage.Path, "mediasrv.hint.disconnected");
    }

    public override void Define(PageBody page)
    {
        var kind = _kind;
        page.Title("mediasrv.disconnect").AddDialog(new ConfirmDialog("mediasrv.disconnect_title", [new Muted("mediasrv.disconnect_text")], "mediasrv.disconnect", Address(kind), MediaServersPage.Path, icon: Ic.Trash, problem: Form.Problem)
        {
            TitleValues = [("name", kind)],
        });
    }
}
