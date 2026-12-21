using System.Globalization;
using System.Security;
using Base.Core;
using Base.Service;
using Base.Ui;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.User.Statistics.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Statistics.V1;

namespace Jularr.Web.Pages;

/// <summary>
/// Statistics (stage 2, user page): the person's own history in numbers for a period (<c>?days=</c> 7, 30 (the default), 365 or 0 for all of it), read-only.
/// The numbers stand in one <see cref="NumberTrio"/> (time in the player, sessions, retro games), what was finished per kind in <see cref="Facts"/>, and the most played titles as rows.
/// Every signed-in role may open it (<see cref="Permissions.Session"/>); the backend checks <c>profile.media.read</c> and the modules Library and Statistics for the mapped account, a person with no mapped account gets "no account",
/// and with a module off the page says so. Data: <see cref="ReadProfileStatisticsV1"/> inside <see cref="BaseSessionBridge"/>.
/// </summary>
// the mapped account (two trips through the session bridge) and the one read
[Page(Path, Permissions.Session), Budget(Trips = 4)]
public sealed class StatisticsPage(BaseSessionBridge bridge, ReadProfileStatisticsV1 read) : Page
{
    public const string Path = "/statistics";
    public const int DefaultDays = 30;
    private static readonly int[] Periods = [7, DefaultDays, 365, 0];

    private int _days = DefaultDays;
    private bool _off;
    private ProfileStatisticsV1? _statistics;

    /// <summary>The period a <c>?days=</c> value names: one of 7, 30, 365 or 0 (all); anything else is 30.</summary>
    public static int DaysOf(int? value) => value is { } days && Periods.Contains(days) ? days : DefaultDays;

    /// <summary>Whole hours and the minutes left of a duration in milliseconds.</summary>
    public static (int Hours, int Minutes) HoursOf(long milliseconds)
    {
        var time = TimeSpan.FromMilliseconds(Math.Max(0, milliseconds));
        return ((int)Math.Min(int.MaxValue, (long)time.TotalHours), time.Minutes);
    }

    public override async ValueTask Load(PageContext c)
    {
        _days = DaysOf(c.QueryInt("days"));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        try { _statistics = await read.ExecuteAsync<ProfileStatisticsV1>(new ReadStatisticsParametersV1(_days), c.Ct); }
        catch (SecurityException) { _off = true; }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    public override void Define(PageBody page)
    {
        page.Title("statistics.title");
        page.Place(Path);
        page.Add(new Tabs("statistics.periods", [.. Periods.Select(days => new NavLink(Path + "?days=" + days.ToString(CultureInfo.InvariantCulture),
            "statistics.period." + days.ToString(CultureInfo.InvariantCulture), days == _days))]));
        if (_off || _statistics is not { } statistics) { page.Add(new EmptyState(Ic.Activity, "statistics.off", "statistics.off_text")); return; }

        page.Add(new NumberTrio(
            new TrioItem(Hours(statistics.WatchedMs), new T("statistics.watched")),
            new TrioItem(new Compose((ref Html h) => h.Number((int)Math.Min(int.MaxValue, statistics.Sessions))), new T("statistics.sessions")),
            new TrioItem(Hours(statistics.GamePlayedMs), new T("statistics.games"))));
        if (statistics.Completed.Count > 0)
        {
            page.Add(new Card("statistics.completed", new Facts([.. statistics.Completed.Select(item => (CompletedKey(item.MediaTypeId),
                (IComponent)new Compose((ref Html h) => h.Number((int)Math.Min(int.MaxValue, item.Count)))))])));
        }
        if (statistics.TopWorks.Count == 0) { page.Add(new EmptyState(Ic.Activity, "statistics.empty", "statistics.empty_text")); return; }
        page.Add(new Card("statistics.top", new RowList(statistics.TopWorks.Select(work => (IComponent)new ListRow(null, new Text(work.Title), Hours(work.DurationMs))
        {
            Href = "/Details/" + work.WorkId.ToString(CultureInfo.InvariantCulture),
        }))) { Flush = true });
    }

    /// <summary>The label of the finished count of a kind (the kinds the service counts).</summary>
    public static string CompletedKey(MediaType type) => type switch
    {
        MediaType.Movie => "statistics.completed.movie",
        MediaType.Series => "statistics.completed.series",
        MediaType.Book => "statistics.completed.book",
        MediaType.Music => "statistics.completed.music",
        _ => "statistics.completed.game",
    };

    private static Compose Hours(long milliseconds)
    {
        var (hours, minutes) = HoursOf(milliseconds);
        return new Compose((ref Html h) => h.T("statistics.hours", ("h", hours), ("m", minutes)));
    }
}
