using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// "Take out of Continue" of a started card or row (Discover, Library, music): the progress stays, and the title returns when the person watches or reads it again.
/// A page writes <see cref="HiddenForm"/> once, gives <see cref="Line"/> to each started entry and stands its row in the part <see cref="Part"/>, which is put in place anew without a load.
/// </summary>
[Page(Route, Base.Service.Permissions.Session, MaxBody = 1024, PostOnly = true), Budget(Calls = 1, Trips = 8)]
public sealed class ContinueHidePage(BaseSessionBridge bridge, HideContinueV1 hide) : JularrPostPage(bridge)
{
    public const string Route = "/continue/hide";
    public const string Part = "continue";
    private const string FormId = "continue-hide";

    /// <summary>The line of a started entry's menu; it sends the page's one form.</summary>
    public static MenuItem Line(long work) => MenuItem.Submit("continue.remove", "work", work.ToString(CultureInfo.InvariantCulture), Ic.X, FormId);

    /// <summary>The page's one form for every line, leading back to <paramref name="back"/> (the page's own address).</summary>
    public static IComponent HiddenForm(string back) => new El(Tag.Div, new Form(Route, new HiddenField("back", back)) { Layout = "", Id = FormId, SwapParts = [Part] }).Class("sr-only");

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!TitlePage.TryId(form.Get("work"), out var id)) return Unreadable();
        var back = FavoriteHeartPage.Back(form.Get("back"));
        return await Posting(c, async () =>
        {
            await hide.ExecuteAsync<UpdateResult>(new WorkParametersV1(id), default(NoData), c.Ct);
            return PageResult.Redirect(back, "continue.removed");
        }, new() { Missing = Error.NotFound("work_not_found", "No such title."), Off = Error.Forbidden("module_off", "The library is off."), SignedOut = true });
    }
}
