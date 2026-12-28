using System.Globalization;
using Base.Ui;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// A manga or a light novel, one clear way (base's <see cref="VolumeShelf"/>): its volumes as covers or as rows; a press opens a volume in place and shows its keys and its chapters under it, with the place the person is at. The volume they are in is open when the page opens. Chapters that
/// belong to no volume yet stand in a group of their own under the volumes; a title that has only chapters shows them alone.
/// </summary>
internal static class TitleVolumes
{
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    private static WorkUnitItemV1[] Volumes(TitleBody t) => [.. t.Known.Units.Where(x => x.WorkUnitTypeId == WorkUnitType.Volume)];

    private static WorkUnitItemV1[] ChaptersOf(TitleBody t, decimal? volume) => [.. t.Known.Units.Where(x => x.WorkUnitTypeId == WorkUnitType.Chapter && x.ParentUnitNumber == volume)];

    private static string Name(TitleBody t, WorkUnitItemV1 volume) => MediaCards.UnitText(t.Texts, WorkUnitType.Volume, volume.Number, null)!;

    /// <summary>The volume the person is in: the one that was begun, or holds the chapter they are at, else the first that is not finished after the last finished one; null when everything is read or nothing is here.</summary>
    internal static WorkUnitItemV1? Current(IReadOnlyList<WorkUnitItemV1> volumes, IReadOnlyList<WorkUnitItemV1> chapters)
    {
        static bool Begun(WorkUnitItemV1 x) => !x.IsCompleted && (x.Progression is > 0 || x.ResumePositionMs is > 0);
        if (volumes.FirstOrDefault(Begun) is { } begun) return begun;
        if (chapters.FirstOrDefault(Begun)?.ParentUnitNumber is { } inside && volumes.FirstOrDefault(x => x.Number == inside) is { } holds) return holds;
        var last = -1;
        for (var i = 0; i < volumes.Count; i++) if (volumes[i].IsCompleted) last = i;
        return volumes.Skip(last + 1).FirstOrDefault(x => !x.IsCompleted && !x.IsUpcoming);
    }

    private static int? Percent(TitleBody t, WorkUnitItemV1 volume)
    {
        if (volume.IsCompleted) return null;
        if (volume.Progression is > 0 and { } share) return (int)Math.Clamp(Math.Round(share * 100, MidpointRounding.AwayFromZero), 1, 100);
        var chapters = ChaptersOf(t, volume.Number);
        var read = chapters.Sum(x => x.IsCompleted ? 1m : x.Progression ?? 0);
        return chapters.Length == 0 || read == 0 ? null : (int)Math.Clamp(Math.Round(read * 100 / chapters.Length), 1, 100);
    }

    private static string? ReadHref(WorkUnitItemV1 unit) => unit.MediaAssetId is not { } asset ? null : unit.MediaAssetTypeId is MediaAssetType.Ebook or MediaAssetType.Comic
        ? ReaderPage.AddressOf(asset) : "/Player/" + asset.ToString(Plain);

    private static string State(TitleBody t, WorkUnitItemV1 x) => MediaCards.Plain(t.Texts, x.IsUpcoming ? "title.unit.upcoming" : x.MediaStateTypeId == MediaStateType.Requested ? "title.unit.searching" : "title.unit.missing");

    /// <summary>The next volumes on the overview: up to three cards one can take, from the volume the person is in on.</summary>
    public static PanelPart? Next(TitleBody t)
    {
        var volumes = Volumes(t);
        if (volumes.Length == 0) return null;
        var current = Current(volumes, [.. t.Known.Units.Where(x => x.WorkUnitTypeId == WorkUnitType.Chapter)]);
        var from = Math.Clamp(current is null ? volumes.Length : Array.IndexOf(volumes, current), 0, Math.Max(0, volumes.Length - 3));
        var begun = t.Work.ProgressStateId == ProgressStateType.InProgress;
        return new PanelPart(begun ? "title.read_on_plain" : "title.first_volumes", new TakeGrid([.. volumes.Skip(from).Take(3).Select(x => Card(t, x, begun && x == current))])) { MoreHref = t.Href(TitleBody.Units), MoreKey = "title.volumes_all" };
    }

