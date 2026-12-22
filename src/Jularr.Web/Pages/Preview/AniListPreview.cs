using Base.Core;
using Base.Ui;

namespace Jularr.Web.Pages.Preview;

/// <summary>
/// Preview (throwaway) of the own AniList area ("Meins" → AniList, only when the module is on and the person is connected): the person's AniList list per status as the lists
/// (Schaue ich, Geplant, Abgeschlossen, Pausiert, Abgebrochen, Wiederholt), the medium as a filter, the same bar and cards as the other "Meins" pages.
/// It reads only what the background sync stored (AniListEntries, ReadAniListEntriesV1): opening the page never calls AniList. Made-up states on real titles.
/// </summary>
[Page("/anilist", Base.Service.Permissions.Session)]
public sealed class AniListPreview : MineBase
{
    protected override string Path => "/anilist";
    protected override string TitleWord => "AniList";
    protected override bool KindFilter => true;
    protected override (string, string)[] Tabs => [("schaue", "preview.alist.current"), ("geplant", "preview.alist.planning"), ("fertig", "preview.alist.completed"), ("pausiert", "preview.alist.paused"), ("abgebrochen", "preview.alist.dropped"), ("wieder", "preview.alist.repeating")];
    protected override (string, string)[] Sorts => [("zuletzt", "preview.alist.sort_changed"), ("titel", "preview.sort.titel"), ("bewertung", "preview.sort.bewertung"), ("erscheinung", "preview.sort.erscheinung")];
    protected override IComparable SortKey(PreviewWork w) => Sort == "zuletzt" ? -w.Id : base.SortKey(w);
    private static readonly string[] Order = ["schaue", "geplant", "fertig", "schaue", "pausiert", "fertig", "abgebrochen", "geplant", "wieder"];
    private static string StatusOf(PreviewWork w) => Order[w.Id % Order.Length];
    protected override IEnumerable<PreviewWork> Source(string tab) => PreviewCatalog.Works.Where(w => w.Kind is "anime" or "manga" or "lightnovels" && StatusOf(w) == tab);

    public override void Define(PageBody page)
    {
        DiscoverBase.HereAddress = With("", null); DiscoverBase.Mixed = true;
        page.TitleOf(TitleWord);
        DiscoverBase.HiddenHead(page, TitleWord);
        page.Place(Path);
        Bar(page);
        // where the list comes from, in one quiet line: stored by the 5-minute sync, so the page costs AniList nothing
        page.Add(new Muted(new Text("Deine Liste von AniList · zuletzt abgeglichen vor 3 Min.")));
        if (Shown.Length == 0) { page.Add(new EmptyState(Ic.List, "preview.alist.empty", "preview.alist.empty_text")); return; }
        Titles(page, Shown);
    }
}
