using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Storage.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Storage;
using Jularr.Backend.Service.Admin.Storage.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// The form of one storage connection, for a new one (<c>/admin/storage/new?protocol=smb|nfs|local</c>) and an existing one (<c>/admin/storage/{id}</c>): one form, one save (<see cref="CreateStorageMountV1"/>, <see cref="UpdateStorageMountV1"/>). A failed save shows what was typed
/// again with the error. The password is never written into the page, stored or typed: a field left empty sends none and the backend keeps the stored one. "Test" posts the same form and answers on the same page with every typed field kept; the backend's check
/// (<see cref="CheckStorageMountV1"/>) takes no typed values and looks at the connection as it is SAVED, so the page says so and never saves behind the person's back. A local path is chosen from the folders the installation permits (the backend refuses any other).
/// Paths on the connection, the Docker volume lines and the NAS's own administration (Synology) stay on the old page, which this page links to.
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 8192), Budget(Trips = 8)]
public sealed class StorageEditPage(BaseSessionBridge bridge, ReadStorageMountV1 read, ReadStorageProtocolsV1 readProtocols, ReadStorageLocalPathsV1 readLocalPaths, CreateStorageMountV1 create, UpdateStorageMountV1 update, CheckStorageMountV1 check) : Page
{
    public const string Path = StoragePage.Path + "/{id}";
    internal const string New = StoragePage.Path + "/new";

    internal static string Address(long id) => StoragePage.Path + "/" + id.ToString(CultureInfo.InvariantCulture);

    internal static string NewAddress(StorageProtocolType protocol) => New + "?protocol=" + protocol.ToString().ToLowerInvariant();