    private static TakeCard Card(TitleBody t, WorkUnitItemV1 x, bool current)
    {
        var chapters = ChaptersOf(t, x.Number); var percent = Percent(t, x); var href = ReadHref(x);
        var lines = new List<(string, IComponent)>(3);
        if (chapters.Length > 0) lines.Add((Ic.List, new Text(MediaCards.Fill(t.Texts, "title.chapters_from_to", TitleUnits.Number(chapters[0].Number), TitleUnits.Number(chapters[^1].Number)))));
        if (x.ReleasedOn is { } day) lines.Add((Ic.Calendar, new Text(t.Day(day))));
        return new TakeCard(Name(t, x))
        {
            Image = MediaCards.Image(x.ImageUrl ?? t.Work.PosterUrl, 500), Sources = MediaCards.Sources(x.ImageUrl ?? t.Work.PosterUrl, 500), KindIcon = MediaCards.KindIcon(t.Work.MediaTypeId, t.Work.MediaSubtypeId), Current = current,
            Sub = string.IsNullOrWhiteSpace(x.Title) ? null : new Text(x.Title), Lines = [.. lines],
            Availability = href is not null ? MediaAvailability.Have : x.IsUpcoming ? MediaAvailability.Upcoming : x.MediaStateTypeId == MediaStateType.Requested ? MediaAvailability.Searching : MediaAvailability.Missing,
            Progress = percent, ProgressText = percent is { } p ? MediaCards.Fill(t.Texts, "title.read_percent", p) : null,
            Key = href is null ? new LinkButton(t.Href(TitleBody.Units, x.Number), "title.volume.look", ButtonKind.Neutral) { IconName = Ic.Eye } : new LinkButton(href, percent is null ? "title.read" : "title.read_on_plain", current ? ButtonKind.Primary : ButtonKind.Neutral) { IconName = Ic.Book },
        };
    }

    /// <summary>The tab: the switch of the view, the volumes with the open one, the chapters without a volume.</summary>
    public static IComponent[] Shelf(TitleBody t)
    {
        var volumes = Volumes(t); var loose = ChaptersOf(t, null);
        var parts = new List<IComponent>(2);
        if (volumes.Length > 0)
        {
            var current = Current(volumes, [.. t.Known.Units.Where(x => x.WorkUnitTypeId == WorkUnitType.Chapter)]);
            var open = t.OpenVolume is { } asked ? volumes.FirstOrDefault(x => x.Number == asked)?.Number : current?.Number;
            var view = new Capsule("title.view", new NavLink(t.Href(list: false), "title.view.tiles", !t.List, "grid"), new NavLink(t.Href(list: true), "title.view.list", t.List, Ic.List));
            var done = volumes.Count(x => x.IsCompleted);
            parts.Add(new PanelPart("title.tab.volumes", new VolumeShelf([.. volumes.Select((x, at) => Volume(t, x, x.Number == open, x == current, at == 0))]) { List = t.List, Size = t.Size }) { Side = view, Note = MediaCards.Fill(t.Texts, "title.volumes_read", done, volumes.Length) });
        }
        if (loose.Length > 0) parts.Add(new PanelPart(volumes.Length > 0 ? "title.chapters_loose" : "title.tab.chapters", Rows(t, loose, null, null)) { Note = volumes.Length > 0 ? MediaCards.Plain(t.Texts, "title.chapters_loose_note") : null });
        return parts.Count == 0 ? [new EmptyState(Ic.Book, "title.no_units") { Compact = true }] : [.. parts];
    }

    private static Volume Volume(TitleBody t, WorkUnitItemV1 x, bool open, bool current, bool first)
    {
        var chapters = ChaptersOf(t, x.Number); var href = ReadHref(x); var percent = Percent(t, x);
        var count = chapters.Length == 0 ? null : chapters.Length == 1 ? MediaCards.Plain(t.Texts, "title.chapter_one") : MediaCards.Fill(t.Texts, "title.chapter_count", chapters.Length);
        return new Volume(Name(t, x), t.Href(volume: open ? -1 : x.Number))
        {
            Id = "v" + x.Id.ToString(Plain), Title = string.IsNullOrWhiteSpace(x.Title) ? null : x.Title, Image = MediaCards.Image(x.ImageUrl ?? t.Work.PosterUrl, 500), Sources = MediaCards.Sources(x.ImageUrl ?? t.Work.PosterUrl, 500),
            State = x.IsCompleted ? EpisodeState.Seen : href is null ? EpisodeState.Missing : EpisodeState.New, Progress = percent, Note = href is null ? State(t, x) : count, Aired = x.ReleasedOn is { } day ? t.Day(day) : null,
            HereText = percent is { } p ? MediaCards.Fill(t.Texts, "title.read_percent", p) : current && t.Work.ProgressStateId == ProgressStateType.InProgress ? MediaCards.Plain(t.Texts, "title.unit.next") : null,
            Open = open, Panel = open ? Panel(t, x, chapters, percent, first) : [],
        };
    }

