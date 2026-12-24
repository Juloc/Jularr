using Base.Ui;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Admin.Network.V1;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Operation;
using static Jularr.Web.Pages.DownloadViews;

namespace Jularr.Web.Pages;

/// <summary>What a download does right now, as the owner's draft colours it. Each phase has a colour, an icon and a word, so colour is never the only sign.</summary>
public enum DownloadPhase { Loading, Checking, Repairing, Unpacking, Sorting, Paused, Waiting, Attention, Failed, Finished }

/// <summary>The class that carries the phase's colour (downloads.css), its icon and its word (a text key).</summary>
public readonly record struct PhaseMark(string Css, string Icon, string TextKey);

public static class DownloadPhases
{
    public static DownloadPhase Of(ActivityItemV1 item) => Of(item.OperationStatusTypeId, item.DownloadStateTypeId, item.IsWaiting, WaitsForVpn(item));

    public static DownloadPhase Of(OperationStatusType status, DownloadStateType? state, bool needsPerson, bool waitsForVpn)
    {
        if (status == OperationStatusType.Failed) return DownloadPhase.Failed;
        var open = status is OperationStatusType.Queued or OperationStatusType.Running;
        if (!open) return DownloadPhase.Finished;
        if (needsPerson) return DownloadPhase.Attention;
        if (waitsForVpn) return DownloadPhase.Waiting;
        return state switch
        {
            DownloadStateType.Downloading => DownloadPhase.Loading,
            DownloadStateType.Verifying => DownloadPhase.Checking,
            DownloadStateType.Repairing => DownloadPhase.Repairing,
            DownloadStateType.Extracting => DownloadPhase.Unpacking,
            // loaded completely but not yet closed: it is being taken into the library
            DownloadStateType.Moving or DownloadStateType.PostProcessing or DownloadStateType.Completed => DownloadPhase.Sorting,
            DownloadStateType.Paused => DownloadPhase.Paused,
            _ => DownloadPhase.Waiting,
        };
    }

    public static PhaseMark Mark(DownloadPhase phase, DownloadStateType? state = null, bool waitsForVpn = false) => phase switch
    {
        DownloadPhase.Loading => new("ph-loading", Ic.Download, "downloads.state.downloading"),
        DownloadPhase.Checking => new("ph-checking", Ic.Search, "downloads.state.verifying"),
        DownloadPhase.Repairing => new("ph-repairing", Ic.Bolt, "downloads.state.repairing"),
        DownloadPhase.Unpacking => new("ph-unpacking", Ic.Archive, "downloads.state.extracting"),
        DownloadPhase.Sorting => new("ph-sorting", Ic.Folder, "downloads.state.sorting"),
        DownloadPhase.Paused => new("ph-paused", Ic.Pause, "downloads.state.paused"),
        DownloadPhase.Attention => new("ph-failed", Ic.Alert, "downloads.state.waiting"),
        DownloadPhase.Failed => new("ph-failed", Ic.X, "downloads.state.failed"),
        DownloadPhase.Finished => new("ph-finished", Ic.CheckCircle, "downloads.state.completed"),
        _ => new("ph-waiting", Ic.Clock, waitsForVpn ? "downloads.state.vpn" : state == DownloadStateType.Resolving ? "downloads.state.resolving" : "downloads.state.queued"),
    };

    internal static void Badge(ref Html h, ActivityItemV1 item)
    {
        var mark = Mark(Of(item), item.DownloadStateTypeId, WaitsForVpn(item));
        h.Use("downloads.css");
        h.Open(Tag.Span); h.Class("badge"u8); h.Class("dl-ph"u8); h.Class(mark.Css);
        Icon.WriteSmall(ref h, mark.Icon);
        h.T(mark.TextKey);
        h.Close(Tag.Span);
    }
}

/// <summary>One open download as a fold card: cover, title, exactly what is loaded, quality, languages, phase, progress, speed and time left; opened it shows the steps and the facts.</summary>
internal static class DownloadCards
{
    /// <summary>The id of the form the check boxes of the queue belong to.</summary>
    public const string SelectionForm = "bulk-id";

    public static IComponent List(IReadOnlyList<ActivityItemV1> items, IReadOnlyList<DownloadClientV1> clients, string here, bool choose = false)
    {
        var cards = items.Select(item => (IComponent)new Compose((ref Html h) => Card(ref h, item, clients, here, choose))).ToArray();
        return new El(Tag.Div, cards).Class("dl-cards");
    }

