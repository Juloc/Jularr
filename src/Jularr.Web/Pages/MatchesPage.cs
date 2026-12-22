using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Core;
using static Jularr.Web.Pages.DownloadViews;

namespace Jularr.Web.Pages;

/// <summary>
/// AniList matches (de "AniList-Treffer"): the titles whose AniList entry is unsure, a card per title under Works (beside Unidentified), 25 per page. A card has the title (a link to its work page, its cover as the Works list has it) and its candidates as rows
/// (picture, name, year, format and the AniList number as separate parts; the picture comes through the cover cache of this host) each with "Use this entry" as a post button on its row; the title's ⋮ has "Other AniList number" (a small dialog, <see cref="MatchesOtherPage"/>) and "No AniList entry", which asks first (<see cref="MatchesNonePage"/>). The data is
/// <see cref="ReadIdentityReviewsV1"/> (the same as the old page), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>); the decisions go through <see cref="ResolveIdentityReviewV1"/>.
/// </summary>
// four trips: the mapped account, the module check and the page of matches (as Unidentified)
[Page(Path, WorkPage.Permission), Budget(Trips = 4)]
public sealed class MatchesPage(BaseSessionBridge bridge, ReadIdentityReviewsV1 read) : Page
{
    public const string Path = "/works/matches";

    private const int PageSize = 25;

    private IReadOnlyList<IdentityReviewV1> _items = [];
    private int _number = 1;
    private bool _off;

    /// <summary>The address of a page: page 1 is the bare address.</summary>
    public static string Address(int page) => page > 1 ? Path + "?page=" + page : Path;

    public override async ValueTask Load(PageContext c)
    {
        _number = Math.Clamp(c.QueryInt("page") ?? 1, 1, 1000);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _items = (await read.ExecuteAsync<PageResult<IdentityReviewV1>>(new ReadIdentityReviewsParametersV1(_number, PageSize), c.Ct)).Items; }
        catch (System.Security.SecurityException) { _off = true; /* the Library module is off */ }
    }

    public override void Define(PageBody page)
    {
        page.Title("matches.title");
        if (_off) { page.Add(new EmptyState(Ic.Inbox, "matches.off", "matches.off_text")); return; }
        if (_items.Count == 0) { page.Add(new EmptyState(Ic.Check, "matches.empty", "matches.empty_text")); return; }
        foreach (var item in _items) page.Add(new Card(null, new Compose((ref Html h) => Body(ref h, item))));
        page.Add(new Pager(_items.Count == PageSize ? Address(_number + 1) : null));
    }

    private static string Part(string[] parts, int i) => i < parts.Length ? parts[i] : "";

    private static string? Local(string? url) => url is not null && url.StartsWith("/api/v1/covers/", StringComparison.Ordinal) ? url : null;

    private static void Body(ref Html h, IdentityReviewV1 item)
    {
        var id = Number(item.WorkId);
        var title = new Compose((ref Html w) => { w.Open(Tag.A); w.Set(Attr.Href, "/works/" + id); w.Text(item.CanonicalTitle); w.Close(Tag.A); });
        var kind = item.IsWebNovel ? "matches.web_novel" : WorkPage.KindKey(item.MediaTypeId);
        // a picture is shown only from this host's own address (the page's images are 'self' only)
        var cover = new Avatar(item.CanonicalTitle) { Square = true, Image = Local(item.PosterUrl) };
        // the title's ⋮: another AniList number (a small dialog) and "No AniList entry" (asks first)
        var titleMenu = new Menu("table.row_menu", MenuItem.Link("matches.other", MatchesOtherPage.Start + id, Ic.Edit, dialog: true), MenuItem.Link("matches.none", MatchesNonePage.Start + id, Ic.X, danger: true));
        var rows = new List<IComponent> { new ListRow(cover, title, new Compose((ref Html w) => w.T(kind)), titleMenu) };
        for (var i = 0; i < item.CandidateIds.Length; i++)
        {
            var number = Number(item.CandidateIds[i]);
            var name = Part(item.CandidateTitles, i) is { Length: > 0 } t ? t : Part(item.CandidateLabels, i);
            var year = Part(item.CandidateYears, i);
            var format = Part(item.CandidateFormats, i);
            var line = new Compose((ref Html w) =>
            {
                w.Text(string.Join(" · ", new[] { year, format }.Where(part => part.Length > 0)));
                if (year.Length > 0 || format.Length > 0) w.Text(" · ");
                w.T("matches.anilist", ("number", number));
            });
            var use = new Compose((ref Html w) => PostButton.Write(ref w, MatchesUsePage.Start + id, "matches.use", ButtonKind.Quiet, null, false, ("anilist", number)));
            rows.Add(new ListRow(new Avatar(name) { Square = true, Image = Local(Part(item.CandidateImages, i)) }, new Compose((ref Html w) => w.Text(name)), line, use));
        }
        new RowList(rows).Write(ref h);
    }
}