    private static IComponent[] Panel(TitleBody t, WorkUnitItemV1 x, WorkUnitItemV1[] chapters, int? percent, bool first)
    {
        var here = t.Href(volume: x.Number); var href = ReadHref(x); var keys = new List<IComponent>(3);
        var next = chapters.FirstOrDefault(c => !c.IsCompleted && c.MediaAssetId is not null);
        if (href is not null) keys.Add(new LinkButton(href, x.IsCompleted ? "title.read_again" : percent is null ? "title.read" : "title.read_on_plain", true) { IconName = Ic.Book });
        else if (next is not null) keys.Add(new LinkButton(ReadHref(next)!, "title.read_on_plain", true) { IconName = Ic.Book });
        if (!x.IsUpcoming || href is not null) keys.Add(Mark(t, x, here, first));
        var facts = string.Join(" \u00b7 ", new[] { x.ReleasedOn is { } day ? t.Day(day) : null, chapters.Length > 0 ? MediaCards.Fill(t.Texts, "title.chapters_from_to", TitleUnits.Number(chapters[0].Number), TitleUnits.Number(chapters[^1].Number)) : null, href is null ? State(t, x) : null }.OfType<string>());
        var head = new PanelHead(Name(t, x) + (string.IsNullOrWhiteSpace(x.Title) ? "" : " \u00b7 " + x.Title), facts.Length > 0 ? facts : null, TitleHead.Synopsis(x.Overview) is { Length: > 0 } about ? about : null, [.. keys])
        { Progress = percent is { } p ? (MediaCards.Fill(t.Texts, "title.read_percent", p), p) : null };
        return chapters.Length == 0 ? [head] : [head, Rows(t, chapters, x.Number, x)];
    }

    /// <summary>"Read" (or "Not read") and "Read up to here" of a volume, swapped in place.</summary>
    private static Form Mark(TitleBody t, WorkUnitItemV1 x, string here, bool first)
    {
        var parts = new List<IComponent>(TitleMarkPage.Fields(here, x.Id, EpisodeWord.Read).Select(f => new HiddenField(f.Name, f.Value)));
        parts.Add(new Button(EpisodeSeen.TextKey(EpisodeWord.Read, undo: x.IsCompleted), ButtonKind.Neutral) { Name = EpisodeSeen.Field, Value = x.IsCompleted ? "false" : "true", IconName = x.IsCompleted ? Ic.X : Ic.Check });
        if (!x.IsCompleted && !first) parts.Add(new Button("title.up_to_read", ButtonKind.Neutral) { Name = EpisodeSeen.Field, Value = "upto", IconName = Ic.CheckAll });
        return new Form(TitleMarkPage.Door(t.Work.Id), [.. parts]) { Layout = "panel-keys", SwapParts = [TitleUnits.ListPart, TitleUnits.HeadPart] };
    }

    private static EpisodeGrid Rows(TitleBody t, WorkUnitItemV1[] chapters, decimal? volume, WorkUnitItemV1? holds)
    {
        // a chapter without a file of its own is here when its volume is: it opens the volume
        if (holds?.MediaAssetId is not null)
            chapters = [.. chapters.Select(x => x.MediaAssetId is not null ? x : new WorkUnitItemV1(x.Id, x.WorkUnitTypeId, x.Number, x.ParentUnitNumber, x.DiscNumber, x.Title, x.Overview, x.ImageUrl, x.ReleasedOn, holds.MediaAssetId, holds.MediaAssetTypeId, x.ResumePositionMs, x.DurationMs, x.Progression, x.IsCompleted, MediaStateType.Available, false))];
        var begun = t.Work.ProgressStateId == ProgressStateType.InProgress;
        var here = chapters.FirstOrDefault(x => !x.IsCompleted && x.Progression is > 0);
        var on = new TitleUnitContext(t.Work.Id, volume is { } open ? t.Href(volume: open) : t.Href(), null, null, begun) { Admin = t.Admin };
        // several chapters may share the file of their volume, so the place is given to the one row it belongs to
        return new EpisodeGrid([.. chapters.Select((x, at) => TitleUnits.Unit(x, x == here ? on with { Next = x.MediaAssetId } : on, t.Texts, t.Day, at == 0 && volume is null or 1))]) { Layout = EpisodeLayout.Rows };
    }
}
