using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.User.Notification.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Notification.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// Which kinds of Jularr's notices the person gets (<c>/settings/notices</c>): one switch per kind, the same choices the old page stored, so what was muted stays muted. Staff kinds show only to staff (the backend's rule).
/// The quiet hours are base's own page.
/// </summary>
[Page(Path, Permissions.Session, MaxBody = 2048), Budget(Trips = 10)]
public sealed class NoticeKindsPage(BaseSessionBridge bridge, ReadNotificationSettingsV1 read, UpdateNotificationSettingV1 update) : Page
{
    public const string Path = "/settings/notices";

    private IReadOnlyList<NotificationSettingV1> _settings = [];
    private bool _off;

    private static string Name(NotificationSettingV1 setting) => "kind" + ((byte)setting.NotificationTypeId).ToString(CultureInfo.InvariantCulture);

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _settings = [.. await read.ExecuteAsync<BaseDataList<NotificationSettingV1>>(new NotificationsParametersV1(), c.Ct)]; }
        catch (SecurityException) { _off = true; }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            foreach (var setting in await read.ExecuteAsync<BaseDataList<NotificationSettingV1>>(new NotificationsParametersV1(), c.Ct))
            {
                var muted = form.Get(Name(setting)) != "1";
                if (muted != setting.IsMuted) await update.ExecuteAsync<UpdateResult>(new NotificationsParametersV1(), new UpdateNotificationSettingDataV1(setting.NotificationTypeId, muted), c.Ct);
            }
        }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden("module_off")); }
        catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }

        return PageResult.Redirect(Path, "settings.saved");
    }

    public override void Define(PageBody page)
    {
        page.Title("notices.title").Back("/account").Layout("narrow stack");
        if (_off) { page.Add(new EmptyState(Ic.Bell, "notices.title", "notices.off_text")); return; }
        page.Add(new Card(null, new Form(Path,
        [
            .. _settings.Select(setting => (IComponent)new FormSwitch(Name(setting), "notices.kind." + ((byte)setting.NotificationTypeId).ToString(CultureInfo.InvariantCulture), Form, !setting.IsMuted)),
            new ActionBar(null, null, new Button("common.save", ButtonKind.Primary))
        ])));
    }
}
