using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.User.Instance.V1;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Instance.V1;
using Jularr.Backend.Service.User.Playback.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// Settings area "Remote" (<c>/settings/remote</c>), what the old Companion page does without script: a phone claims the invite a TV shows (the form posts the invite, which never goes into an address or a log), then plays, pauses, seeks and disconnects that player.
/// The grant id is already part of the old API's addresses, so the page after a claim is <c>?grant=&lt;id&gt;</c>: it reads the state of the player (<see cref="ReadCompanionStateV1"/>) and every action is a post. A grant that is gone, ended or not this person's shows the claim form with a short notice.
/// Everything runs through the backend services as the account the base person maps to (<see cref="BaseSessionBridge"/>); the modules Library and Playback must be on. The backend limits commands per controller (30 a minute, on every host); an invite is an unpredictable one-use secret.
/// The state does not update by itself: base's live region follows a stream that nothing publishes the TV's reports to, and <see cref="NoScriptRefresh"/> would only work without script and would wipe a typed position; a "Refresh" link reads it again.
/// </summary>
// eight trips: the mapped account, the capabilities, the state (the claim, the command and the revoke take a few more of their own)
[Page(Path, Permissions.Session, MaxBody = 4096), Budget(Trips = 8)]
public sealed class RemotePage(BaseSessionBridge bridge, TimeProvider time, ReadInstanceCapabilitiesV1 capabilities, ClaimCompanionV1 claim, ReadCompanionStateV1 read, QueueCompanionCommandV1 queue, RevokeCompanionV1 revoke) : Page
{
    public const string Path = "/settings/remote";

    private const int MaxToken = 512, LiveSeconds = 15;

    private CompanionStateV1? _state;
    private Guid? _grant;
    private bool _off, _ended;

    internal static string Show(Guid grant) => Path + "?grant=" + grant.ToString("D");

    // Library and Playback are the modules the services ask for
    private async ValueTask<bool> OnAsync(CancellationToken ct)
    {
        var details = await capabilities.ExecuteAsync<InstanceCapabilitiesDetailsV1>(new ReadInstanceCapabilitiesParametersV1(), ct);
        return details.Modules.Contains("Library", StringComparer.Ordinal) && details.Modules.Contains("Playback", StringComparer.Ordinal);
    }

    public override async ValueTask Load(PageContext c)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try
        {
            if (!await OnAsync(c.Ct)) { _off = true; return; }
            if (c.Query("grant") is not { Length: > 0 } text) return;
            if (!Guid.TryParse(text, out var id)) { _ended = true; return; }
            try
            {
                _state = await read.ExecuteAsync<CompanionStateV1>(new CompanionGrantParametersV1(id), c.Ct);
                _grant = id;
            }
            // gone, ended, or the grant of somebody else: the backend answers all three alike
            catch (KeyNotFoundException) { _ended = true; }
        }
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
        catch (SecurityException) { _off = true; }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var what = form.Get("do");
        if (what == "claim")
        {
            var token = form.Get("token").Trim();
            if (token.Length is 0 or > MaxToken) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", new Dictionary<string, string> { ["token"] = token.Length == 0 ? "required" : "invalid" }));
            return await RunAsync(c, async () =>
            {
                var grant = await claim.ExecuteAsync<CompanionGrantV1>(new ClaimCompanionParametersV1(), new ClaimCompanionDataV1(token), c.Ct);
                return PageResult.Redirect(Show(grant.Id), "remote.hint.paired");
            });
        }

