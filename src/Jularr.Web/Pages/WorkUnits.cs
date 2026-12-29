using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Admin.Wanted.V1;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Admin.Wanted.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>The content of a title for an administrator: one folding card per season (or one with the volumes or tracks), each with a table of its units, their files and what can be done with them. Only the open season comes with the page
/// (a long series has hundreds of episodes), another one when it is opened (<see cref="WorkSeasonPart"/>).</summary>
internal sealed class WorkUnits(WorkManagementV1 work, long? wantedId, TextSet texts)
{
    private readonly ILookup<long, WorkManagementFileV1> _files = work.Files.Where(file => !file.IsMissing).SelectMany(file => file.WorkUnitIds.Select(unit => (unit, file))).ToLookup(x => x.unit, x => x.file);

    private sealed record Row(WorkManagementUnitV1 Unit, WorkManagementFileV1? File);

    // so many rows at once; the next ones come while one scrolls (a season of an anime can have a thousand)
    private const int Step = 50;
    internal const string AfterField = "after";

    /// <summary>The folding cards; the one of the season <paramref name="open"/> is unfolded, else the first, from its row <paramref name="after"/> on.</summary>
    public IEnumerable<IComponent> Groups(long open, int after = 0)
    {
        if (work.MediaTypeId == MediaType.Series)
        {
            var seasons = work.Units.Where(unit => unit.WorkUnitTypeId == WorkUnitType.Season).ToArray();
            var openId = seasons.Any(season => season.Id == open) ? open : seasons.FirstOrDefault()?.Id ?? 0;
            foreach (var season in seasons) yield return SeasonCard(season, season.Id == openId, after);
        }
        else if (Rows(work.Units.Where(unit => unit.WorkUnitTypeId is WorkUnitType.Volume or WorkUnitType.Track)) is { Length: > 0 } rows)
        {
            yield return new FoldCard(work.MediaTypeId == MediaType.Music ? "work.group.tracks" : "work.group.volumes", Table(rows, 0, after)) { Open = true, Flush = true, Middle = true, Values = SizeOf(rows), Sub = Standing(rows) };
        }
    }

    /// <summary>The table of one season; null when the title has no such season.</summary>
    public IComponent? Season(long id) => work.Units.Any(unit => unit.Id == id && unit.WorkUnitTypeId == WorkUnitType.Season) ? Table(Episodes(id), id) : null;

    private Row[] Episodes(long season) => Rows(work.Units.Where(unit => unit.WorkUnitTypeId == WorkUnitType.Episode && unit.ParentWorkUnitId == season));

    private Row[] Rows(IEnumerable<WorkManagementUnitV1> units)
    {
        // the file of a unit: the best present one (met, upgrade wanted, unknown, not allowed), then the largest
        static int Rank(FileQualityGrade grade) => grade switch { FileQualityGrade.Met => 0, FileQualityGrade.Upgrade => 1, FileQualityGrade.Unknown => 2, _ => 3 };
        return [.. (work.MediaTypeId == MediaType.Series ? units.OrderByDescending(unit => unit.Number) : units.OrderBy(unit => unit.Number)).Select(unit => new Row(unit, _files[unit.Id].OrderBy(file => Rank(file.FileQualityGradeId)).ThenByDescending(file => file.SizeBytes).FirstOrDefault()))];
    }

    // the head says what matters without opening it: watched or not, how much is there, what is missing, how large it is, and the ways to get the rest
    private FoldCard SeasonCard(WorkManagementUnitV1 season, bool open, int after)
    {
        var rows = Episodes(season.Id);
        var id = WorkActions.Id(season.Id);
        return new FoldCard("work.group.specials", open ? [Table(rows, season.Id, after)] : [])
        {
            TitleText = season.Number == 0 ? null : MediaCards.Fill(texts, "work.group.season", Num(season.Number)), Open = open, Flush = true, Middle = true,
            Lead = wantedId is null ? null : new PostSwitch(WorkActions.MonitorStart(work.Id) + id, season.IsMonitored, "work.col.monitored"),
            Sub = Standing(rows), Values = SizeOf(rows), Actions = SeasonActions(season, rows),
            Later = open ? null : (WorkSeasonPart.Start(work.Id) + id, WorkActions.Back(work.Id, season.Id), "work.season_open"),
        };
    }

