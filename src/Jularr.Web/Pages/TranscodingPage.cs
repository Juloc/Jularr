using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Admin.Transcoding.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Service.Admin.Transcoding.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// Transcoding (the chief's choice of 2026-12-20 in docs/plans/admin-pages.md): the encoders this machine offers with their state, the benchmark (run it, the last result in plain words, "Use proposal" saves the proposed acceleration and maximum),
/// and the settings playback follows as ONE form with ONE save. A failed save shows what was typed again. The account's transcoding priority is not here (it is on the person's card). The data comes from the backend's services
/// (<see cref="ReadTranscodeSettingsV1"/>, <see cref="ReadTranscodeBenchmarkV1"/>, <see cref="UpdateTranscodeSettingsV1"/>), called as the account the base admin maps to (<see cref="BaseSessionBridge"/>).
/// The two buttons of the benchmark card post to <see cref="TranscodingBenchmarkPage"/> and <see cref="TranscodingProposalPage"/>.
/// </summary>
// three trips: the mapped account, the settings, the benchmark
[Page(Path, DownloadsPage.Permission, MaxBody = 4096), Budget(Trips = 3)]
public sealed class TranscodingPage(BaseSessionBridge bridge, ReadTranscodeSettingsV1 readSettings, ReadTranscodeBenchmarkV1 readBenchmark, UpdateTranscodeSettingsV1 update) : Page
{
    public const string Path = SystemViews.Transcoding;
    internal const string BenchmarkPath = Path + "/benchmark";
    internal const string ProposalPath = Path + "/proposal";

    private TranscodeSettingsV1? _settings;
    private TranscodeBenchmarkV1? _benchmark;

