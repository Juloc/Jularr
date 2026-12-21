using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// The work page, slice 1 (stage 2): the head of a title (cover, name, year, kind, figures, "View" to the user's details page), the row of tabs and the Content tab, read-only: one fold card per season (series) or one for the volumes or tracks,
/// each with a table of its units. One frame for every media type. Files, History and Metadata still lead to the old host's work page, Markers to its markers page. Data: <see cref="ReadWorkManagementV1"/> as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// </summary>
// one management read is several statements (facts, units, files, tracks, and editions or platforms for books and games)
[Budget(Calls = 1, Trips = 8)]
[Page(Path + "{id}", Permission)]
public sealed class WorkPage(BaseSessionBridge bridge, ReadWorkManagementV1 read) : Page
{
    public const string Path = "/works/";

    /// <summary>Only the base administrator (no other role names it); the backend then checks its own right for the mapped account.</summary>
    public const string Permission = "works.read";

    private WorkManagementV1? _work;

    public override async ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) { c.Fail(Error.NotFound("work_not_found", "No such title.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _work = await read.ExecuteAsync<WorkManagementV1>(new WorkParametersV1(id), c.Ct); }
        catch (KeyNotFoundException) { c.Fail(Error.NotFound("work_not_found", "No such title.")); }
    }

    public override void Define(PageBody page)
    {
        if (_work is not { } work) { page.Title("work.title"); return; }
        var id = work.Id.ToString(CultureInfo.InvariantCulture);
        page.TitleOf(work.CanonicalTitle);
        page.Action(new LinkButton("/Details/" + id, "work.view", ButtonKind.Primary) { IconName = Ic.Eye });
        page.Add(Head(work));
        page.Add(new Tabs("work.tabs",
            new NavLink(Path + id, "work.tab.content", true),
            new NavLink(OldTab(id, "Files"), "work.tab.files"),
            new NavLink(OldTab(id, "History"), "work.tab.history"),
            new NavLink("/Admin/Works/" + id + "/Markers", "work.tab.markers"),
            new NavLink(OldTab(id, "Metadata"), "work.tab.metadata")));
        foreach (var group in Groups(work)) page.Add(group);
        if (work.Units.Count == 0) page.Add(new EmptyState(Ic.Inbox, "work.no_units", "work.no_units_text"));
    }

    /// <summary>The tab of the old host's work page (its query value is the tab's name).</summary>
    internal static string OldTab(string id, string tab) => "/Admin/Works/" + id + "?Tab=" + tab;

    // ---- the head: cover, name and year, kind, and the figures ----

    private static IComponent Head(WorkManagementV1 work) => new Compose((ref Html h) =>
    {
        var figures = new List<NumberBox>();
        if (work.MediaTypeId == MediaType.Series)
        {
            figures.Add(new NumberBox(Ic.Folder, (int)work.SeasonCount, "work.figure.seasons"));
            figures.Add(new NumberBox(Ic.Video, (int)work.EpisodeCount, "work.figure.episodes"));
        }
        else if (work.Units.Count > 0) figures.Add(new NumberBox(Ic.List, work.Units.Count, "work.figure.units"));
        figures.Add(new NumberBox(Ic.Disk, Fmt.Bytes(ref h, work.OnDiskBytes), "work.figure.on_disk"));
        figures.Add(new NumberBox(Ic.Alert, (int)work.MissingCount, "work.figure.missing"));
        // a cover is shown only from this host's own address (the page's images are 'self' only)
        var cover = new Avatar(work.CanonicalTitle) { Size = AvatarSize.Head, Square = true, Image = work.PosterUrl is { } url && url.StartsWith("/api/v1/covers/", StringComparison.Ordinal) ? url : null };
        var head = new Compose((ref Html w) =>
        {
            cover.Write(ref w);
            w.Text(" " + work.CanonicalTitle + (work.ReleaseYear is { } year ? " (" + year.ToString(CultureInfo.InvariantCulture) + ")" : ""));
        });
        new HeroCard(head, new NumberStrip("work.figures", [.. figures])) { Mark = Badge.Neutral(KindKey(work.MediaTypeId)) }.Write(ref h);
    });

    internal static string KindKey(MediaType type) => type switch
    {
        MediaType.Movie => "work.kind.movie", MediaType.Series => "work.kind.series", MediaType.Book => "work.kind.book", MediaType.Music => "work.kind.music", _ => "work.kind.game",
    };

    // ---- the content: one fold card per group of units ----

    private sealed record Row(WorkManagementUnitV1 Unit, WorkManagementFileV1? File);

    private static IEnumerable<IComponent> Groups(WorkManagementV1 work)
    {
        // the file of a unit: the best present one (met, upgrade wanted, unknown, not allowed), then the largest
        static int Rank(FileQualityGrade grade) => grade switch { FileQualityGrade.Met => 0, FileQualityGrade.Upgrade => 1, FileQualityGrade.Unknown => 2, _ => 3 };
        var files = work.Files.Where(file => !file.IsMissing).ToArray();
        Row RowOf(WorkManagementUnitV1 unit) => new(unit, files.Where(file => file.WorkUnitIds.Contains(unit.Id)).OrderBy(file => Rank(file.FileQualityGradeId)).ThenByDescending(file => file.SizeBytes).FirstOrDefault());

        if (work.MediaTypeId == MediaType.Series)
        {
            var episodes = work.Units.Where(unit => unit.WorkUnitTypeId == WorkUnitType.Episode && unit.ParentWorkUnitId is not null).ToLookup(unit => unit.ParentWorkUnitId!.Value);
            var first = true;
            foreach (var season in work.Units.Where(unit => unit.WorkUnitTypeId == WorkUnitType.Season))
            {
                yield return Group(season.Number == 0 ? null : season.Number, "work.group.specials", "work.group.season", [.. episodes[season.Id].OrderBy(unit => unit.Number).Select(RowOf)], files, first);
                first = false;
            }
        }
        else
        {
            var units = work.Units.Where(unit => unit.WorkUnitTypeId is WorkUnitType.Volume or WorkUnitType.Track).OrderBy(unit => unit.Number).Select(RowOf).ToArray();
            if (units.Length > 0) yield return Group(null, work.MediaTypeId == MediaType.Music ? "work.group.tracks" : "work.group.volumes", "", units, files, true);
        }
    }

    private static IComponent Group(decimal? number, string plainKey, string numberedKey, Row[] rows, WorkManagementFileV1[] files, bool open) => new Compose((ref Html h) =>
    {
        var counted = rows.Where(row => row.Unit.WorkUnitStatusId != WorkUnitStatus.Unaired).ToArray();
        var done = counted.Count(row => row.Unit.WorkUnitStatusId == WorkUnitStatus.Present);
        var ids = rows.Select(row => row.Unit.Id).ToHashSet();
        var size = files.Where(file => file.WorkUnitIds.Any(ids.Contains)).Sum(file => file.SizeBytes);
        var name = number is { } n ? h.Plain(numberedKey).Replace("{0}", Num(n), StringComparison.Ordinal) : h.Plain(plainKey);
        var values = new Compose((ref Html w) => w.T("work.group.values", ("done", Num(done)), ("total", Num(counted.Length)), ("size", Fmt.Bytes(ref w, size))));
        new FoldCard(plainKey, new Table<Row>(rows, Columns, "work.no_units") { LabelKey = "work.units" }) { TitleText = name, Values = values, Open = open }.Write(ref h);
    });

    private static string Num(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    private static string Num(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static readonly Column<Row>[] Columns =
    [
        // the first column is a phone row's title: number and name together ("3 · The Letter"), so the number stays visible without leading
        new("work.col.title", static (ref Html h, Row r) => h.Text(Num(r.Unit.Number) + " · " + (r.Unit.Title ?? "–"))),
        new("work.col.aired", static (ref Html h, Row r) => { if (r.Unit.ReleasedOn is { } day) h.ShortDate(day); else h.Text("–"); }) { Width = ColumnWidth.Medium, From = ColumnFrom.M },
        new("work.col.monitored", static (ref Html h, Row r) => (r.Unit.IsMonitored ? Badge.Ok("work.monitored.yes") : Badge.No("work.monitored.no")).Write(ref h)) { Width = ColumnWidth.Narrow, From = ColumnFrom.L },
        new("work.col.audio", static (ref Html h, Row r) => h.Text(Codes(r.File?.AudioLanguages))) { Width = ColumnWidth.Narrow, From = ColumnFrom.L },
        new("work.col.subtitles", static (ref Html h, Row r) => h.Text(Codes(r.File?.SubtitleLanguages))) { Width = ColumnWidth.Narrow, From = ColumnFrom.L },
        new("work.col.size", static (ref Html h, Row r) => h.Text(r.File is { } file ? Fmt.Bytes(ref h, file.SizeBytes) : "–")) { Width = ColumnWidth.Narrow, End = true, From = ColumnFrom.M },
        new("work.col.status", static (ref Html h, Row r) => Status(r.Unit.WorkUnitStatusId).Write(ref h)) { State = true },
        new("work.col.quality", static (ref Html h, Row r) => Quality(r.File).Write(ref h)) { Width = ColumnWidth.Medium, From = ColumnFrom.M },
    ];

    private static string Codes(string[]? codes) => codes is { Length: > 0 } ? string.Join(", ", codes.Select(code => code.ToUpperInvariant()).Distinct()) : "–";

    private static StateChip Status(WorkUnitStatus status) => status switch
    {
        WorkUnitStatus.Present => new("work.status.present", "ok"),
        WorkUnitStatus.Missing => new("work.status.missing", "fail"),
        WorkUnitStatus.Downloading => new("work.status.downloading", "wait"),
        WorkUnitStatus.Unaired => new("work.status.unaired", "paused"),
        _ => new("work.status.not_monitored", "paused"),
    };

    // quality: met is green, an upgrade wanted amber with an arrow, not allowed red; the words stay (colour is never the only signal)
    private static IComponent Quality(WorkManagementFileV1? file) => file?.QualityKey is not { } key ? new Text("–") : Badge.OfText(key + (file.FileQualityGradeId == FileQualityGrade.Upgrade ? " ↑" : ""),
        file.FileQualityGradeId switch { FileQualityGrade.Met => BadgeKind.Ok, FileQualityGrade.Upgrade => BadgeKind.Gone, FileQualityGrade.NotAllowed => BadgeKind.Danger, _ => BadgeKind.Neutral });
}
