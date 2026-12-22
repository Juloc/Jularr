using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Authentication.V1;
using Jularr.Backend.Service.User.Media.V1;
using Jularr.Backend.Service.User.Request.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// What of a book is asked for (<c>/title/{id}/wish</c>): two cards, the e-book to read and the audiobook to hear, each on or off (the e-book is on to start with), and one button. Both on asks for both.
/// </summary>
[Budget(Calls = 3, Trips = 40)]
[Page("/title/{id}/wish", Permissions.Session, MaxBody = 1024)]
public sealed class BookWishPage(BaseSessionBridge bridge, ReadWorkV1 read, ReadAuthenticationV1 authentication, CreateRequestV1 create) : Page
{
    private WorkDetailsV1? _work;

    public static string Of(long workId) => "/title/" + workId.ToString(CultureInfo.InvariantCulture) + "/wish";

    public override async ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) { c.Fail(NotFound()); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            _work = await read.ExecuteAsync<WorkDetailsV1>(new WorkParametersV1(id), c.Ct);
            if (_work.MediaTypeId != MediaType.Book) c.Fail(NotFound());
        }
        catch (KeyNotFoundException) { c.Fail(NotFound()); }
        catch (SecurityException) { c.Fail(NotFound()); }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(NotFound());
        var want = form.GetAll("want");
        var (read_, heard) = (want.Contains("ebook"), want.Contains("audio"));
        if (!read_ && !heard) return PageResult.Redirect(Of(id), "wish.none");
        var type = read_ && heard ? BookWantType.Both : heard ? BookWantType.Audiobook : BookWantType.Ebook;
        var back = TitlePage.Path + id.ToString(CultureInfo.InvariantCulture);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            var who = await authentication.ExecuteAsync<AuthenticationResultV1>(cancellationToken: c.Ct);
            if (who.UiLocaleId is not { } locale) return PageResult.Fail(Error.Forbidden("no_account"));
            await create.ExecuteAsync<CreateRequestResultV1>(new CreateRequestParametersV1(id), new CreateRequestDataV1(locale, bookWantTypeId: type), c.Ct);
            return PageResult.Redirect(back, "request.sent");
        }
        catch (DataValidationException e) when (e.Code is "request_limit" or "request_media_blocked") { return PageResult.Redirect(back, "request.refused." + e.Code); }
        catch (KeyNotFoundException) { return PageResult.Fail(NotFound()); }
        catch (SecurityException) { return PageResult.Redirect(back, "request.refused.off"); }
        catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }
    }

    private static Error NotFound() => Error.NotFound("title_not_found", "No such title.");

    public override void Define(PageBody page)
    {
        if (_work is not { } work) { page.Title("title.title"); return; }
        var back = TitlePage.Path + work.Id.ToString(CultureInfo.InvariantCulture);
        page.Title("wish.title").Back(back).Layout("narrow stack");
        page.Add(new Form(Of(work.Id),
        [
            new Compose((ref Html h) =>
            {
                h.Use("wish.css");
                h.Open(Tag.P); h.Class("wish-book"u8); h.Text(work.CanonicalTitle); h.Close(Tag.P);
                Cards(ref h);
            }),
            new ActionBar(null, null, [new LinkButton(back, "common.cancel", ButtonKind.Quiet), new Button("wish.send", ButtonKind.Primary)]),
        ]));
    }

    private static void Cards(ref Html h)
    {
        h.Open(Tag.Div); h.Class("wish-cards"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "wish.title");
        Card(ref h, "ebook", Ic.Book, "wish.ebook", "wish.ebook_sub", true);
        Card(ref h, "audio", Ic.Headphones, "wish.audio", "wish.audio_sub", false);
        h.Close(Tag.Div);
    }

    /// <summary>The same choice as a dialog over the book's page (base's sheet: it opens by <c>#wish</c>, also without script); it posts to this page.</summary>
    internal static IComponent Dialog(long workId, string title, string authors, string? cover) => new BottomSheet(Sheet, "wish.title", new Form(Of(workId),
    [
        new Compose((ref Html h) =>
        {
            h.Use("wish.css");
            h.Open(Tag.Div); h.Class("wish-head"u8);
            if (cover is not null) { h.Open(Tag.Img); h.Set(Attr.Src, cover); h.Set(Attr.Alt, ""); h.Close(Tag.Img); }
            h.Open(Tag.Div); h.Open(Tag.B); h.Text(title); h.Close(Tag.B); h.Open(Tag.Span); h.Text(authors); h.Close(Tag.Span); h.Close(Tag.Div);
            h.Close(Tag.Div);
            Cards(ref h);
            h.Open(Tag.Div); h.Class("sheet-foot"u8); h.Class("wish-foot"u8);
            new LinkButton("#", "common.cancel", ButtonKind.Neutral).Write(ref h);
            new Button("wish.send", ButtonKind.Primary).Write(ref h);
            h.Close(Tag.Div);
        }),
    ]));

    internal const string Sheet = "wish";

    private static void Card(ref Html h, string value, string icon, string key, string subKey, bool on)
    {
        h.Open(Tag.Label); h.Class("card wish-card"u8);
        h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, "want"); h.Set(Attr.Value, value); if (on) h.Flag(Attr.Checked);
        Icon.Write(ref h, icon);
        h.Open(Tag.B); h.T(key); h.Close(Tag.B);
        h.Open(Tag.Span); h.T(subKey); h.Close(Tag.Span);
        h.Close(Tag.Label);
    }
}