    // the heights the backend accepts (it refuses any other)
    private static readonly int[] Ladder = [2160, 1440, 1080, 720, 480, 360];

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _settings = await readSettings.ExecuteAsync<TranscodeSettingsV1>(new TranscodeSettingsParametersV1(), c.Ct);
        _benchmark = await readBenchmark.ExecuteAsync<TranscodeBenchmarkV1>(new TranscodeBenchmarkParametersV1(), c.Ct);
    }

    // What the form posts, checked here; the backend checks again (known ladder heights, the version).
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var wrong = new Dictionary<string, string>();
        var acceleration = default(TranscodeAcceleration);
        if (!byte.TryParse(form.Get("acceleration"), NumberStyles.None, CultureInfo.InvariantCulture, out var kind) || !Enum.IsDefined(typeof(TranscodeAcceleration), kind)) wrong["acceleration"] = "invalid";
        else acceleration = (TranscodeAcceleration)kind;
        var max = Number(form, "max", 1, 64, wrong);
        var buffer = Number(form, "buffer", 30, 600, wrong);
        var reconnect = Number(form, "reconnect", 1, 30, wrong);
        if (!CheckList.TryRead(form, "ladder", [.. Ladder.Select(height => new CheckRow(Value(height), null))], out var ticked)) wrong["ladder"] = "invalid";
        if (!long.TryParse(form.Get("version"), NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        if (wrong.Count > 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", wrong));

        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            // no ticked height offers no lower picture
            await update.ExecuteAsync<UpdateResult>(new TranscodeSettingsParametersV1(),
                new UpdateTranscodeSettingsDataV1(acceleration, max, [.. ticked.Select(x => int.Parse(x, CultureInfo.InvariantCulture))], version, buffer, reconnect), c.Ct);
        }
        catch (DataValidationException exception)
        {
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The settings could not be saved.", TextKey: "transcoding.err." + exception.Code));
        }

        return PageResult.Redirect(Path, "transcoding.hint.saved");
    }

    private static int Number(FormData form, string name, int min, int max, Dictionary<string, string> wrong)
    {
        var text = form.Get(name).Trim();
        if (text.Length == 0) { wrong[name] = "required"; return 0; }
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) { wrong[name] = "invalid"; return 0; }
        if (n < min || n > max) { wrong[name] = "out_of_range"; return 0; }
        return n;
    }

    private static string Value(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static string AccelerationKey(TranscodeAcceleration acceleration) => "transcoding.acc." + acceleration.ToString().ToLowerInvariant();

    public override void Define(PageBody page)
    {
        var settings = _settings!;
        var benchmark = _benchmark!;
        page.Title("transcoding.title");
        page.Add(SystemViews.MaintenanceTabs(Path));

        // the encoders this machine offers, each with the speed the last benchmark measured
        var encoders = benchmark.Hardware.Select(item => (IComponent)new ListRow(new Lead(item.IsAvailable ? Ic.Check : Ic.X, item.IsAvailable ? "ok" : null), new T(AccelerationKey(item.TranscodeAccelerationTypeId)),
            new Compose((ref Html h) => EncoderLine(ref h, benchmark, item)), new StateChip(item.IsAvailable ? "transcoding.available" : "transcoding.unavailable", item.IsAvailable ? "ok" : "fail"))).ToArray();
        page.Add(new Card("transcoding.encoders", encoders.Length == 0 ? new Muted("transcoding.no_encoders") : new RowList(encoders)) { Flush = encoders.Length > 0 });

        page.Add(BenchmarkCard(benchmark));

        var accelerations = Enum.GetValues<TranscodeAcceleration>().Select(item => new Choice(((byte)item).ToString(CultureInfo.InvariantCulture), AccelerationKey(item))).ToArray();
        var ladder = Ladder.Select(height => new CheckRow(Value(height), null, settings.LadderHeights.Contains(height), Value(height) + "p")).ToArray();
        var children = new List<IComponent>
        {
            new HiddenField("version", settings.Version.ToString(CultureInfo.InvariantCulture)),
            new FormSelect("acceleration", "transcoding.f.acceleration", Form, accelerations, ((byte)settings.TranscodeAccelerationTypeId).ToString(CultureInfo.InvariantCulture)) { Dropdown = true }.Hint("transcoding.f.acceleration_hint"),
            new FormControl("max", "transcoding.f.max", Form, ControlKind.Number, 0, Value(settings.MaxTranscodes)).Required().Range("1", "64").Hint("transcoding.f.max_hint"),
            new CheckList("ladder", "transcoding.f.ladder", Form, ladder),
            new FormControl("buffer", "transcoding.f.buffer", Form, ControlKind.Number, 0, Value(settings.BufferSeconds)).Required().Range("30", "600").Hint("transcoding.f.buffer_hint"),
            new FormControl("reconnect", "transcoding.f.reconnect", Form, ControlKind.Number, 0, Value(settings.ReconnectSeconds)).Required().Range("1", "30").Hint("transcoding.f.reconnect_hint"),
            new ActionBar(null, null, new Button("common.save", ButtonKind.Primary)),
        };
        page.Add(new Card("transcoding.settings", new Form(Path, [.. children])));
    }

    private static void EncoderLine(ref Html h, TranscodeBenchmarkV1 benchmark, TranscodeHardwareV1 item)
    {
        h.Text(item.Encoder);
        if (item.Device is { Length: > 0 } device) { h.Text(" · "); h.Text(device); }
        var speed = benchmark.Results.FirstOrDefault(r => r.TranscodeAccelerationTypeId == item.TranscodeAccelerationTypeId && r.Height == 1080)?.SpeedFactor;
        if (speed is { } factor) { h.Text(" · "); h.T("transcoding.speed", ("speed", factor.ToString("0.0", CultureInfo.CurrentCulture))); }
    }

    private static Card BenchmarkCard(TranscodeBenchmarkV1 benchmark)
    {
        var children = new List<IComponent>();
        if (benchmark.IsRunning) children.Add(new Muted("transcoding.running"));
        else if (benchmark.ErrorKey is { Length: > 0 } error) children.Add(new Muted(new Compose((ref Html h) =>
        {
            h.T("transcoding.failed");
            if (h.Texts.Has("transcoding.err." + error)) { h.Text(" "); h.T("transcoding.err." + error); }
        })));
        var proposal = benchmark is { RanAt: not null, BestTranscodeAccelerationTypeId: { } best, RecommendedMaxTranscodes: { } maximum } ? (best, maximum) : ((TranscodeAcceleration, int)?)null;
        if (benchmark.RanAt is { } ranAt && proposal is { } p)
        {
            var at = new DateTimeOffset(DateTime.SpecifyKind(ranAt, DateTimeKind.Utc));
            children.Add(new Facts(
                ("transcoding.last_run", new Compose((ref Html h) => h.Text(h.StampText(at)))),
                ("transcoding.cores", new Compose((ref Html h) => h.Num(benchmark.CpuCores ?? 0))),
                ("transcoding.proposed_acceleration", new T(AccelerationKey(p.Item1))),
                ("transcoding.proposed_max", new Compose((ref Html h) => h.Num(p.Item2)))));
            children.Add(new Muted("transcoding.proposal_text"));
            children.Add(new PostButton(TranscodingPage.ProposalPath, "transcoding.use_proposal") { Kind = ButtonKind.Primary, Mini = false });
        }
        else children.Add(new Muted("transcoding.no_result"));
        return new Card("transcoding.benchmark", [.. children]) { Action = benchmark.IsRunning ? null : new PostButton(TranscodingPage.BenchmarkPath, "transcoding.run") { Kind = ButtonKind.Quiet, Mini = false, IconName = Ic.Cpu } };
    }
}