/// <summary>The small dialog "Other AniList number" (from the title's ⋮): a get shows the field, its post goes to <see cref="MatchesUsePage"/>.</summary>
[Page(Start + "{id}", WorkPage.Permission, MaxBody = 1024)]
public sealed class MatchesOtherPage : Page
{
    public const string Start = "/works/matches/other/";

    private long _id;

    public override ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out _id) || _id <= 0) c.Fail(Error.NotFound("work_not_found", "No such title."));
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page)
    {
        var form = Form;
        page.Title("matches.other").AddDialog(new FormDialog<object>("matches.other", MatchesUsePage.Start + Number(_id), MatchesPage.Path, new object(), _ =>
        [
            new FormControl("anilist", "matches.other", form, ControlKind.Number, 9).Required(),
        ]) { SubmitKey = "matches.use", SubmitIcon = Ic.Check });
    }
}

/// <summary>The post door of "Use this entry" and "Other AniList number": the waiting match of the title is decided with that AniList entry, back to <see cref="MatchesPage"/>.</summary>
[Page(Start + "{id}", WorkPage.Permission, MaxBody = 1024, PostOnly = true)]
public sealed class MatchesUsePage(BaseSessionBridge bridge, ResolveIdentityReviewV1 resolve) : Page
{
    public const string Start = "/works/matches/use/";

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("work_not_found", "No such title."));
        if (!int.TryParse(form.Get("anilist")?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number <= 0) return PageResult.Fail(Error.Invalid("invalid", "The AniList number could not be read."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await resolve.ExecuteAsync<UpdateResult>(new IdentityReviewParametersV1(id), new ResolveIdentityReviewDataV1(number), c.Ct); }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("match_not_found", "No match of this title waits for a decision.")); }
        catch (DataValidationException) { return PageResult.Fail(Error.Invalid("invalid", "The AniList number could not be read.")); }
        return PageResult.Redirect(MatchesPage.Path, "matches.hint.used");
    }

    public override void Define(PageBody page) { }
}

/// <summary>The question before "No AniList entry": a get asks, a post records that the title has none (it is not tried again) and goes back to <see cref="MatchesPage"/>.</summary>
[Page(Start + "{id}", WorkPage.Permission, MaxBody = 1024)]
public sealed class MatchesNonePage(BaseSessionBridge bridge, ResolveIdentityReviewV1 resolve) : Page
{
    public const string Start = "/works/matches/none/";

    private long _id;

    public override ValueTask Load(PageContext c)
    {
        if (c.Request.Method != "POST" && (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out _id) || _id <= 0)) c.Fail(Error.NotFound("work_not_found", "No such title."));
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.NotFound("work_not_found", "No such title."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await resolve.ExecuteAsync<UpdateResult>(new IdentityReviewParametersV1(id), new ResolveIdentityReviewDataV1(null, true), c.Ct); }
        catch (KeyNotFoundException) { return PageResult.Fail(Error.NotFound("match_not_found", "No match of this title waits for a decision.")); }
        return PageResult.Redirect(MatchesPage.Path, "matches.hint.none");
    }

    public override void Define(PageBody page) =>
        page.Title("matches.none").AddDialog(new ConfirmDialog("matches.none_title", [new Muted("matches.none_text")], "matches.none", Start + Number(_id), MatchesPage.Path, icon: Ic.X, problem: Form.Problem));
}
