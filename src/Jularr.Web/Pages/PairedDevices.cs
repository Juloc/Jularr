using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.User.Session.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Session.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The TVs and apps paired with the person's account, on <c>/settings/devices</c>: name, platform and since when; each row leads to its own page to rename it, choose its playback quality, or take it away (which asks first).
/// Only paired devices: the browsers a person is signed in with are base's list on <c>/account</c>.
/// </summary>
internal static class PairedDevices
{
    public static async Task<IReadOnlyList<SessionDetailsV1>> ReadAsync(ReadSessionsV1 read, CancellationToken ct) =>
        [.. (await read.ExecuteAsync<Jularr.Backend.Data.PageResult<SessionDetailsV1>>(new ReadSessionsParametersV1(1, 100), ct)).Items.Where(session => session.DevicePlatform is not null)];

    public static string Address(Guid id) => DevicePairPage.Path + "/" + id.ToString("D", CultureInfo.InvariantCulture);

    public static IComponent Name(SessionDetailsV1 device) => device.DeviceName is { Length: > 0 } name ? new Text(name) : new T("devices.name.unnamed");

    public static IComponent ListCard(IReadOnlyList<SessionDetailsV1> devices) => new Card("devices.paired", new RowList(
    [
        .. devices.Select(device => (IComponent)new ListRow(
            new Lead(device.DevicePlatform!.Contains("TV", StringComparison.OrdinalIgnoreCase) ? Ic.Monitor : Ic.Phone),
            Name(device),
            new Compose((ref Html h) => h.T("devices.paired_since", ("platform", device.DevicePlatform!), ("date", h.StampText(new DateTimeOffset(DateTime.SpecifyKind(device.CreatedAt, DateTimeKind.Utc)))))),
            new RowKeys(device.DeviceName, MenuItem.Link("devices.edit", Address(device.Id), Ic.Edit), MenuItem.Link("devices.remove", Address(device.Id) + "/remove", Ic.Trash, danger: true))))
    ])) { Flush = true };

    // the person's own paired device of the address, else the error the page answers with
    public static async Task<(SessionDetailsV1? Device, Error? Failed)> FindAsync(PageContext c, ReadSessionsV1 read)
    {
        var id = c.RouteGuid("id");
        var device = (await ReadAsync(read, c.Ct)).FirstOrDefault(session => session.Id == id);
        return device is null ? (null, Error.NotFound()) : (device, null);
    }
}

[Page(DevicePairPage.Path + "/{id:guid}", Permissions.Session, MaxBody = 2048), Budget(Trips = 8)]
public sealed class PairedDevicePage(BaseSessionBridge bridge, ReadSessionsV1 read, RenameSessionDeviceV1 rename, UpdateSessionPlaybackQualityV1 quality) : Page
{
    private SessionDetailsV1? _device;

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        var (device, failed) = await PairedDevices.FindAsync(c, read);
        if (failed is not null) c.Fail(failed);
        _device = device;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var name = form.Get("name").Trim();
        if (name.Length > 100 || !Enum.TryParse<PlaybackQuality>(form.Get("quality"), out var chosen) || !Enum.IsDefined(chosen))
            return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var (device, failed) = await PairedDevices.FindAsync(c, read);
        if (failed is not null) return PageResult.Fail(failed);
        var parameters = new SessionDeviceParametersV1(device!.Id);
        await rename.ExecuteAsync<UpdateResult>(parameters, new RenameSessionDeviceDataV1(name.Length == 0 ? null : name), c.Ct);
        await quality.ExecuteAsync<UpdateResult>(parameters, new SessionPlaybackQualityDataV1(chosen), c.Ct);
        return PageResult.Redirect(DevicePairPage.Path, "settings.saved");
    }

    public override void Define(PageBody page)
    {
        var device = _device!;
        page.Title("devices.edit").Back(DevicePairPage.Path).Layout("narrow stack");
        var qualities = Enum.GetValues<PlaybackQuality>().Select(x => new Choice(((byte)x).ToString(CultureInfo.InvariantCulture), "devices.quality." + (byte)x)).ToArray();
        page.Add(new Card(null, new Form(PairedDevices.Address(device.Id),
            new FormControl("name", "devices.device_name", Form, ControlKind.Text, 100, device.DeviceName ?? ""),
            new FormSelect("quality", "devices.quality", Form, qualities, ((byte)device.PlaybackQuality).ToString(CultureInfo.InvariantCulture)) { Dropdown = true },
            new ActionBar(null, null, new LinkButton(PairedDevices.Address(device.Id) + "/remove", "devices.remove", ButtonKind.QuietDanger) { IconName = Ic.Trash }, new Button("common.save", ButtonKind.Primary)))));
    }
}

[Page(DevicePairPage.Path + "/{id:guid}/remove", Permissions.Session, MaxBody = 1024), Budget(Trips = 8)]
public sealed class PairedDeviceRemovePage(BaseSessionBridge bridge, ReadSessionsV1 read, RevokeSessionV1 revoke) : Page
{
    private SessionDetailsV1? _device;

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        var (device, failed) = await PairedDevices.FindAsync(c, read);
        if (failed is not null) c.Fail(failed);
        _device = device;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var (device, failed) = await PairedDevices.FindAsync(c, read);
        if (failed is not null) return PageResult.Fail(failed);
        await revoke.ExecuteAsync<RevokeSessionResultV1>(new RevokeSessionParametersV1(device!.Id), default(NoData), c.Ct);
        return PageResult.Onward(DevicePairPage.Path, "devices.removed");
    }

    public override void Define(PageBody page)
    {
        var device = _device!;
        page.Title("devices.remove").Back(DevicePairPage.Path);
        page.Add(new Confirm("devices.remove", "devices.remove_text", "name", device.DeviceName ?? device.DevicePlatform!, "devices.remove", PairedDevices.Address(device.Id) + "/remove", DevicePairPage.Path) { IconName = Ic.Trash });
    }
}