    // how large the files are together (a file with two episodes counts once)
    private Compose? SizeOf(Row[] rows) => rows.SelectMany(row => _files[row.Unit.Id]).Distinct().Sum(file => file.SizeBytes) is > 0 and var size ? new Compose((ref Html h) => h.Text(Fmt.Bytes(ref h, size))) : null;

    private Compose Table(Row[] rows, long season, int after = 0)
    {
        var here = WorkActions.Back(work.Id, season);
        var shown = after + Step < rows.Length ? rows[Math.Min(after, rows.Length)..(after + Step)] : rows[Math.Min(after, rows.Length)..];
        var table = new Table<Row>(shown, wantedId is null ? Columns : ColumnsWithSwitch, "work.no_units")
        {
            LabelKey = "work.units", ShowActionsOnPhone = true, Actions = (ref Html h, Row row) => RowActions(ref h, row, here), RowMenu = RowMenu(),
            Active = wantedId is null ? null : TableActive<Row>.ByKey("work.col.monitored", static r => r.Unit.IsMonitored, static r => WorkActions.Id(r.Unit.Id), WorkActions.MonitorStart(work.Id), "", here) with
            { Leads = true, Has = static r => r.Unit.WorkUnitTypeId is WorkUnitType.Episode or WorkUnitType.Volume },
        };
        // the pager stands right after its table: it takes the next rows from the next page while one scrolls, without script it is a link there
        var next = new Pager(after + Step < rows.Length ? here + (season > 0 ? "&" : "?") + AfterField + "=" + Num(after + Step) : null);
        return new Compose((ref Html h) => { table.Write(ref h); next.Write(ref h); });
    }

    // how many are there of what has come out, and what is missing, loading or still to come
    private IComponent[] Standing(Row[] rows)
    {
        int Count(WorkUnitStatus status) => rows.Count(row => row.Unit.WorkUnitStatusId == status);
        var (done, out_) = (Count(WorkUnitStatus.Present), rows.Length - Count(WorkUnitStatus.Unaired));
        var parts = new List<IComponent>(4) { new Meter(done, Math.Max(out_, 1)) { Inline = true, InlineSize = MeterSize.Short, LabelKey = "work.units", Text = MediaCards.Fill(texts, "work.group.values", done, out_), Tone = done == out_ ? "ok" : "warn" } };
        void Say(WorkUnitStatus status, MediaAvailability sign, string key) { if (Count(status) is > 0 and var n) parts.Add(new MediaNote(sign, MediaCards.Fill(texts, key + (n == 1 ? ".one" : ".other"), n))); }
        Say(WorkUnitStatus.Missing, MediaAvailability.Missing, "work.sum.missing");
        Say(WorkUnitStatus.Downloading, MediaAvailability.Downloading, "work.sum.loading");
        Say(WorkUnitStatus.Unaired, MediaAvailability.Upcoming, "work.sum.coming");
        return [.. parts];
    }

