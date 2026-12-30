using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.User.Device.V1;
using Jularr.Backend.Data.User.Instance.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Device.V1;
using Jularr.Backend.Service.User.Instance.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// Pair a device (a settings area, "Medien"): a TV or app shows a code; here the device's name, platform and code are shown first, and only a press on the one button pairs it with the person's profile. The TV's QR code opens this page with <c>?code=</c> filled in;
/// opening it never pairs anything. Without a code a form asks for it and posts to show it (the code goes into the address, escaped, as it did on the old page). Only a person whose account has the right and the module the old page asks for ("profile.devices", "Devices") sees it; others get 404, as before.
/// The backend limits guessing on every host: a wrong approval counts for the account (five in ten minutes), for the pairing (three end it) and toward one cap of all approvals (fifty in ten minutes);
/// a look-up has the account's own budget (twenty wrong ones, then only "code not found"), so opening a link with a wrong code never uses up approvals and locks nobody out. No per-address limit is needed on top.
/// </summary>
// the mapped account, the capabilities, the pairing and the paired devices
[Page(Path, Permissions.Session, MaxBody = 2048), Budget(Trips = 6)]
public sealed class DevicePairPage(BaseSessionBridge bridge, ReadInstanceCapabilitiesV1 capabilities, InspectDevicePairingV1 inspect, ApproveDevicePairingV1 approve, Jularr.Backend.Service.User.Session.V1.ReadSessionsV1 sessions) : Page
{
    public const string Path = "/settings/devices";

    private const string Permission = "profile.devices", Module = "Devices";
    private const int CodeLength = 6;

    private DevicePairingRequestV1? _device;
    private string? _problem;
    private IReadOnlyList<Jularr.Backend.Data.User.Session.V1.SessionDetailsV1> _paired = [];

    internal static string Show(string code) => Path + "?code=" + Uri.EscapeDataString(code);

    // does this account have the right and the module of the old page; false: the page does not exist for it
    private async ValueTask<bool> CanAsync(CancellationToken ct)
    {
        var details = await capabilities.ExecuteAsync<InstanceCapabilitiesDetailsV1>(new ReadInstanceCapabilitiesParametersV1(), ct);
        return details.Permissions.Contains(Permission, StringComparer.Ordinal) && details.Modules.Contains(Module, StringComparer.Ordinal);
    }

    private static readonly Error Missing = Error.NotFound("not_found", "Not found.");

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            if (!await CanAsync(c.Ct)) { c.Fail(Missing); return; }
            if (c.Query("code")?.Trim() is { Length: > 0 } code)
                _device = await inspect.ExecuteAsync<DevicePairingRequestV1>(new ApproveDevicePairingParametersV1(), new InspectDevicePairingDataV1(code), c.Ct);
            else
                _paired = await PairedDevices.ReadAsync(sessions, c.Ct);
        }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
        catch (SecurityException) { c.Fail(Missing); }
        catch (DataValidationException exception) { _problem = exception.Code; }
        catch (ServiceUnavailableException exception) { _problem = exception.Code; }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var what = form.Get("do");
        var code = form.Get("code").Trim();
        if (code.Length is 0 or > CodeLength) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", new Dictionary<string, string> { ["code"] = code.Length == 0 ? "required" : "invalid" }));
        long id = 0;
        if (what == "approve" ? !long.TryParse(form.Get("id"), NumberStyles.None, CultureInfo.InvariantCulture, out id) || id <= 0 : what != "show")
            return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            if (!await CanAsync(c.Ct)) return PageResult.Fail(Missing);
            // showing a code pairs nothing: back to this page with the code in the address, where the device is looked up
            if (what == "show") return PageResult.Redirect(Show(code));
            await approve.ExecuteAsync<UpdateResult>(new ApproveDevicePairingParametersV1(), new ApproveDevicePairingDataV1(id, code), c.Ct);
        }
        catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }
        catch (SecurityException) { return PageResult.Fail(Missing); }
        catch (DataValidationException exception) { return PageResult.Again(Problem(exception.Code, ErrorKind.Invalid)); }
        catch (ServiceUnavailableException exception) { return PageResult.Again(Problem(exception.Code, ErrorKind.Unavailable)); }
        return PageResult.Redirect(Path, "devices.hint.paired");
    }

    // a refused approval shows the page again (the form posts to the address with the code, so the device is looked up again) with the words of the refusal
    private static Error Problem(string code, ErrorKind kind) => new(kind, code, "The device could not be paired.", TextKey: "devices.err." + code);

    public override void Define(PageBody page)
    {
        page.Title("devices.pair.title").Back("/account").Layout("narrow stack");
        if (_problem is not null) page.Add(Notice.Danger(new Compose((ref Html h) => h.T(KnownProblems.Contains(_problem) ? "devices.err." + _problem : "err.failed"))));
        if (_device is { } device)
        {
            page.Add(new Card(null,
                new Muted(new Compose((ref Html h) => h.T("devices.pair.device", ("name", device.DeviceName ?? h.Plain("devices.name.browser")), ("platform", device.DevicePlatform)))),
                new MonoText(device.Code),
                Notice.Warn("devices.pair.warning"),
                new Form(Show(device.Code),
                    new HiddenField("do", "approve"),
                    new HiddenField("id", device.Id.ToString(CultureInfo.InvariantCulture)),
                    new HiddenField("code", device.Code),
                    new ActionBar(null, null, new LinkButton(Path, "devices.pair.other", ButtonKind.Quiet), new Button("devices.pair.submit", ButtonKind.Primary)))));
            return;
        }

        page.Add(new Card(null,
            new Form(Path,
                new HiddenField("do", "show"),
                new FormControl("code", "devices.pair.code", Form, ControlKind.Text, CodeLength).Required().Hints("one-time-code", "numeric"),
                new ActionBar(null, null, new Button("devices.pair.show", ButtonKind.Primary)))));
        if (_paired.Count > 0) page.Add(PairedDevices.ListCard(_paired));
    }

    private static readonly HashSet<string> KnownProblems = ["invalid_code", "pairing_expired", "device_pairing_busy", "device_pairing_attempts"];
}