    // a field of the backend's check, named as this form names it
    private static readonly Dictionary<string, string> FieldNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Name"] = "name", ["Host"] = "host", ["SharePath"] = "share_path", ["ProtocolVersion"] = "version", ["Username"] = "username", ["Domain"] = "domain", ["Password"] = "password",
        ["WakeMacAddress"] = "wake_mac", ["WakeBroadcastAddress"] = "wake_broadcast",
    };

    private bool _isNew;
    private StorageProtocolType _protocol = StorageProtocolType.Smb;
    private StorageMountDetailsV1? _item;
    private IReadOnlyList<StorageProtocolVersionDetailsV1> _versions = [];
    private IReadOnlyList<string> _localPaths = [];
    private StorageMountStatusV1? _tested;

    private static bool TryKey(string? key, out bool isNew, out long id)
    {
        id = 0;
        isNew = key == "new";
        return isNew || (long.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0);
    }

    private static bool TryProtocol(string? text, out StorageProtocolType protocol)
    {
        if (string.IsNullOrEmpty(text)) { protocol = StorageProtocolType.Smb; return true; }
        return Enum.TryParse(text, true, out protocol) && Enum.IsDefined(protocol);
    }

    public override async ValueTask Load(PageContext c)
    {
        if (!TryKey(c.Route("id"), out _isNew, out var id)) { c.Fail(Error.NotFound("storage_not_found", "No such connection.")); return; }
        if (_isNew && !TryProtocol(c.Query("protocol"), out _protocol)) { c.Fail(Error.NotFound("storage_not_found", "No such kind of connection.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            if (!_isNew)
            {
                _item = await read.ExecuteAsync<StorageMountDetailsV1>(new StorageMountParametersV1(id), c.Ct);
                _protocol = _item.StorageProtocolTypeId;
            }

            _versions = [.. await readProtocols.ExecuteAsync<BaseDataList<StorageProtocolVersionDetailsV1>>(new ReadStorageProtocolsParametersV1(), c.Ct)];
            _localPaths = [.. (await readLocalPaths.ExecuteAsync<BaseDataList<StorageLocalPathV1>>(new ReadStorageLocalPathsParametersV1(), c.Ct)).Select(x => x.LocalPath)];
        }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("storage_not_found", "No such connection.")); }
        catch (SecurityException) { c.Fail(Error.Forbidden()); }
    }

    private static string Blank(string text) => text.Trim();

    private static string? NullIfEmpty(string text) => text.Length == 0 ? null : text;

    // What the form posts, checked here a little; the backend checks again (a taken name, a host that is no host, a local path that is not permitted).
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!TryKey(c.Route("id"), out var isNew, out var id)) return PageResult.Fail(Error.NotFound("storage_not_found", "No such connection."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            StorageMountDetailsV1? stored = null;
            StorageProtocolType protocol;
            if (isNew)
            {
                if (!TryProtocol(c.Query("protocol"), out protocol)) return PageResult.Fail(Error.NotFound("storage_not_found", "No such kind of connection."));
            }
            else
            {
                stored = await read.ExecuteAsync<StorageMountDetailsV1>(new StorageMountParametersV1(id), c.Ct);
                protocol = stored.StorageProtocolTypeId;
            }

            // the test belongs to a saved connection and checks it as saved
            if (!isNew && form.Get("do") == "test")
            {
                _tested = await check.ExecuteAsync<StorageMountStatusV1>(new StorageMountParametersV1(id), default(NoData), c.Ct);
                return PageResult.Again(new Error(ErrorKind.Invalid, "test", "The test ran.", TextKey: "storageedit.test.title"));
            }

            var wrong = new Dictionary<string, string>();
            var data = Read(form, protocol, stored, wrong);
            if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));
            if (isNew)
            {
                var created = await create.ExecuteAsync<CreateStorageMountResultV1>(data, c.Ct);
                // like the old dialog: look at the new connection at once (an unreachable one is a result, shown on its card)
                await check.ExecuteAsync<StorageMountStatusV1>(new StorageMountParametersV1(created.Id), default(NoData), c.Ct);
            }
            else await update.ExecuteAsync<UpdateResult>(new StorageMountParametersV1(id), data, c.Ct);
        }
        catch (DataValidationException exception)
        {
            return FieldNames.TryGetValue(exception.Field, out var field)
                ? PageResult.ShowAgain(new Error(ErrorKind.Invalid, exception.Code, "The connection could not be saved.", new Dictionary<string, string> { [field] = exception.Code }))
                : PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The connection could not be saved.", TextKey: "storageedit.err.other"));
        }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("storage_not_found", "No such connection.")); }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden()); }

        return PageResult.Redirect(StoragePage.Path, "storageedit.hint.saved");
    }

    private static bool Shown(FormData form, string name) => form.GetAll(name).Count > 0;

    private static SaveStorageMountDataV1 Read(FormData form, StorageProtocolType protocol, StorageMountDetailsV1? stored, Dictionary<string, string> wrong)
    {
        var name = Blank(form.Get("name"));
        if (name.Length == 0) wrong["name"] = "required"; else if (name.Length > 128) wrong["name"] = "too_long";
        var local = protocol == StorageProtocolType.Local;
        var host = Blank(form.Get("host"));
        if (!local && host.Length == 0) wrong["host"] = "required"; else if (host.Length > 253) wrong["host"] = "too_long";
        var path = Blank(form.Get("share_path"));
        if (path.Length == 0) wrong["share_path"] = "required"; else if (path.Length > 1024) wrong["share_path"] = "too_long"; else if (!local && path[0] != '/') wrong["share_path"] = "invalid";
        var username = Blank(form.Get("username"));
        var domain = Blank(form.Get("domain"));
        if (protocol == StorageProtocolType.Smb && username.Length == 0) wrong["username"] = "required";
        if (username.Length > 256) wrong["username"] = "too_long";
        if (domain.Length > 256) wrong["domain"] = "too_long";
        var password = form.Get("password");
        if (password.Length > 1024) wrong["password"] = "too_long";
        // an empty password sends none: the backend then keeps the stored one
        var smb = protocol == StorageProtocolType.Smb;
        var wakeMac = Blank(form.Get("wake_mac")).ToUpperInvariant();
        var wakeBroadcast = Blank(form.Get("wake_broadcast"));
        if (wakeMac.Length > 17) wrong["wake_mac"] = "too_long";
        if (wakeBroadcast.Length > 15) wrong["wake_broadcast"] = "too_long";
        // a wake policy or a broadcast address belongs to a device, which the MAC address names
        if (!local && wakeMac.Length == 0 && (wakeBroadcast.Length > 0 || form.Get("wake_policy") == "1")) wrong["wake_mac"] = "required";
        // a field the form did not show (no versions to choose, another protocol) is not in the post: what is stored stays, so a save never resets it
        var version = Shown(form, "version") ? Blank(form.Get("version")) : stored?.ProtocolVersion ?? "";
        if (version.Length > 8) wrong["version"] = "too_long";
        var readOnly = Shown(form, "access") ? form.Get("access") != "0" : stored?.IsReadOnly ?? true;
        var isVolume = smb && Shown(form, "reach") ? form.Get("reach") == "1" : stored?.IsVolume ?? false;
        var wakeOnDemand = Shown(form, "wake_policy") ? form.Get("wake_policy") == "1" : stored?.WakeOnDemand ?? false;
        // a local connection has no device to wake: what is stored stays
        return new SaveStorageMountDataV1(name, protocol, local ? null : host, path, local ? null : NullIfEmpty(version), smb ? NullIfEmpty(username) : null, smb ? NullIfEmpty(domain) : null, readOnly,
            smb ? NullIfEmpty(password) : null, local ? stored?.WakeMacAddress : NullIfEmpty(wakeMac), local ? stored?.WakeBroadcastAddress : NullIfEmpty(wakeBroadcast), local ? stored?.WakeOnDemand ?? false : wakeOnDemand,
            isVolume);
    }

    public override void Define(PageBody page)
    {
        page.Title(_isNew ? "storageedit.new" : "storageedit.edit").Back(StoragePage.Path).Layout("narrow stack");
        var item = _item;
        // the result of a test (and any other problem that belongs to no field) is the page's own notice; the typed fields stay as they were typed
        if (Form.Problem is { } problem) page.Add(_tested is { } result ? TestNotice(result) : Notice.Danger(new ProblemText(problem)));
        page.Add(new Muted("storage.protocol." + _protocol.ToString().ToLowerInvariant()));
        if (_isNew) page.Add(KindLinks());

        var local = _protocol == StorageProtocolType.Local;
        var children = new List<IComponent>();
        children.Add(new FormControl("name", "storageedit.f.name", Form, ControlKind.Text, 128, item?.Name ?? "").Required());
        if (local)
        {
            var paths = _localPaths.ToList();
            if (item is not null && !paths.Contains(item.SharePath)) paths.Insert(0, item.SharePath);
            if (paths.Count == 0) page.Add(Notice.Warn(new Muted("storageedit.no_local")));
            children.Add(new FormSelect("share_path", "storageedit.f.local_path", Form, [.. paths.Select(x => new Choice(x, "storageedit.f.local_path", Text: x))], item?.SharePath ?? paths.FirstOrDefault() ?? "") { Dropdown = true }.Hint("storageedit.f.local_hint"));
        }
        else
        {
            children.Add(new FormControl("host", "storageedit.f.host", Form, ControlKind.Text, 253, item?.Host ?? "").Required().Raw().Hints("off"));
            children.Add(new FormControl("share_path", "storageedit.f.share_path", Form, ControlKind.Text, 1024, item?.SharePath ?? "").Required().Raw().Hints("off"));
            var versions = _versions.Where(x => x.StorageProtocolTypeId == _protocol).Select(x => x.ProtocolVersion).ToList();
            if (item?.ProtocolVersion is { } current && !versions.Contains(current)) versions.Insert(0, current);
            if (versions.Count > 0) children.Add(new FormSelect("version", "storageedit.f.version", Form, [.. versions.Select(x => new Choice(x, "storageedit.f.version", Text: x))], item?.ProtocolVersion ?? versions[0]) { Dropdown = true });
        }

        if (_protocol == StorageProtocolType.Smb)
        {
            children.Add(new FormControl("username", "storageedit.f.username", Form, ControlKind.Text, 256, item?.Username ?? "").Raw().Hints("off"));
            children.Add(new FormControl("domain", "storageedit.f.domain", Form, ControlKind.Text, 256, item?.Domain ?? "").Raw().Hints("off"));
            // never the stored or a typed password: empty means "keep the stored one"
            var password = new FormControl("password", "storageedit.f.password", Form, ControlKind.Password, 1024).NoEcho().Hints("new-password");
            children.Add(item is { HasPassword: true } ? password.Hint("storageedit.f.password_stored") : password);
            children.Add(new FormSelect("reach", "storageedit.f.reach", Form, [new Choice("0", "storageedit.reach.direct"), new Choice("1", "storageedit.reach.volume")], item is { IsVolume: true } ? "1" : "0") { Dropdown = true }.Hint("storageedit.f.reach_hint"));
        }

        children.Add(new FormSelect("access", "storageedit.f.access", Form, [new Choice("1", "storageedit.access.read"), new Choice("0", "storageedit.access.write")], item is { IsReadOnly: false } ? "0" : "1") { Dropdown = true });
        if (!local)
        {
            children.Add(new FormControl("wake_mac", "storageedit.f.wake_mac", Form, ControlKind.Text, 17, item?.WakeMacAddress ?? "").Raw().Hints("off"));
            children.Add(new FormControl("wake_broadcast", "storageedit.f.wake_broadcast", Form, ControlKind.Text, 15, item?.WakeBroadcastAddress ?? "").Raw().Hints("off", "decimal"));
            children.Add(new FormSelect("wake_policy", "storageedit.f.wake_policy", Form, [new Choice("0", "storageedit.wake.owner"), new Choice("1", "storageedit.wake.demand")], item is { WakeOnDemand: true } ? "1" : "0") { Dropdown = true });
        }

        var bar = new List<IComponent> { new LinkButton(StoragePage.Path, "common.cancel", ButtonKind.Quiet), new Button("common.save", ButtonKind.Primary) };
        if (item is not null)
        {
            bar.Insert(0, new Button("storageedit.test", ButtonKind.Quiet) { Name = "do", Value = "test", NoValidate = true, IconName = Ic.Refresh });
            bar.Insert(0, new LinkButton(StorageDeletePage.Address(item.Id), "storage.remove", ButtonKind.QuietDanger) { IconName = Ic.Trash });
        }

        children.Add(new ActionBar(null, null, [.. bar]));
        page.Add(new Form(_isNew ? NewAddress(_protocol) : Address(item!.Id), [.. children]));
        if (_protocol != StorageProtocolType.Local) page.Add(new Muted("storageedit.creds_hint"));
        // paths on the connection, the Docker volume lines and the NAS's own administration stay on the old page
        if (item is not null) page.Add(new LinkButton(StoragePage.EditPage(item.Id), "storageedit.old", ButtonKind.Quiet) { IconName = Ic.Folder });
    }

    // the kinds a new connection can have; a local one only where the installation permits a folder
    private IComponent KindLinks() => new Compose((ref Html h) =>
    {
        foreach (var kind in new[] { StorageProtocolType.Smb, StorageProtocolType.Nfs, StorageProtocolType.Local })
        {
            if (kind == _protocol || (kind == StorageProtocolType.Local && _localPaths.Count == 0)) continue;
            new LinkButton(NewAddress(kind), "storage.protocol." + kind.ToString().ToLowerInvariant(), ButtonKind.Quiet) { Mini = true }.Write(ref h);
        }
    });

    // the backend's answer to the test, always with the words that it checked the SAVED connection
    private static Notice TestNotice(StorageMountStatusV1 result)
    {
        var line = new Compose((ref Html h) =>
        {
            h.T("storageedit.test.availability." + result.StorageAvailabilityTypeId.ToString().ToLowerInvariant());
            if (result.StorageAvailabilityTypeId != StorageAvailabilityType.Available && result.DiagnosticCode is { } code) { h.Text(" · "); h.T("storage.problem." + StoragePage.Problem(code)); }
        });
        IComponent[] content = [line, new Muted("storageedit.test.saved_only")];
        return result.StorageAvailabilityTypeId == StorageAvailabilityType.Available ? Notice.Ok(content) : Notice.Danger(content);
    }
}
