using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// What a page answers when a call into the backend refuses, where it has a word of its own for it. What it does not name gets the frame's plain answer (<see cref="Frame.Plain"/>).
/// </summary>
public sealed record Refusals
{
    /// <summary>For a <see cref="KeyNotFoundException"/>: what is not there.</summary>
    public Error? Missing { get; init; }

    /// <summary>For a <see cref="SecurityException"/>: the module or the right is off.</summary>
    public Error? Off { get; init; }

    /// <summary>For an <see cref="UnauthorizedAccessException"/>: the answer is "no account".</summary>
    public bool SignedOut { get; init; }

    /// <summary>For a <see cref="DataValidationException"/> of a post.</summary>
    public Func<DataValidationException, PageResult>? Invalid { get; init; }

    /// <summary>For a <see cref="ServiceUnavailableException"/> of a post.</summary>
    public Func<ServiceUnavailableException, PageResult>? Unavailable { get; init; }

    internal Error? Fails(Exception e) => e switch
    {
        KeyNotFoundException => Missing,
        SecurityException => Off,
        UnauthorizedAccessException when SignedOut => Frame.NoAccount,
        _ => null,
    };

    internal PageResult? Answers(Exception e) => e switch
    {
        DataValidationException invalid => Invalid?.Invoke(invalid),
        ServiceUnavailableException unavailable => Unavailable?.Invoke(unavailable),
        _ => Fails(e) is { } error ? PageResult.Fail(error) : null,
    };
}

/// <summary>The one frame around a call into the backend, for pages (<see cref="JularrPage"/>) and parts: enter the person's account, refuse without one, run, answer the refusals.</summary>
public static class Frame
{
    public static Error NoAccount => Error.Forbidden("no_account");

    public static async ValueTask LoadingAsync(this BaseSessionBridge bridge, PageContext c, Func<ValueTask> load, Refusals? refusals = null)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(NoAccount); return; }
        try { await load(); }
        catch (Exception e) when ((refusals?.Fails(e) ?? Plain(e)) is not null) { c.Fail((refusals?.Fails(e) ?? Plain(e))!); }
    }

    public static async ValueTask<PageResult> PostingAsync(this BaseSessionBridge bridge, PageContext c, Func<ValueTask<PageResult>> post, Refusals? refusals = null)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(NoAccount);
        try { return await post(); }
        catch (Exception e) when (refusals?.Answers(e) is not null) { return refusals.Answers(e)!; }
        catch (Exception e) when (Plain(e) is not null) { return PageResult.Fail(Plain(e)!); }
    }

    /// <summary>
    /// The answer to a refusal of the backend no page has a word for: something is gone, not allowed or not right, which is no fault of the server. Only what the backend itself throws counts;
    /// the same kind of exception from a page's own code or a missing text stays an error that is logged.
    /// </summary>
    public static Error? Plain(Exception e) => e.Source != Backend ? null : e switch
    {
        KeyNotFoundException or ServiceMissingException or ServiceGoneException => Error.NotFound(),
        SecurityException or ServiceForbiddenException => Error.Forbidden(),
        UnauthorizedAccessException => NoAccount,
        DataValidationException => Error.Invalid("invalid", "The entry could not be taken."),
        ServiceUnavailableException => new Error(ErrorKind.Unavailable, "unavailable", "Not available now."),
        _ => null,
    };

    private static readonly string? Backend = typeof(ServiceUnavailableException).Assembly.GetName().Name;
}

/// <summary>
/// A page of Jularr that calls the backend. It says in <c>Load</c> and <c>Post</c> what it checks before the account is entered, and hands its calls to <see cref="Loading"/> and <see cref="Posting"/>.
/// </summary>
public abstract class JularrPage(BaseSessionBridge bridge) : Page
{
    /// <summary>For the few calls that answer "no account" their own way.</summary>
    protected BaseSessionBridge Bridge => bridge;

    protected ValueTask Loading(PageContext c, Func<ValueTask> load, Refusals? refusals = null) => bridge.LoadingAsync(c, load, refusals);

    protected ValueTask<PageResult> Posting(PageContext c, Func<ValueTask<PageResult>> post, Refusals? refusals = null) => bridge.PostingAsync(c, post, refusals);

    /// <summary>An id of the address (digits only, above zero), or null.</summary>
    protected static long? Id(PageContext c, string name = "id") => Number(c.Route(name));

    /// <summary>The version a form carries, or null when the form was not ours.</summary>
    protected static long? Version(FormData form, string name = "version") => Number(form.Get(name));

    private static long? Number(string? text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 ? number : null;

    protected static PageResult Unreadable() => PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));

    protected static PageResult WrongFields(IReadOnlyDictionary<string, string> wrong) => PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));
}

/// <summary>An address that only takes a form: there is nothing to load and nothing to draw.</summary>
public abstract class JularrPostPage(BaseSessionBridge bridge) : JularrPage(bridge)
{
    public sealed override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public sealed override void Define(PageBody page) { }
}
