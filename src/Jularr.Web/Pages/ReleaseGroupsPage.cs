using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Service.Admin.Acquisition.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// The Release groups tab of Quality profiles (<c>/admin/profiles/groups</c>): the groups the searches found, with a rating each (good, bad, blocked, or none), a filter by rating with counts, 25 per page. One form, one save: the ratings that were changed
/// and a group to add are saved together (<see cref="RateReleaseGroupV1"/>, <see cref="AddReleaseGroupV1"/>); a profile names what a good or bad group is worth. Not built: the search box, the media-type filter and the order of the old page.
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 16384), Budget(Trips = 5)]
public sealed class ReleaseGroupsPage(BaseSessionBridge bridge, ReadReleaseGroupsV1 read, ReadReleaseGroupFiguresV1 readFigures, AddReleaseGroupV1 add, RateReleaseGroupV1 rate) : Page
{
    public const string Path = ProfileViews.Groups;
    private const int PageSize = 25;

    private static readonly (string Key, ReleaseGroupFilter? Filter)[] Filters =
        [("all", null), ("open", ReleaseGroupFilter.NotRated), ("good", ReleaseGroupFilter.Good), ("bad", ReleaseGroupFilter.Bad), ("blocked", ReleaseGroupFilter.Blocked)];

    private IReadOnlyList<ReleaseGroupDetailsV1> _groups = [];
    private ReleaseGroupFiguresV1? _figures;
    private string _filter = "all";
    private int _number = 1;

    internal static string Address(string filter, int page)
    {
        var query = string.Join('&', new[] { filter == "all" ? null : "filter=" + filter, page > 1 ? "page=" + page.ToString(CultureInfo.InvariantCulture) : null }.OfType<string>());
        return query.Length == 0 ? Path : Path + "?" + query;
    }

    private static string FilterOf(string? text) => Filters.Any(x => x.Key == text) ? text! : "all";

    public override async ValueTask Load(PageContext c)
    {
        _filter = FilterOf(c.Query("filter"));
        _number = Math.Clamp(c.QueryInt("page") ?? 1, 1, 1000);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        // without the Acquisition module there are no groups
        try
        {
            _groups = (await read.ExecuteAsync<PageResult<ReleaseGroupDetailsV1>>(new ReadReleaseGroupsParametersV1(null, _number, PageSize, Filters.First(x => x.Key == _filter).Filter), c.Ct)).Items;
            _figures = await readFigures.ExecuteAsync<ReleaseGroupFiguresV1>(new ReleaseGroupScopeParametersV1(), c.Ct);
        }
        catch (SecurityException) { _groups = []; }
    }

    // What the form posts: the groups shown (ids), each with the rating it had and the one chosen, and a new name. Only a changed rating is saved.
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var back = Address(FilterOf(c.Query("filter")), Math.Clamp(c.QueryInt("page") ?? 1, 1, 1000));
        var name = form.Get("new").Trim();
        if (name.Length > 64) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", new Dictionary<string, string> { ["new"] = "too_long" }));
        var changes = new List<(long Id, ReleaseGroupRating? Rating)>();
        foreach (var text in form.GetAll("ids").Distinct().Take(PageSize))
        {
            if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
            var was = form.Get("was" + text);
            var now = form.Get("r" + text);
            if (was == now) continue;
            if (now.Length > 0 && !(byte.TryParse(now, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && Enum.IsDefined((ReleaseGroupRating)value))) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
            changes.Add((id, now.Length == 0 ? null : (ReleaseGroupRating)byte.Parse(now, CultureInfo.InvariantCulture)));
        }

        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            foreach (var (id, rating) in changes) await rate.ExecuteAsync<UpdateResult>(new ReleaseGroupParametersV1(id), new RateReleaseGroupDataV1(rating), c.Ct);
            if (name.Length > 0) await add.ExecuteAsync<SavedReleaseGroupV1>(new SaveAcquisitionPolicyParametersV1(), new AddReleaseGroupDataV1(name), c.Ct);
        }
        catch (DataValidationException exception)
        {
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The groups could not be saved.", TextKey: "groups.err.save"));
        }
        catch (KeyNotFoundException) { return PageResult.Redirect(back, "groups.hint.gone"); }

        return PageResult.Redirect(back, "groups.hint.saved");
    }

    private int CountOf(string key) => _figures is not { } f ? 0 : key switch
    {
        "all" => f.GroupCount, "open" => f.NotRatedCount, "good" => f.GoodCount, "blocked" => f.BlockedCount, _ => Math.Max(0, f.GroupCount - f.GoodCount - f.NotRatedCount - f.BlockedCount),
    };

    public override void Define(PageBody page)
    {
        page.Title("profiles.title");
        page.Add(ProfileViews.Tabs(Path));
        page.Add(new FilterChips("groups.filters", [.. Filters.Select(x => new CountChip(Address(x.Key, 1), "groups.filter." + x.Key, CountOf(x.Key), x.Key == _filter))]));
        var children = new List<IComponent>
        {
            new Muted(new Say("groups.info")),
            new FormControl("new", "groups.f.new", Form, ControlKind.Text, 64, "").Hint("groups.f.new_hint"),
        };
        var rows = new List<IComponent>();
        var choices = new[] { new Choice("", "groups.rating.none"), new Choice("1", "groups.rating.good"), new Choice("2", "groups.rating.bad"), new Choice("3", "groups.rating.blocked") };
        foreach (var group in _groups)
        {
            var id = group.Id.ToString(CultureInfo.InvariantCulture);
            var was = group.ReleaseGroupRatingId is { } r ? ((byte)r).ToString(CultureInfo.InvariantCulture) : "";
            children.Add(new HiddenField("ids", id));
            children.Add(new HiddenField("was" + id, was));
            var seen = group.SeenCount == 0 ? "groups.unseen" : group.SeenCount == 1 ? "groups.seen_one" : "groups.seen";
            rows.Add(new ListRow(new Lead(Ic.Star, group.ReleaseGroupRatingId == ReleaseGroupRating.Good ? "accent" : null), new Text(group.Name), new Say(seen, ("count", DownloadViews.Number(group.SeenCount))),
                new FormSelect("r" + id, "groups.f.rating", Form, choices, was) { Dropdown = true, LabelInside = true }));
        }

        if (rows.Count > 0) children.Add(new Card(null, new RowList([.. rows])) { Flush = true }); else children.Add(new Muted(new Say("groups.empty")));
        children.Add(new ActionBar(null, null, new Button("common.save", ButtonKind.Primary)));
        page.Add(new Form(Address(_filter, _number), [.. children]));
        page.Add(new Pager(_groups.Count == PageSize ? Address(_filter, _number + 1) : null));
    }
}
