using Base.Core;
using Base.Service;
using Base.Ui;

namespace Jularr.Web.Pages;

/// <summary>
/// Stage 1.4: the addresses of the old host's sign-in pages lead to base's own pages (a bookmark, a link in an old message). Sign-in keeps where the person wanted to go
/// (the old <c>ReturnUrl</c> becomes base's <c>next</c>, a path of this server only). An old reset link has no meaning in base (an administrator sends a new invitation), so it leads to the sign-in.
/// Signing out is a form on the account page, never a link, so the old sign-out address leads there.
/// </summary>
[Page("/Account/{name}", PageAttribute.Public)]
public sealed class OldAccountPage : Page
{
    /// <summary>Where an old address leads; null for an address the old host never had.</summary>
    internal static string? Target(string? name, string? returnUrl) => name?.ToLowerInvariant() switch
    {
        "login" => RequestChecks.LocalOrNull(returnUrl) is { } next ? "/sign-in?next=" + Uri.EscapeDataString(next) : "/sign-in",
        "register" => "/register",
        "resetpassword" => "/sign-in",
        "logout" or "sessions" => "/account",
        "accessdenied" => "/",
        _ => null,
    };

    public override ValueTask Load(PageContext c)
    {
        if (Target(c.Route("name"), c.Query("ReturnUrl")) is { } to) c.Redirect(to);
        else c.Fail(Error.NotFound());
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page) { }
}

/// <summary>The old host's error page (<c>/Error/404</c>): base answers every failure with its own error page where it happens, so the old address leads to the start.</summary>
[Page("/Error/{code?}", PageAttribute.Public)]
public sealed class OldErrorPage : Page
{
    public override ValueTask Load(PageContext c)
    {
        c.Redirect("/");
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page) { }
}
