using Base.Ui;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Admin.Wanted.V1;
using Jularr.Backend.Data.Enums.Acquisition;

namespace Jularr.Web.Pages;

/// <summary>
/// One release as the results part shows it, whatever found it: a free search of the sources (<see cref="From"/>) or, later, a title's manual search (a second factory for <c>WantedReleaseCandidateV1</c> maps its fields into the same row).
/// <see cref="Id"/> names the release for the post doors; the backend looks it up again, nothing else of the row is trusted by a door. <see cref="WorkTitle"/> is the wanted title the name was recognised as; without one a grab only downloads.
/// </summary>
public sealed record ReleaseRow(string Id, string Title, string Source, long? SizeBytes, DateTime? PublishedAt, string? QualityKey, int? Seeders, int? Leechers, int? Grabs, string? WorkTitle, string? InfoUrl)
{
    public static ReleaseRow From(IndexerSearchReleaseV1 release, IndexerReleaseWorkV1? work) => new(release.ReleaseId, release.Title, release.IndexerName, release.SizeBytes, release.PublishedAt, release.QualityKey,
        release.ReleaseProtocolId == ReleaseProtocol.Torrent ? release.Seeders : null, release.ReleaseProtocolId == ReleaseProtocol.Torrent ? release.Leechers : null, release.Grabs,
        work?.WantedItemId is null ? null : work.Title, release.InfoUrl is { } url && IsWeb(url) ? url : null);

    /// <summary>A candidate of a title's manual search: it always has a title, so its grab imports. Its peers and grabs are not known to that search.</summary>
    public static ReleaseRow From(WantedReleaseCandidateV1 candidate, string workTitle) => new(candidate.CandidateId, candidate.Title, candidate.ConnectionName, candidate.SizeBytes, candidate.PublishedAt, candidate.QualityKey, null, null, null, workTitle, null);

    private static bool IsWeb(string url) => url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The results part shared by the Search page and (next) a title's manual search: the same columns (release, source, size, age, peers and grabs, quality, recognised title), the same filter (quality, kept in the address as <c>quality</c>) and the same
/// grab: ONE button per row, "Holen und importieren" when the name was recognised as a wanted title, else "Nur herunterladen", and the same grab from the floating dock for ticked rows. The page that uses it owns the address and the post door
/// (<paramref name="path"/>): the door reads field <c>do</c> = <c>grab</c> and the ids, and decides again on the server which of the two a release gets.
/// </summary>
public sealed class ReleaseResults(IReadOnlyList<ReleaseRow> rows, string path, string address, string? quality)
{
    public const string QualityField = "quality", GrabAction = "grab";

    /// <summary>The quality the person chose, only when one of the loaded rows has it (an address cannot invent a filter).</summary>
    public static string? QualityOf(string? value, IReadOnlyList<ReleaseRow> rows) => value is { Length: > 0 } && rows.Any(x => x.QualityKey == value) ? value : null;

    private IEnumerable<ReleaseRow> Shown => quality is null ? rows : rows.Where(x => x.QualityKey == quality);

    public int Count => Shown.Count();

    /// <summary>The filter menu of the bar: all qualities in the loaded rows; <paramref name="withQuality"/> gives the page's address with that quality (null: none).</summary>
    public Menu? QualityMenu(Func<string?, string> withQuality)
    {
        var all = rows.Select(x => x.QualityKey).Where(x => x is { Length: > 0 }).Distinct().Order().ToArray();
        if (all.Length == 0) return null;
        return new Menu("search.filter.quality", [MenuItem.Heading("search.filter.quality"), MenuItem.Link("search.all", withQuality(null), current: quality is null),
            .. all.Select(x => MenuItem.Link(null, withQuality(x), current: x == quality, text: x))]) { IconName = Ic.Sliders };
    }

    public ToolbarChip? QualityChip(Func<string?, string> withQuality) => quality is null ? null : new ToolbarChip("", withQuality(null), "search.chip.quality", [("name", quality)]);

    public TableSelection<ReleaseRow> Selection() => new(address, "id", static (ref Html h, ReleaseRow r) => h.Set(Attr.Value, r.Id), new BulkAction("search.grab_chosen", GrabAction, Ic.Down));

    public Table<ReleaseRow> Table(TableSelection<ReleaseRow> selection, IComponent head, IComponent? foot)
    {
        Column<ReleaseRow>[] columns =
        [
            new("search.col.release", static (ref Html h, ReleaseRow r) =>
            {
                if (r.InfoUrl is { } url) { h.Open(Tag.A); h.Set(Attr.Href, url); h.NewTab(); h.Text(r.Title); h.Close(Tag.A); } else h.Text(r.Title);
            }),
            new("search.col.work", static (ref Html h, ReleaseRow r) => h.Text(r.WorkTitle ?? "–")) { From = ColumnFrom.L },
            new("search.col.source", static (ref Html h, ReleaseRow r) => h.Text(r.Source)) { From = ColumnFrom.M },
            new("search.col.quality", static (ref Html h, ReleaseRow r) => h.Text(r.QualityKey ?? "–")) { Width = ColumnWidth.Narrow, From = ColumnFrom.L },
            new("search.col.size", static (ref Html h, ReleaseRow r) => h.Text(r.SizeBytes is { } size ? Fmt.Bytes(ref h, size) : "–")) { Width = ColumnWidth.Narrow, End = true, From = ColumnFrom.M },
            new("search.col.age", static (ref Html h, ReleaseRow r) =>
            {
                if (r.PublishedAt is { } at) h.Ago(new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc))); else h.Text("–");
            }) { Width = ColumnWidth.Medium, From = ColumnFrom.M },
            new("search.col.peers", static (ref Html h, ReleaseRow r) =>
                h.Text(r.Seeders is { } s ? s.ToString(System.Globalization.CultureInfo.InvariantCulture) + " / " + (r.Leechers ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture) : "–"))
                { Width = ColumnWidth.Narrow, End = true, From = ColumnFrom.L },
            new("search.col.grabs", static (ref Html h, ReleaseRow r) => h.Text(r.Grabs is { } n ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "–")) { Width = ColumnWidth.Narrow, End = true, From = ColumnFrom.Xl },
        ];
        var here = address;
        return new Table<ReleaseRow>([.. Shown], columns, "search.empty")
        {
            Explorer = true, Key = "release-results", Selection = selection, Head = head, KeepHeadWhenEmpty = true, ShowActionsOnPhone = true, Foot = foot,
            Empty = new EmptyState(Ic.Search, "search.empty", "search.empty_text"),
            Actions = (ref Html h, ReleaseRow r) => RowAction.Post(ref h, path + "?id=", r.Id, "", r.WorkTitle is null ? "search.grab_only" : "search.grab_import", Ic.Down, RowKind.Main, TableSelection<ReleaseRow>.ActionField, GrabAction, here),
        };
    }
}
