using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Media.V1;

namespace Jularr.Web.Pages;

/// <summary>What the two posts of a game's title page share: the title of the address, the mapped account and the way back to the page.</summary>
internal static class GameTitleDoors
{
    public static async ValueTask<PageResult> RunAsync(PageContext c, FormData form, BaseSessionBridge bridge, ReadWorkV1 read, Func<WorkDetailsV1, WorkParametersV1, bool, ValueTask> change)
    {
        var missing = PageResult.Fail(Error.NotFound("title_not_found", "No such title."));
        if (!long.TryParse(c.Route("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return missing;
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) return PageResult.Fail(Error.Forbidden("no_account"));
        try
        {
            var title = new WorkParametersV1(id);
            var work = await read.ExecuteAsync<WorkDetailsV1>(title, c.Ct);
            if (work.MediaTypeId != MediaType.Game) return missing;
            await change(work, title, form.Get("on") == "1");
        }
        catch (KeyNotFoundException) { return missing; }
        catch (SecurityException) { return missing; }
        catch (UnauthorizedAccessException) { return PageResult.Fail(Error.Forbidden("no_account")); }

        var back = RequestChecks.LocalOrNull(form.Get("from"));
        return PageResult.Redirect(TitlePage.Path + id.ToString(CultureInfo.InvariantCulture) + (back is null ? "" : "?from=" + Uri.EscapeDataString(back)));
    }
}

/// <summary>"Durchgespielt" of a game's title page: sets the title's finished mark (<c>on</c> = 1) or takes it away (0); the play time stays.</summary>
[Budget(Calls = 3, Trips = 10)]
[Page(TitlePage.Path + "{id}/finished", Base.Service.Permissions.Session, MaxBody = 1024, PostOnly = true)]
public sealed class GameFinishedPage(BaseSessionBridge bridge, ReadWorkV1 read, UpdateWorkProgressV1 progress) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override ValueTask<PageResult> Post(PageContext c, FormData form) => GameTitleDoors.RunAsync(c, form, bridge, read, async (_, title, on) =>
        await progress.ExecuteAsync<UpdateResult>(title, new UpdateWorkProgressDataV1(on ? ProgressAction.Watched : ProgressAction.Unwatched), c.Ct));

    public override void Define(PageBody page) { }
}

/// <summary>"Merken" of a game's title page: puts the title on the watchlist (<c>on</c> = 1) or takes it off (0).</summary>
[Budget(Calls = 3, Trips = 10)]
[Page(TitlePage.Path + "{id}/watchlist", Base.Service.Permissions.Session, MaxBody = 1024, PostOnly = true)]
public sealed class GameWatchlistPage(BaseSessionBridge bridge, ReadWorkV1 read, UpdateWatchlistV1 watchlist) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override ValueTask<PageResult> Post(PageContext c, FormData form) => GameTitleDoors.RunAsync(c, form, bridge, read, async (_, title, on) =>
        await watchlist.ExecuteAsync<UpdateResult>(title, new UpdateWatchlistDataV1(on), c.Ct));

    public override void Define(PageBody page) { }
}
