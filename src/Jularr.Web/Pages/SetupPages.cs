using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Instance.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Instance;
using Jularr.Backend.Service.Admin.Instance.V1;
using Jularr.Backend.Service.Core;

namespace Jularr.Web.Pages;

/// <summary>
/// The first step of Jularr's own setup (<see cref="JularrSetup"/>; the old <c>/Setup/Begin</c>): start new, or take over from Sonarr, Radarr, Readarr and Lidarr (and, when the backup page is here, restore a backup).
/// On a fresh installation the administrator who did base's first setup has no Jularr account yet: the choice makes the first owner's account for them (the old <c>/Setup</c> owner form), once, while no account exists,
/// and only for the oldest active administrator, never for one added later.
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 1024)]
public sealed class SetupStartPage(BaseSessionBridge bridge, JularrSetupState setup, UpdateSetupStartV1 update, Base.Accounts.UserStore users) : Page
{
    public const string Path = "/admin/setup/start";

    /// <summary>The backup page of the system area; the restore choice is offered only while it is here.</summary>
    internal const string BackupPath = "/admin/system/backup";

    private SetupStartType? _chosen;
    private string? _setupKey;

    public override async ValueTask Load(PageContext c)
    {
        _setupKey = SetupFrame.From(c);
        var state = await setup.ReadAsync(c.Ct);
        if (state.IsCompleted) { c.Redirect("/"); return; }
        _chosen = state.StartChosen ? state.Start : null;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        SetupStartType? start = form.Get("start") switch { "new" => SetupStartType.New, "takeover" => SetupStartType.Takeover, _ => null };
        if (start is null) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "Choose how Jularr starts.", new Dictionary<string, string> { ["start"] = "required" }));
        if ((await setup.ReadAsync(c.Ct)).IsCompleted) return PageResult.Redirect("/");

        var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null && c.Caller is { Role: Base.Accounts.Roles.Admin } admin && await IsFirstAdminAsync(admin.UserId, c.Ct)
            && await setup.CreateFirstOwnerAsync(admin.UserId, admin.Name, c.Ct) is not null)
        {
            scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        }

        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        await using (scope)
        {
            await update.ExecuteAsync<UpdateResult>(new SetupProgressParametersV1(), new UpdateSetupStartDataV1(start.Value), c.Ct);
        }

        return PageResult.Redirect(SetupFrame.From(c) is { } key ? SetupFrame.AfterStep(key) : SetupFrame.Address);
    }

    // only the administrator who did base's first setup becomes the first owner: the oldest active administrator (an administrator invited or let in by the emergency access later never does)
    private async Task<bool> IsFirstAdminAsync(Guid person, CancellationToken ct) =>
        (await users.ListAsync(ct)).Where(p => p.Role == Base.Accounts.Roles.Admin && p.State == "active").OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).FirstOrDefault()?.Id == person;

    public override void Define(PageBody page)
    {
        page.Title("setup.start.title").Layout("narrow stack");
        var chosen = _chosen switch { SetupStartType.New => "new", SetupStartType.Takeover => "takeover", _ => "" };
        var children = new List<IComponent>
        {
            new ChoiceTiles("start", "setup.start.label", Form, [new Tile("new", "setup.start.new", "setup.start.new_line"), new Tile("takeover", "setup.start.takeover", "setup.start.takeover_line")], chosen),
            new ActionBar(null, null, new Button("setup.start.go", ButtonKind.Primary)),
        };
        page.Add(new Form(Path + Query, [.. children]));
        if (JularrSetup.Serves(BackupPath)) page.Add(new LinkButton(BackupPath, "setup.start.restore", ButtonKind.Quiet) { IconName = Ic.Archive });
    }

    // the step this page was opened from stays in the form's address, so the save leads on in the guided setup
    private string Query => _setupKey is { } key ? "?" + SetupFrame.Param + "=" + Uri.EscapeDataString(key) : "";
}