/// <summary>The post door of "Run benchmark": the run is queued (the background worker does it), then back to <see cref="TranscodingPage"/> with a hint. Without FFmpeg the backend refuses and the hint says so.</summary>
[Page(TranscodingPage.BenchmarkPath, DownloadsPage.Permission, MaxBody = 1024, PostOnly = true)]
public sealed class TranscodingBenchmarkPage(BaseSessionBridge bridge, QueueTranscodeBenchmarkV1 queue) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try { await queue.ExecuteAsync<UpdateResult>(new TranscodeBenchmarkParametersV1(), default(NoData), c.Ct); }
        catch (ServiceUnavailableException) { return PageResult.Redirect(TranscodingPage.Path, "transcoding.hint.unavailable"); }
        return PageResult.Redirect(TranscodingPage.Path, "transcoding.hint.queued");
    }

    public override void Define(PageBody page) { }
}

/// <summary>
/// The post door of "Use proposal": the last benchmark's acceleration and maximum are saved through <see cref="UpdateTranscodeSettingsV1"/>, every other setting kept as it is. Without a stored result nothing changes.
/// </summary>
[Page(TranscodingPage.ProposalPath, DownloadsPage.Permission, MaxBody = 1024, PostOnly = true)]
public sealed class TranscodingProposalPage(BaseSessionBridge bridge, ReadTranscodeSettingsV1 readSettings, ReadTranscodeBenchmarkV1 readBenchmark, UpdateTranscodeSettingsV1 update) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        var benchmark = await readBenchmark.ExecuteAsync<TranscodeBenchmarkV1>(new TranscodeBenchmarkParametersV1(), c.Ct);
        if (benchmark is not { RanAt: not null, BestTranscodeAccelerationTypeId: { } best, RecommendedMaxTranscodes: { } maximum }) return PageResult.Redirect(TranscodingPage.Path, "transcoding.hint.no_result");
        var settings = await readSettings.ExecuteAsync<TranscodeSettingsV1>(new TranscodeSettingsParametersV1(), c.Ct);
        try
        {
            await update.ExecuteAsync<UpdateResult>(new TranscodeSettingsParametersV1(),
                new UpdateTranscodeSettingsDataV1(best, maximum, settings.LadderHeights, settings.Version, settings.BufferSeconds, settings.ReconnectSeconds), c.Ct);
        }
        catch (DataValidationException) { return PageResult.Redirect(TranscodingPage.Path, "transcoding.hint.outdated"); }
        return PageResult.Redirect(TranscodingPage.Path, "transcoding.hint.proposal_used");
    }

    public override void Define(PageBody page) { }
}
