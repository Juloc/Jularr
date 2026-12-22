using System.Text.Json;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web;
using Jularr.Backend.Data.Admin.Ai.V1;
using Jularr.Backend.Service.Admin.Ai.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// AI: what Jularr uses AI for, the AI app it may use and the use of Codex. Read-only, no form of its own. Jularr uses the AI gateway of the family (the AI app, through base's <c>HubAi</c>): linking to it and choosing the model are base's own page
/// (<c>/settings/connections</c>), so the page only shows the state and links there. Today Jularr's one use is the translation of books, which still goes through the Codex sign-in of the old page (<c>/Admin/Ai</c>, linked until the gateway takes over);
/// its sign-in state, the plan's windows and Jularr's own token count against the Owner's limits are read from the same backend services as the old page, as the mapped account (<see cref="BaseSessionBridge"/>).
/// </summary>
// trips: the mapped account, the AI state, the connections, the Codex settings
[Page(Path, DownloadsPage.Permission), Budget(Trips = 8)]
public sealed class AiAdminPage(BaseSessionBridge bridge, ReadAiState readState, ReadConnections readConnections, ReadCodexConnectionV1 readCodex, ReadCodexCatalogV1 readCatalog, ReadCodexSettingsV1 readSettings, ReadCodexActivityV1 readActivity) : Page
{
    public const string Path = "/admin/ai";
    private const string OldPage = "/Admin/Ai";
    private const string Connections = "/settings/connections";

    private AiState _state = new(false, false, 0, HubAi.DefaultDailyCalls);
    private string? _model;
    private CodexConnectionV1? _codex;
    private CodexCatalogV1? _catalog;
    private CodexSettingsV1? _settings;
    private CodexActivityV1? _activity;

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        var state = await c.Run(readState, default);
        if (state.Ok) _state = state.Value;
        // the model is the connections page's own setting; an administrator without the right to it simply sees none
        var connections = await c.Run(readConnections, default);
        if (connections.Ok && connections.Value.Level.TryGetValue(HubAi.ModelKey, out var json)) _model = ModelOf(json);
        var parameters = new CodexConnectionParametersV1();
        _codex = await readCodex.ExecuteAsync<CodexConnectionV1>(parameters, c.Ct);
        if (_codex.Phase != CodexPhase.Connected) return;
        _catalog = await readCatalog.ExecuteAsync<CodexCatalogV1>(parameters, c.Ct);
        _settings = await readSettings.ExecuteAsync<CodexSettingsV1>(parameters, c.Ct);
        _activity = await readActivity.ExecuteAsync<CodexActivityV1>(parameters, c.Ct);
    }

    // the stored model is a JSON text; anything else (a number, null, broken text) is no model and reads as the default
    private static string ModelOf(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return "default";
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.String && document.RootElement.GetString() is { Length: > 0 } text ? text : "default";
        }
        catch (JsonException) { return "default"; }
    }

    public override void Define(PageBody page)
    {
        page.Title("aiuse.title");
        page.Add(UsedFor());
        page.Add(AiApp());
        if (_codex is { Phase: CodexPhase.Connected } && _catalog is not null && _settings is not null && _activity is not null) page.Add(Use(_catalog, _settings, _activity));
    }

    private Card UsedFor()
    {
        var (key, state) = _codex?.Phase switch
        {
            CodexPhase.Connected => ("aiuse.codex_connected", "ok"),
            CodexPhase.LoginPending => ("aiuse.codex_pending", "wait"),
            CodexPhase.NotInstalled => ("aiuse.codex_not_installed", "fail"),
            _ => ("aiuse.codex_not_connected", "paused")
        };
        var row = new ListRow(new Lead(Ic.Globe, state == "ok" ? "ok" : null), new T("aiuse.translation"), new T("aiuse.translation_line"), new StateChip(key, state));
        return new Card("aiuse.used_for", new RowList(row), new Muted("aiuse.used_for_note"), new LinkButton(OldPage, "aiuse.codex_signin") { IconName = Ic.Link });
    }

    private Card AiApp()
    {
        var chip = !_state.Configured ? new StateChip("aiuse.app_not_connected", "paused")
            : _state.Enabled ? new StateChip("aiuse.app_on", "ok") : new StateChip("aiuse.app_off", "paused");
        var facts = new List<(string, IComponent)> { ("aiuse.app_state", chip) };
        if (_state.Configured)
        {
            facts.Add(("aiuse.app_today", new Compose((ref Html h) => h.T("aiuse.app_today_of", ("used", DownloadViews.Number(_state.UsedToday)), ("limit", DownloadViews.Number(_state.Limit))))));
            facts.Add(("aiuse.app_model", _model is { Length: > 0 } && _model != "default" ? new Text(_model) : new T("aiuse.app_model_default")));
        }

        return new Card("aiuse.app", new Facts([.. facts]), new Muted(_state.Configured ? "aiuse.app_note" : "aiuse.app_none"),
            new LinkButton(Connections, "aiuse.link_connections", ButtonKind.Primary) { IconName = Ic.Link });
    }

    // Jularr's own Codex count against the Owner's limits, and the plan's windows of the signed-in account.
    private Card Use(CodexCatalogV1 catalog, CodexSettingsV1 settings, CodexActivityV1 activity)
    {
        var parts = new List<IComponent>();
        if (activity.PlanLimitedUntil is { } until)
            parts.Add(new Compose((ref Html h) => { h.T("aiuse.plan_limited"); h.Text(" "); h.Text(h.StampText(until)); }));
        parts.Add(Tokens("aiuse.today", catalog.UsedToday, settings.DailyTokens, settings.WarnPercent));
        parts.Add(Tokens("aiuse.since_start", catalog.UsedSinceStart, settings.RunTokens, settings.WarnPercent));
        foreach (var window in catalog.Windows)
            parts.Add(new Meter(Math.Round(window.UsedPercent), 100) { LabelKey = window.Minutes is null or < 7 * 24 * 60 ? "aiuse.window_short" : "aiuse.window_week", TextKey = "aiuse.meter_percent", Tone = window.UsedPercent >= 90 ? "danger" : window.UsedPercent >= 70 ? "warn" : "ok" });
        var facts = new List<(string, IComponent)>
        {
            ("aiuse.requests", new Compose((ref Html h) => h.Num(activity.Requests.Length))),
            ("aiuse.chapters", new Compose((ref Html h) => h.Num(activity.Chapters.Length)))
        };
        if (catalog.Plan is { Length: > 0 } plan) facts.Insert(0, ("aiuse.plan", new Text(plan)));
        parts.Add(new Facts([.. facts]));
        return new Card("aiuse.use", [.. parts]);
    }

    // A limit of 0 is unlimited: the count stands alone.
    private static IComponent Tokens(string labelKey, long used, long limit, int warnPercent)
    {
        if (limit <= 0) return new Facts((labelKey, new Compose((ref Html h) => h.T("aiuse.tokens_unlimited", ("used", DownloadViews.Number(used))))));
        return new Meter((double)used, (double)limit) { LabelKey = labelKey, TextKey = "aiuse.meter_tokens", Tone = used >= limit ? "danger" : used * 100 >= limit * warnPercent ? "warn" : "ok" };
    }
}