    private static void Card(ref Html h, ActivityItemV1 item, IReadOnlyList<DownloadClientV1> clients, string here, bool choose)
    {
        h.Use("downloads.css");
        var client = ClientOf(clients, item);
        var sub = new List<string>(3);
        var what = What(ref h, item);
        if (what.Length > 0) sub.Add(what);
        if (item.QualityKey is { Length: > 0 } quality) sub.Add(quality);
        if ((client is not null ? ClientName(ref h, client) : item.ConnectionName) is { Length: > 0 } name) sub.Add(name);

        new FoldCard("downloads.title", new Compose((ref Html w) => Body(ref w, item, clients)))
        {
            TitleText = TitleOf(item),
            SubText = string.Join(" · ", sub),
            Id = "download-" + Number(item.Id),
            Lead = new Compose((ref Html w) => Lead(ref w, item, choose)),
            Values = new Compose((ref Html w) => Values(ref w, item)),
            Actions = Actions(item, here),
        }.Write(ref h);
    }

    /// <summary>The cover, only when this server hosts it (nothing is loaded from elsewhere); before it, in the queue, the box that chooses the download.</summary>
    private static void Lead(ref Html h, ActivityItemV1 item, bool choose)
    {
        if (choose)
        {
            h.Open(Tag.Input); h.Class("t-check"u8); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, "id"); h.Set(Attr.Value, Number(item.Id)); h.Set(Attr.FormId, SelectionForm);
            h.AttrT(Attr.AriaLabel, "downloads.choose", ("name", TitleOf(item)));
        }
        new Avatar(TitleOf(item))
        {
            Square = true, Size = AvatarSize.Head, IconName = CategoryIcon(item.MediaTypeId),
            Image = item.PosterUrl is { } poster && poster.StartsWith("/api/v1/covers/", StringComparison.Ordinal) ? poster : null,
        }.Write(ref h);
    }

    private static string CategoryIcon(MediaType? type) => type switch
    {
        MediaType.Movie => Ic.Film,
        MediaType.Series => Ic.Video,
        MediaType.Book => Ic.Book,
        MediaType.Music => Ic.Music,
        _ => Ic.Download,
    };

    /// <summary>Exactly what is loaded: the season and the episodes, the year of a film, the volume and chapters, else the named part (an album).</summary>
    internal static string What(ref Html h, ActivityItemV1 item)
    {
        var parts = new List<string>(3);
        switch (item.MediaTypeId)
        {
            case MediaType.Series:
                if (item.ParentUnitNumber is { } season) parts.Add(Word(ref h, "downloads.what.season", Number(season)));
                if (item.UnitStart is { } first)
                    parts.Add(item.UnitEnd is { } last && last != first
                        ? Word(ref h, "downloads.what.episodes", Number(first)).Replace("{1}", Number(last), StringComparison.Ordinal)
                        : Word(ref h, "downloads.what.episode", Number(first)));
                break;
            case MediaType.Movie:
                if (item.ReleaseYear is { } year) parts.Add(Number(year));
                break;
            default:
                if (item.ParentUnitNumber is { } volume) parts.Add(Word(ref h, "downloads.volume", Number(volume)));
                if (item.UnitStart is { } start) parts.Add(Word(ref h, "downloads.chapter", Number(start) + (item.UnitEnd is { } end && end != start ? "–" + Number(end) : "")));
                break;
        }
        if (item.UnitTitle is { Length: > 0 } named) parts.Add(named);
        return string.Join(", ", parts);
    }

    private static string Word(ref Html h, string key, string value) => h.Plain(key).Replace("{0}", value, StringComparison.Ordinal);

    private static void Values(ref Html h, ActivityItemV1 item)
    {
        var mark = DownloadPhases.Mark(DownloadPhases.Of(item));
        h.Open(Tag.Span); h.Class("dl-state"u8); h.Class(mark.Css);
        h.Open(Tag.Span); h.Class("dl-line"u8);
        DownloadPhases.Badge(ref h, item);
        // only a language the release names: no guess for a title without one
        var languages = item.TaggedLanguages;
        if (languages.Length > 0) new LanguageFlags([.. languages.Select(language => new LanguageFlag(language))]).Write(ref h);
        var facts = new List<string>(2);
        if (item.BytesPerSecond is > 0 and var rate) facts.Add(Fmt.Rate(ref h, rate));
        if (item.EtaSeconds is > 0 and var eta) facts.Add(h.Plain("downloads.left").Replace("{0}", Fmt.Duration(ref h, TimeSpan.FromSeconds(eta)), StringComparison.Ordinal));
        if (facts.Count > 0) { h.Open(Tag.Span); h.Class("dl-speed"u8); h.Text(string.Join(" · ", facts)); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        // no meter without a figure: a waiting download has no progress to show
        if (item.ProgressPercent is not null) Progress(ref h, item);
        h.Close(Tag.Span);
    }

    private static void Progress(ref Html h, ActivityItemV1 item)
    {
        var percent = Math.Clamp(item.ProgressPercent ?? 0, 0, 100);
        string? size = item.SizeBytes is not { } total ? null
            : item.RemainingBytes is { } left && left > 0 ? Fmt.Bytes(ref h, Math.Max(0, total - left)) + " / " + Fmt.Bytes(ref h, total) : Fmt.Bytes(ref h, total);
        var share = percent.ToString(System.Globalization.CultureInfo.InvariantCulture) + " %";
        new Meter(percent, 100) { LabelText = share, Text = size ?? share }.Write(ref h);
    }

    private static IComponent[] Actions(ActivityItemV1 item, string here)
    {
        var address = Queue + "?id=" + Number(item.Id);
        var actions = new List<IComponent>(2);
        if (item.CanPause)
        {
            var paused = item.DownloadStateTypeId == DownloadStateType.Paused;
            actions.Add(new PostButton(address, paused ? "downloads.resume" : "downloads.pause")
            {
                IconName = paused ? PlayIcon : Ic.Pause, IconOnly = true, Kind = ButtonKind.Quiet, Fields = [("do", paused ? "resume" : "pause"), ("next", here)],
            });
        }
        var menu = new List<MenuItem> { MenuItem.Post("downloads.top", address, Ic.Sort, false, ("do", "top"), ("next", here)) };
        if (item.CanRetryImport) menu.Add(MenuItem.Post("downloads.retry_import", address, Ic.Refresh, false, ("do", "retry_import"), ("next", here)));
        if (item.WorkId is { } work) menu.Add(MenuItem.Link("downloads.open_work", "/Admin/Works/" + Number(work), Ic.External));
        menu.Add(MenuItem.Post("downloads.remove", address, Ic.Trash, true, ("do", "remove"), ("next", here)));
        actions.Add(new Menu("downloads.more", [.. menu]));
        return [.. actions];
    }

    private static void Body(ref Html h, ActivityItemV1 item, IReadOnlyList<DownloadClientV1> clients)
    {
        Steps(ref h, item);
        var facts = new List<(string, IComponent)>
        {
            ("downloads.col.release", new Text(item.Title)),
        };
        if (item.QualityKey is { Length: > 0 } quality) facts.Add(("downloads.col.quality", new Text(quality)));
        facts.Add(("downloads.col.client", new Compose((ref Html w) => ClientCell(ref w, item, clients))));
        facts.Add(("downloads.col.path", new Compose((ref Html w) => PathCell(ref w, item, clients))));
        if (item.IsWaiting || item.ReasonKey is { Length: > 0 }) facts.Add(("downloads.col.reason", new Compose((ref Html w) => ReasonCell(ref w, item))));
        if (item.UnmatchedFiles is { Length: > 0 } files) facts.Add(("downloads.col.files", new Text(string.Join(", ", files.Take(20)))));
        facts.Add(("downloads.col.added", new Compose((ref Html w) => w.Ago(new DateTimeOffset(DateTime.SpecifyKind(item.CreatedAt, DateTimeKind.Utc))))));
        new Facts([.. facts]).Write(ref h);
    }

    // The steps of the phase it is in. A Usenet download is checked and unpacked; the others only load and are sorted in. Repairing shows only while it happens (not every download needs it).
    private static void Steps(ref Html h, ActivityItemV1 item)
    {
        var phase = DownloadPhases.Of(item);
        if (phase is not (DownloadPhase.Loading or DownloadPhase.Checking or DownloadPhase.Repairing or DownloadPhase.Unpacking or DownloadPhase.Sorting)) return;
        var usenet = item.DownloadClientKindId is DownloadClientKind.Usenet or DownloadClientKind.Sabnzbd;
        var steps = new List<FlowStep> { new("Loading", "downloads.step.load") };
        if (usenet || phase == DownloadPhase.Checking) steps.Add(new("Checking", "downloads.step.check"));
        if (phase == DownloadPhase.Repairing) steps.Add(new("Repairing", "downloads.step.repair"));
        if (usenet || phase == DownloadPhase.Unpacking) steps.Add(new("Unpacking", "downloads.step.unpack"));
        steps.Add(new("Sorting", "downloads.step.sort"));
        new FlowSteps("downloads.steps", phase.ToString(), [.. steps]).Write(ref h);
    }
}