    // the ways of a season, in its head: let search, choose oneself, delete its files (asks first)
    private IComponent[] SeasonActions(WorkManagementUnitV1 season, Row[] rows)
    {
        if (wantedId is null) return [];
        var id = WorkActions.Id(season.Id);
        var keys = new List<IComponent>(3);
        if (WorkActions.Whole(season.Number) is not null)
        {
            keys.Add(new PostButton(WorkActions.SearchStart(work.Id) + id, "work.search") { Kind = ButtonKind.Neutral, IconName = Ic.Search, Mini = true, PhoneRound = true });
            keys.Add(new LinkButton(ManualSearchPage.AddressOf(wantedId.Value, season.Id), "work.search_manual", ButtonKind.Neutral) { IconName = Ic.User, Mini = true, PhoneRound = true });
        }

        if (rows.Any(row => row.File is not null)) keys.Add(new LinkButton(WorkActions.DeleteStart(work.Id) + id, "work.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash, IconOnly = true, Dialog = true });
        return [.. keys];
    }

    // an episode and the volume of a manga are searched by themselves, the rest with the whole title
    private bool Searchable(Row row) => wantedId is not null && WorkActions.Whole(row.Unit.Number) is not null
        && (row.Unit.WorkUnitTypeId == WorkUnitType.Episode || row.Unit.WorkUnitTypeId == WorkUnitType.Volume && work.MediaSubtypeId == MediaSubtype.Manga);

    // the ways of an episode stand in its row; on a phone deleting is in the menu (the ⋯, a long press), which every row has at the right click too
    private void RowActions(ref Html h, Row row, string here)
    {
        var id = WorkActions.Id(row.Unit.Id);
        if (Searchable(row))
        {
            RowAction.Post(ref h, WorkActions.SearchStart(work.Id), id, "", "work.search", Ic.Search, RowKind.Quiet, "do", "search", here);
            RowAction.Link(ref h, ManualSearchPage.StartOf(wantedId!.Value), id, "", "work.search_manual", Ic.User);
        }

        if (Deletable(row)) RowAction.Link(ref h, WorkActions.DeleteStart(work.Id), id, "", "work.delete", Ic.Trash, RowKind.WideDanger, dialog: true); else RowAction.Gap(ref h);
    }

    private static bool Deletable(Row row) => row.File is not null && row.Unit.WorkUnitTypeId is WorkUnitType.Episode or WorkUnitType.Volume;

    private TableMenu<Row> RowMenu()
    {
        const string search = "search", file = "file", mark = TableMenu<Row>.IdMark;
        return TableMenu<Row>.ByKey(static row => WorkActions.Id(row.Unit.Id),
            MenuItem.Post("work.search", WorkActions.SearchStart(work.Id) + mark, Ic.Search, false, ("next", TableMenu<Row>.HereMark)).Only(search),
            MenuItem.Link("work.search_manual", ManualSearchPage.StartOf(wantedId ?? 0) + mark, Ic.User).Only(search),
            MenuItem.Link("work.delete", WorkActions.DeleteStart(work.Id) + mark, Ic.Trash, danger: true).Only(file))
            with { PhoneOnly = true, Flags = row => (Searchable(row) ? search : "") + (Deletable(row) ? " " + file : "") };
    }

    private static string Num(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    private static string Num(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static readonly Column<Row>[] Columns =
    [
        // the first column is a phone row's title: number and name together ("3 · The Letter"), so the number stays visible without leading; one without a name says what it is ("Folge 3")
        new("work.col.title", static (ref Html h, Row r) => h.Text(r.Unit.Title is { Length: > 0 } name ? Num(r.Unit.Number) + " · " + name
            : r.Unit.WorkUnitTypeId == WorkUnitType.Episode ? MediaCards.Fill(h.Texts, "title.unit.episode", Num(r.Unit.Number)) : MediaCards.UnitText(h.Texts, r.Unit.WorkUnitTypeId, r.Unit.Number, null) ?? Num(r.Unit.Number))),
        new("work.col.aired", static (ref Html h, Row r) => { if (r.Unit.ReleasedOn is { } day) h.ShortDate(day); else h.Text("–"); }) { Width = ColumnWidth.Medium, From = ColumnFrom.M, PhoneHide = true },
        new("work.col.monitored", static (ref Html h, Row r) => (r.Unit.IsMonitored ? Badge.Ok("work.monitored.yes") : Badge.No("work.monitored.no")).Write(ref h)) { Width = ColumnWidth.Narrow, From = ColumnFrom.L },
        new("work.col.audio", static (ref Html h, Row r) => Flags(ref h, r.File?.AudioLanguages, true)) { Width = ColumnWidth.Narrow, From = ColumnFrom.L, PhoneOrder = 2 },
        new("work.col.subtitles", static (ref Html h, Row r) => Flags(ref h, r.File?.SubtitleLanguages, false)) { Width = ColumnWidth.Narrow, From = ColumnFrom.L, PhoneHide = true },
        // the size of the file with its bar, or where the unit stands while there is none
        new("work.col.file", static (ref Html h, Row r) =>
        {
            if (r.Unit.WorkUnitStatusId == WorkUnitStatus.Present && r.File is { } file) SizeBar(ref h, file); else Status(ref h, r.Unit);
        }) { Width = ColumnWidth.Wide, PhoneOrder = 1 },
        new("work.col.rate", static (ref Html h, Row r) => { if (r.File is { MegabytesPerMinute: { } rate }) h.Text(Math.Round(rate).ToString(CultureInfo.InvariantCulture) + " MB/min"); }) { Width = ColumnWidth.Narrow, From = ColumnFrom.L, PhoneHide = true },
        new("work.col.quality", static (ref Html h, Row r) => Quality(ref h, r.File)) { Width = ColumnWidth.Medium, From = ColumnFrom.M, PhoneHide = true },
    ];

    // with the switch column the "Monitored" badge column is not needed
    private static readonly Column<Row>[] ColumnsWithSwitch = [.. Columns.Where(static column => column.HeaderKey != "work.col.monitored")];

    // at most three flags; a language without a flag of its own is written as its code by the part
    private static void Flags(ref Html h, string[]? codes, bool audio)
    {
        var known = (codes ?? []).Select(code => LanguageLabel.TwoLetter(code) ?? code).Where(code => code.Length > 0).Distinct().Take(3).Select(code => new LanguageFlag(code, audio)).ToArray();
        if (known.Length > 0) new LanguageFlags(known).Write(ref h);
    }

    /// <summary>A bar as long as this many megabytes a minute is full: large for an episode or a film from the web.</summary>
    private const double FullBar = 80;

    // the size of a file with a bar of its megabytes a minute: green fits the profile, amber is small, red is too large; the number stands in the column beside it
    private static void SizeBar(ref Html h, WorkManagementFileV1 file)
    {
        var size = Fmt.Bytes(ref h, file.SizeBytes);
        if (file.MegabytesPerMinute is not { } rate) { h.Text(size); return; }
        new Meter((double)Math.Min(rate, (decimal)FullBar), FullBar) { Inline = true, InlineSize = MeterSize.Short, LabelKey = "work.col.file", Text = size, Tone = file.FileSizeGradeId switch { FileSizeGrade.Good => "ok", FileSizeGrade.Small => "warn", FileSizeGrade.Large => "danger", _ => "" } }.Write(ref h);
    }

    // where a unit without a file stands, with the sign the state has on every cover
    private static void Status(ref Html h, WorkManagementUnitV1 unit)
    {
        switch (unit.WorkUnitStatusId)
        {
            case WorkUnitStatus.Missing: new MediaNote(MediaAvailability.Missing, h.Plain("work.status.missing")).Write(ref h); break;
            case WorkUnitStatus.Downloading: new MediaNote(MediaAvailability.Downloading, h.Plain("work.status.downloading")).Write(ref h); break;
            case WorkUnitStatus.Unaired: new MediaNote(MediaAvailability.Upcoming, h.Plain("work.status.unaired")).Write(ref h); break;
            default: new Muted("work.status.not_monitored") { Inline = true }.Write(ref h); break;
        }
    }

    // the quality in plain words: an upgrade is still wanted with an arrow, one that the profile does not allow in red
    private static void Quality(ref Html h, WorkManagementFileV1? file)
    {
        if (file?.QualityKey is not { } key) return;
        if (file.FileQualityGradeId == FileQualityGrade.NotAllowed) new LateText(null, key).Write(ref h);
        else h.Text(file.FileQualityGradeId == FileQualityGrade.Upgrade ? key + " ↑" : key);
    }
}

/// <summary>The table of one season of <see cref="WorkPage"/>, asked for when its card is opened.</summary>
[Budget(Calls = 2, Trips = 10)]
[Part("/works/{id}/season/{unit}", WorkPage.Permission)]
public sealed class WorkSeasonPart(BaseSessionBridge bridge, ReadWorkManagementV1 read, TextCatalog catalog) : Part
{
    private IComponent? _table;

    internal static string Start(long work) => WorkPage.Path + WorkActions.Id(work) + "/season/";

    public override async ValueTask Load(PageContext c)
    {
        if (!WorkActions.TryIds(c, out var id, out var season)) { c.Fail(Error.NotFound("work_not_found", "No such title.")); return; }
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            var work = await read.ExecuteAsync<WorkManagementV1>(new WorkParametersV1(id), c.Ct);
            _table = new WorkUnits(work, work.WantedItemId, catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage)).Season(season);
        }
        catch (KeyNotFoundException) { _table = null; }
        if (_table is null) c.Fail(Error.NotFound("work_not_found", "No such season."));
    }

    public override IComponent Define() => _table!;
}