/// <summary>
/// The last step of Jularr's own setup (the old <c>/Setup/Overview</c>): what is still missing or does not work, each with the step that fixes it, then Finish. With something required missing the button
/// says "Finish anyway" and finishes all the same (the old wizard asked once more; the list above it is the question). Finishing opens the old host's pages too (its setup gate).
/// </summary>
[Page(Path, DownloadsPage.Permission, MaxBody = 1024)]
public sealed class SetupFinishPage(BaseSessionBridge bridge, ReadSetupProgressV1 read, CompleteSetupV1 complete) : Page
{
    public const string Path = "/admin/setup/finish";

    private SetupProgressV1? _progress;
    private string? _setupKey;

    public override async ValueTask Load(PageContext c)
    {
        _setupKey = SetupFrame.From(c);
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        _progress = await read.ExecuteAsync<SetupProgressV1>(new SetupProgressParametersV1(), c.Ct);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!long.TryParse(form.Get("version"), NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            await complete.ExecuteAsync<UpdateResult>(new SetupProgressParametersV1(), new FinishSetupDataV1(version, form.Get("accept") == "1"), c.Ct);
        }
        catch (DataValidationException exception)
        {
            // something changed since the page was shown (a step was done elsewhere, or a required thing went missing)
            return PageResult.Again(new Error(ErrorKind.Invalid, exception.Code, "The setup could not be finished.", TextKey: "setup.finish.err"));
        }

        return PageResult.Redirect(SetupFrame.From(c) is { } key ? SetupFrame.AfterStep(key) : "/");
    }

    public override void Define(PageBody page)
    {
        page.Title("setup.finish.title").Layout("narrow stack");
        if (_progress is not { } progress) return;
        if (progress.IsCompleted)
        {
            page.Add(Notice.Ok("setup.finish.done"));
            return;
        }

        var rows = progress.Blockers.Select(key => Row(key, true)).Concat(progress.Warnings.Select(key => Row(key, false))).ToArray();
        page.Add(rows.Length == 0 ? Notice.Ok("setup.finish.ready") : new Card(null, new RowList(rows)) { Flush = true });
        var missing = progress.Blockers.Length > 0;
        var action = Path + (_setupKey is { } key ? "?" + SetupFrame.Param + "=" + Uri.EscapeDataString(key) : "");
        page.Add(new Form(action,
            new HiddenField("version", progress.Version.ToString(CultureInfo.InvariantCulture)),
            new HiddenField("accept", missing ? "1" : "0"),
            new ActionBar(null, null, new Button(missing ? "setup.finish.anyway" : "setup.finish.go", missing ? ButtonKind.Danger : ButtonKind.Primary))));
    }

    // one open check: what it means, and the step that fixes it when that step is here
    private static ListRow Row(string key, bool blocks)
    {
        var text = new Compose((ref Html h) => CheckText(ref h, key));
        var step = StepOf(key);
        var link = step is not null && JularrSetup.Steps.FirstOrDefault(s => s.Key == step) is { } found && JularrSetup.Serves(found.Link) ? SetupFrame.Address + "?step=" + step : null;
        return new ListRow(new Lead(Ic.Alert, blocks ? "d" : null), text, null) { Href = link };
    }

    // the step of base's guided setup that fixes a check; none for what concerns the whole installation or has no page here yet
    public static string? StepOf(string check) => check.Split('.')[0] switch
    {
        "storage" => "storage",
        "takeover" => "takeover",
        "modules" => "features",
        "library" => "libraries",
        "requests" => "requests",
        "indexer" => "sources",
        "tmdb" or "tvdb" or "igdb" or "anilist" => "providers",
        _ => null,
    };

    // a library check names its media ("Films: no library yet"); every other check has its own sentence
    internal static void CheckText(ref Html h, string key)
    {
        var parts = key.Split('.');
        if (parts is ["library", "type" or "subtype", var media])
        {
            RequestRulesPage.MediaName(ref h, media);
            h.Text(": ");
            h.T("setup.check.library");
            return;
        }

        var text = "setup.check." + key.ToLowerInvariant();
        if (h.Texts.Has(text)) h.T(text); else h.Text(key);
    }
}