        if (!Guid.TryParse(form.Get("grant"), out var id) || what is not ("play" or "pause" or "seek" or "disconnect"))
            return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        long? position = null;
        if (what == "seek")
        {
            position = ParsePosition(form.Get("to"));
            if (position is null) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "The form has wrong fields.", new Dictionary<string, string> { ["to"] = "invalid" }));
        }

        return await RunAsync(c, async () =>
        {
            var grant = new CompanionGrantParametersV1(id);
            if (what == "disconnect")
            {
                await revoke.ExecuteAsync<UpdateResult>(grant, default(NoData), c.Ct);
                return PageResult.Redirect(Path, "remote.hint.disconnected");
            }

            // the revision is read now, not taken from the page, which may be several seconds old
            var state = await read.ExecuteAsync<CompanionStateV1>(grant, c.Ct);
            if (position is { } to && state.DurationMs is { } duration) position = Math.Min(to, duration);
            await queue.ExecuteAsync<QueuedCompanionCommandV1>(grant, new QueueCompanionCommandDataV1(Guid.NewGuid(), state.Revision, what, position), c.Ct);
            return PageResult.Redirect(Show(id), "remote.hint.sent");
        }, id);
    }

    // the one place that turns the refusals of the services into answers
    private async ValueTask<PageResult> RunAsync(PageContext c, Func<Task<PageResult>> action, Guid? grant = null)
    {
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            if (!await OnAsync(c.Ct)) return PageResult.Fail(Error.Forbidden("module_off"));
            return await action();
        }
        catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }
        catch (SecurityException) { return PageResult.Fail(Error.Forbidden("module_off")); }
        // an unknown, used or expired invite; or a grant that ended meanwhile
        catch (KeyNotFoundException) { return grant is null ? PageResult.Again(Problem("invite", ErrorKind.Invalid)) : PageResult.Redirect(Path, "remote.hint.ended"); }
        // the player is silent or still busy with an earlier command, or the invite is not readable
        catch (DataValidationException exception) { return PageResult.Again(Problem(grant is null ? "invite" : "busy", ErrorKind.Invalid, exception.Code)); }
        catch (ServiceUnavailableException exception) { return PageResult.Again(Problem("busy", ErrorKind.Unavailable, exception.Code)); }
    }

    private static Error Problem(string key, ErrorKind kind, string? code = null) => new(kind, code ?? key, "The remote could not do that.", TextKey: "remote.err." + key);

    /// <summary>A position typed as seconds ("83") or as minutes and seconds ("1:23", "1:02:03") in milliseconds; null when it is none (at most 240 hours, as the backend's limit).</summary>
    public static long? ParsePosition(string? text)
    {
        var parts = (text ?? "").Trim().Split(':');
        if (parts.Length is 0 or > 3 || parts.Any(p => p.Length is 0 or > 6 || !p.All(char.IsAsciiDigit))) return null;
        long seconds = 0;
        foreach (var part in parts) seconds = seconds * 60 + long.Parse(part, NumberStyles.None, CultureInfo.InvariantCulture);
        return seconds <= 864000 ? seconds * 1000 : null;
    }

    /// <summary>A time as "1:23" or "1:02:03".</summary>
    public static string Clock(long milliseconds)
    {
        var total = Math.Max(0, milliseconds) / 1000;
        var (hours, minutes, seconds) = (total / 3600, total / 60 % 60, total % 60);
        return hours > 0 ? string.Create(CultureInfo.InvariantCulture, $"{hours}:{minutes:00}:{seconds:00}") : string.Create(CultureInfo.InvariantCulture, $"{minutes}:{seconds:00}");
    }

    public override void Define(PageBody page)
    {
        page.Title("remote.title").Back("/account").Layout("narrow stack");
        if (_off) { page.Add(new EmptyState(Ic.Phone, "remote.off", "remote.off_text")); return; }
        if (_grant is { } grant && _state is { } state) { Controls(page, grant, state); return; }

        if (_ended) page.Add(Notice.Warn("remote.ended"));
        // the invite of a TV's QR code is kept for this tab by the public page it opens (companion-pair.js); this puts it into the form and sends it
        page.Add(new Compose((ref Html h) => h.Use("remote.js")));
        page.Add(new Card(null,
            new Muted(new T("remote.intro")),
            new Form(Path,
                new HiddenField("do", "claim"),
                new FormControl("token", "remote.invite", Form, ControlKind.Text, MaxToken).Required().Hints("off").NoEcho().Hint("remote.invite_hint"),
                new ActionBar(null, null, new Button("remote.connect", ButtonKind.Primary)))));
    }

    private void Controls(PageBody page, Guid grant, CompanionStateV1 state)
    {
        // the TV reports about every few seconds; older than that, it is gone for now and the controls would only be refused
        var live = state.ReportedAt is { } at && time.GetUtcNow().UtcDateTime - DateTime.SpecifyKind(at, DateTimeKind.Utc) < TimeSpan.FromSeconds(LiveSeconds);
        var clock = Clock(state.PositionMs) + " / " + Clock(state.DurationMs ?? 0);
        page.Add(live ? Notice.Ok("remote.online") : Notice.Warn(state.ReportedAt is null ? "remote.waiting" : "remote.offline"));
        var (action, fields) = (Show(grant), new IComponent[] { new HiddenField("grant", grant.ToString("D")) });
        IComponent OneButton(string what, string labelKey, ButtonKind kind) => new Form(action, [.. fields, new HiddenField("do", what), new Button(labelKey, kind)]) { Layout = "" };
        var controls = new List<IComponent>
        {
            new Say(state.IsPlaying ? "remote.playing" : "remote.paused", ("time", clock)),
        };
        if (live)
        {
            controls.Add(OneButton(state.IsPlaying ? "pause" : "play", state.IsPlaying ? "remote.pause" : "remote.play", ButtonKind.Primary));
            if (state.DurationMs is > 0)
                controls.Add(new Form(action, [.. fields, new HiddenField("do", "seek"),
                    new FormControl("to", "remote.seek", Form, ControlKind.Text, 8).Required().Hints("off").Hint("remote.seek_hint"),
                    new ActionBar(null, null, new Button("remote.seek_go", ButtonKind.Tonal))]));
        }

        page.Add(new Card(null, [.. controls]));
        page.Add(new ActionBar(null, null,
            new LinkButton(action, "remote.refresh", ButtonKind.Quiet),
            OneButton("disconnect", "remote.disconnect", ButtonKind.QuietDanger)));
    }
}
