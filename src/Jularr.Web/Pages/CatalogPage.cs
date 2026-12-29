using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Instance.V1;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Admin.Worker.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Service.Admin.Instance.V1;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Admin.Worker.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// The Discover catalogue: one card per catalogue (what it holds, how far the count has come, its state, the rate and the time windows it may sync in) and the cover cache, in ONE form with ONE save (the owner, 2026-12-20).
/// The services are the old page's: <see cref="UpdateExternalWorkSyncV1"/> for each catalogue that changed, <see cref="UpdateCoverCacheV1"/>, and "Run now" posts <see cref="RunWorkerJobV1"/> (a separate button, an action).
/// How the catalogues are kept (live / lists only / whole) is ONE instance-wide choice, derived from the modules DiscoverCache and LocalDiscovery (there is no per catalogue mode in the backend), so it is one field at the top and each card shows
/// what it gets from it (a catalogue without a full list stays at "lists only"). It is saved through <see cref="UpdateInstanceModulesV1"/> (the Modules page's own service, with the switches and the Caching settings as they are).
/// The windows: the ones set plus one empty pair per catalogue; emptying both fields of a pair removes it.
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 32768), Budget(Trips = 10)]
public sealed class CatalogPage(BaseSessionBridge bridge, ReadExternalWorkSyncsV1 read, UpdateExternalWorkSyncV1 update, ReadCoverCacheV1 readCovers, UpdateCoverCacheV1 updateCovers,
    ReadInstanceModulesV1 readModules, ReadCachingSettingsV1 readCaching, UpdateInstanceModulesV1 updateModules, RunWorkerJobV1 run) : Page
{
    public const string Path = IntegrationViews.Catalog;
    private const string FormId = "catalog-form";
    private const int MaxWindows = 8;
    private static readonly string[] KnownNames = ["tmdb_movie", "tmdb_tv", "tvdb", "anilist"];
    private static readonly string[] Modes = ["live", "lists", "whole"];

    private IReadOnlyList<ExternalWorkSyncV1> _syncs = [];
    private IReadOnlyList<InstanceModuleDetailsV1> _modules = [];
    private CoverCacheV1? _covers;

    private static string ModeOf(IReadOnlyList<InstanceModuleDetailsV1> modules) =>
        !On(modules, "DiscoverCache") ? "live" : On(modules, "LocalDiscovery") ? "whole" : "lists";

    private static bool On(IReadOnlyList<InstanceModuleDetailsV1> modules, string key) => modules.Any(module => module.Key == key && module.IsEnabled);

    private async Task LoadAsync(CancellationToken ct)
    {
        _syncs = [.. await read.ExecuteAsync<BaseDataList<ExternalWorkSyncV1>>(new ReadExternalWorkSyncsParametersV1(), ct)];
        _covers = await readCovers.ExecuteAsync<CoverCacheV1>(new ReadCoverCacheParametersV1(), ct);
        _modules = [.. await readModules.ExecuteAsync<BaseDataList<InstanceModuleDetailsV1>>(new ReadInstanceModulesParametersV1(), ct)];
    }

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        await LoadAsync(c.Ct);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));

        if (form.Get("do") == "run")
        {
            await run.ExecuteAsync<UpdateResult>(new JobParametersV1("catalog"), default, c.Ct);
            return PageResult.Redirect(Path, "discover.hint.run");
        }

        await LoadAsync(c.Ct);
        var wrong = new Dictionary<string, string>();
        var changes = new List<(ExternalWorkSyncV1 Sync, UpdateExternalWorkSyncDataV1 Data)>();
        foreach (var sync in _syncs)
        {
            var ns = sync.Namespace;
            if (!int.TryParse(form.Get(RateField(ns)).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var rate) || rate is < 1 or > 600) wrong[RateField(ns)] = "out_of_range";
            var windows = new List<ExternalWorkSyncWindowV1>();
            for (var i = 0; i < MaxWindows; i++)
            {
                var from = form.Get(WindowField(ns, i, true)).Trim();
                var to = form.Get(WindowField(ns, i, false)).Trim();
                if (from.Length == 0 && to.Length == 0) continue;
                var okFrom = TryTime(from, out var start);
                var okTo = TryTime(to, out var end);
                if (!okFrom) wrong[WindowField(ns, i, true)] = from.Length == 0 ? "required" : "clock";
                if (!okTo) wrong[WindowField(ns, i, false)] = to.Length == 0 ? "required" : "clock";
                if (okFrom && okTo && start == end) wrong[WindowField(ns, i, false)] = "same_time";
                if (okFrom && okTo) windows.Add(new ExternalWorkSyncWindowV1(start, end));
            }

            var pauses = form.Get(PauseField(ns)) == "1";
            var same = windows.Count == sync.Windows.Count && windows.Zip(sync.Windows).All(pair => pair.First.StartsAt == pair.Second.StartsAt && pair.First.EndsAt == pair.Second.EndsAt);
            if (!wrong.ContainsKey(RateField(ns)) && !(rate == sync.RequestsPerMinute && pauses == sync.PausesWhileUsed && same))
                changes.Add((sync, new UpdateExternalWorkSyncDataV1(rate, pauses, sync.Version, new BaseDataList<ExternalWorkSyncWindowV1>([.. windows]))));
        }

        var days = 0; var megabytes = 0; var format = CoverFormat.Jxl;
        if (!int.TryParse(form.Get("cover-days").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out days) || days is < 1 or > 365) wrong["cover-days"] = "out_of_range";
        if (!int.TryParse(form.Get("cover-mb").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out megabytes) || megabytes is < 0 or > 1_000_000) wrong["cover-mb"] = "out_of_range";
        if (!Enum.TryParse(form.Get("cover-format"), out format) || !Enum.IsDefined(format)) wrong["cover-format"] = "invalid";
        var mode = form.Get("mode");
        if (Array.IndexOf(Modes, mode) < 0) wrong["mode"] = "invalid";
        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));

        try
        {
            foreach (var (sync, data) in changes) await update.ExecuteAsync<UpdateResult>(new ExternalWorkSyncParametersV1(sync.Namespace), data, c.Ct);
            if (days != _covers!.KeepDays || megabytes != _covers.MaximumMegabytes || format != _covers.FormatId)
                await updateCovers.ExecuteAsync<UpdateResult>(new ReadCoverCacheParametersV1(), new UpdateCoverCacheDataV1(days, megabytes, format, _covers.Version), c.Ct);
            if (mode != ModeOf(_modules))
            {
                // the switches as they are, except the two that make the mode; the Caching settings stay as they are
                var caching = await readCaching.ExecuteAsync<CachingSettingsV1>(new ReadInstanceModulesParametersV1(), c.Ct);
                var inputs = _modules.Select(module => new InstanceModuleInputV1(module.Id, module.Key switch
                {
                    "DiscoverCache" => mode != "live",
                    "LocalDiscovery" => mode == "whole",
                    _ => module.IsEnabled
                }, module.Version));
                await updateModules.ExecuteAsync<UpdateResult>(new UpdateInstanceModulesParametersV1(), new UpdateInstanceModulesDataV1(new BaseDataList<InstanceModuleInputV1>([.. inputs]), caching.CatalogDetailKeepDays, caching.DetailsDiscoverAhead), c.Ct);
            }
        }
        catch (DataValidationException exception)
        {
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The catalogue could not be saved.", TextKey: "discover.err." + exception.Code));
        }

        return PageResult.Redirect(Path, "discover.hint.saved");
    }

    private static bool TryTime(string text, out TimeOnly time) => TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    private static string RateField(string ns) => "rate-" + ns;
    private static string PauseField(string ns) => "pause-" + ns;
    private static string WindowField(string ns, int index, bool from) => (from ? "from-" : "to-") + ns + "-" + index.ToString(CultureInfo.InvariantCulture);

    public override void Define(PageBody page)
    {
        page.Title("discover.title").Layout("narrow stack");
        page.Add(IntegrationViews.Tabs(Path));
        var mode = ModeOf(_modules);
        if (mode == "live") page.Add(new Muted("discover.off"));
        page.Action(new PostButton(Path, "discover.run") { Kind = ButtonKind.Quiet, Mini = false, IconName = Ic.Refresh, Fields = [("do", "run")] });

        var children = new List<IComponent>
        {
            new FormSelect("mode", "discover.mode", Form, [.. Modes.Select(m => new Choice(m, "discover.mode." + m))], mode) { Dropdown = true }.Hint("discover.mode_hint"),
        };
        foreach (var sync in _syncs) children.Add(CardOf(sync));
        if (_syncs.Count == 0) children.Add(new Muted("discover.none"));
        if (_covers is { } covers)
        {
            children.Add(new Card("discover.covers",
                new Muted("discover.covers_hint"),
                new FormControl("cover-days", "discover.covers_days", Form, ControlKind.Number, 0, covers.KeepDays.ToString(CultureInfo.InvariantCulture)).Required().Range("1", "365"),
                new FormControl("cover-mb", "discover.covers_mb", Form, ControlKind.Number, 0, covers.MaximumMegabytes.ToString(CultureInfo.InvariantCulture)).Required().Range("0", "1000000").Hint("discover.covers_mb_hint"),
                new FormSelect("cover-format", "discover.covers_format", Form, [new Choice(nameof(CoverFormat.Jxl), "discover.covers_format.jxl"), new Choice(nameof(CoverFormat.WebP), "discover.covers_format.webp")], covers.FormatId.ToString()) { Dropdown = true }));
        }

        children.Add(new ActionBar(null, null, new Button("common.save", ButtonKind.Primary)) { Pill = true, ShowOnChangeOf = FormId });
        page.Add(new Form(Path, [.. children]) { Id = FormId });
    }

    private IComponent CardOf(ExternalWorkSyncV1 sync)
    {
        var ns = sync.Namespace;
        var children = new List<IComponent>();
        var counted = sync.CountedAt is not null;
        children.Add(new Facts(
            ("discover.entries", counted ? Plain(Count(sync.Entries)) : new Muted("discover.counting")),
            ("discover.pending", counted ? Plain(Count(sync.Pending)) : new Muted("discover.counting")),
            ("discover.counted_at", counted ? new Compose((ref Html h) => h.Ago(new DateTimeOffset(DateTime.SpecifyKind(sync.CountedAt!.Value, DateTimeKind.Utc)))) : Plain("–")),
            ("discover.listed_on", Plain(sync.ListedOn is { } date ? date.ToString("d", CultureInfo.CurrentCulture) : "–")),
            ("discover.mode", new Muted("discover.mode." + ModeName(sync)))));
        children.Add(new FormControl(RateField(ns), "discover.rate", Form, ControlKind.Number, 0, sync.RequestsPerMinute.ToString(CultureInfo.InvariantCulture)).Required().Range("1", "600").Hint("discover.rate_hint"));
        children.Add(new FormSwitch(PauseField(ns), "discover.pauses", Form, sync.PausesWhileUsed));
        children.Add(new Muted("discover.windows_hint"));
        var shown = Math.Min(MaxWindows, sync.Windows.Count + 1);
        for (var i = 0; i < shown; i++)
        {
            var window = i < sync.Windows.Count ? sync.Windows[i] : null;
            children.Add(new FormControl(WindowField(ns, i, true), "discover.window_from", Form, ControlKind.Time, 5, window?.StartsAt.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "").Clock());
            children.Add(new FormControl(WindowField(ns, i, false), "discover.window_to", Form, ControlKind.Time, 5, window?.EndsAt.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "").Clock());
        }

        var state = sync.Tier == CachingTier.Full ? new StateChip("discover.state.active", "ok") : new StateChip("discover.state.off", "paused");
        if (Array.IndexOf(KnownNames, ns) >= 0) return new Card("discover.name." + ns, [.. children]) { Action = state, Id = "catalog-" + ns };
        children.Insert(0, new Compose((ref Html h) => h.Text(ns)));
        return new Card(null, [state, .. children]) { Id = "catalog-" + ns };
    }

    // a catalogue without a full list stays at "lists only" when the instance keeps the whole
    private static string ModeName(ExternalWorkSyncV1 sync) => sync.Tier switch { CachingTier.Full => "whole", CachingTier.Lean => "live", _ => "lists" };

    private static string Count(long value) => value.ToString("N0", CultureInfo.CurrentCulture);
    private static IComponent Plain(string text) => new Compose((ref Html h) => h.Text(text));
}
