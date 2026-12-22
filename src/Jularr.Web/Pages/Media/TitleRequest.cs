using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Request.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// The one post door that requests a title for the person, for every page with cards: back to the page it came from (<c>back</c>, a path of this server) with "Requested" and an undo (<c>?undo=</c> the request), or with the reason of the
/// request rules when they refuse it. A game is requested for one of its platforms, so its click leads to the details, where the platform is chosen.
/// </summary>
[Page(Start + "{id}" + End, Base.Service.Permissions.Session, MaxBody = 1024, PostOnly = true), Budget(Calls = 3, Trips = 40)]
public sealed class TitleRequest(BaseSessionBridge bridge, ReadAuthenticationV1 authentication, CreateRequestV1 create, WithdrawRequestV1 withdraw) : Page
{
    private const string Start = "/title/", End = "/request";

    // a hint's link stays under 400 characters in all (the cookie), so a longer address is dropped
    private const int MaxBack = 200;

    public static string Door(long workId) => Start + workId.ToString(CultureInfo.InvariantCulture) + End;

    /// <summary>The hidden fields of a form that posts to <see cref="Door"/>: the page (with <c>#card</c>) the person returns to.</summary>
    public static (string Name, string Value)[] Fields(string back) => [("back", back)];

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("work_not_found", "No such title."));
        return await RunAsync(c, form, id, bridge, authentication, create, withdraw);
    }

    /// <summary>The request of a title, or its undo, for a page that only now knows which title it is.</summary>
    internal static async ValueTask<PageResult> RunAsync(PageContext c, FormData form, long id, BaseSessionBridge bridge, ReadAuthenticationV1 authentication, CreateRequestV1 create,
        WithdrawRequestV1 withdraw)
    {
        // the undo of the hint posts no fields: then the address has them
        var sent = form.Get("back") is { Length: > 0 } field ? field : c.Query("back");
        var back = RequestChecks.LocalOrNull(sent) is { Length: <= MaxBack } local ? local : MediaCards.DetailsHref(id);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            if (long.TryParse(c.Query("undo"), NumberStyles.None, CultureInfo.InvariantCulture, out var request) && request > 0)
            {
                await withdraw.ExecuteAsync<UpdateResult>(new RequestParametersV1(request), default, c.Ct);
                return PageResult.Redirect(back, "request.undone");
            }
            var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct);
            if (who.UiLocaleId is not { } locale) return PageResult.Fail(Error.Forbidden("no_account"));
            var made = await create.ExecuteAsync<CreateRequestResultV1>(new CreateRequestParametersV1(id), new CreateRequestDataV1(locale), c.Ct);
            return PageResult.Redirect(back, "request.sent", null,
                new HintAction(Door(id) + "?undo=" + made.Id.ToString(CultureInfo.InvariantCulture) + "&back=" + Uri.EscapeDataString(back), "request.undo", Post: true));
        }
        catch (DataValidationException e) when (e.Code is "request_limit" or "request_media_blocked") { return PageResult.Redirect(back, "request.refused." + e.Code); }
        catch (DataValidationException e) when (e is { Code: "required", Field: nameof(CreateRequestDataV1.GamePlatformId) }) { return PageResult.Redirect(MediaCards.DetailsHref(id)); }
        catch (DataValidationException e) when (e.Code == "invalid_transition") { return PageResult.Redirect(back, "request.undo_late"); }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("work_not_found", "No such title.")); }
        catch (SecurityException) { return PageResult.Redirect(back, "request.refused.off"); }
        catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }
    }

    public override void Define(PageBody page) { }
}
