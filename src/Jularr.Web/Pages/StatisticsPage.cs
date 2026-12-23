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
/// Statistics: the person's own history in numbers for a period (<c>?days=</c> 7, 30 (the default), 365 or 0 for all of it) and for every medium (<see cref="StatisticsPage"/>) or one (<see cref="StatisticsKindPage"/>, <c>/statistics/{kind}</c>,
/// the word of a <see cref="LibraryKind"/>; an unknown one is 404), read-only. The numbers stand in one block of <see cref="Facts"/> (time in the player, sessions, what was finished, and retro games where they count), then the most played titles as rows of media.
/// Every signed-in role may open it (<see cref="Permissions.Session"/>); the backend checks <c>profile.media.read</c> and the modules Library and Statistics for the mapped account, a person with no mapped account gets "no account",
/// and with a module off the page says so. Data: <see cref="ReadProfileStatisticsV1"/> inside <see cref="BaseSessionBridge"/>.
/// </summary>
public abstract class StatisticsBase(BaseSessionBridge bridge, ReadProfileStatisticsV1 read, TextCatalog catalog) : Page
{
    public const int DefaultDays = 30;
    private static readonly int[] Periods = [7, DefaultDays, 365, 0];

    private int _days = DefaultDays;
    private bool _off;
    private ProfileStatisticsV1? _statistics;
    private LibraryKind? _kind;
    private DraftChoice _draft = null!;
    private TextSet _texts = TextSet.Empty;
    private int _size;

    /// <summary>The page's address for a medium and a period.</summary>
    public static string Address(LibraryKind? kind, int days) => StatisticsPage.Path + (kind is null ? "" : "/" + kind.Key) + (days == DefaultDays ? "" : "?days=" + days.ToString(CultureInfo.InvariantCulture));

    /// <summary>The period a <c>?days=</c> value names: one of 7, 30, 365 or 0 (all); anything else is 30.</summary>
    public static int DaysOf(int? value) => value is { } days && Periods.Contains(days) ? days : DefaultDays;

    /// <summary>Whole hours and the minutes left of a duration in milliseconds.</summary>
    public static (int Hours, int Minutes) HoursOf(long milliseconds)
    {
        var time = TimeSpan.FromMilliseconds(Math.Max(0, milliseconds));
        return ((int)Math.Min(int.MaxValue, (long)time.TotalHours), time.Minutes);
    }

    protected async ValueTask LoadKind(PageContext c, LibraryKind? kind)
    {
        _kind = kind;
        _draft = MediaPages.Draft(c);
        _texts = catalog.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);
        _size = await MediaSizes.OfAsync(c);
        _days = DaysOf(c.QueryInt("days"));
        await using var scope = await bridge.EnterAsync(c.Request.HttpContext, c.Ct);
        if (scope is null) { c.Fail(Error.Forbidden("no_account")); return; }
        var (types, subtypes) = MediaPages.Filter(kind);
        try { _statistics = await read.ExecuteAsync<ProfileStatisticsV1>(new ReadStatisticsParametersV1(_days, types, subtypes), c.Ct); }
        catch (SecurityException) { _off = true; }
        // an account without its one profile cannot use the user services: the same answer as no account
        catch (UnauthorizedAccessException) { c.Fail(Error.Forbidden("no_account")); }
    }

    public override void Define(PageBody page)
    {
        MediaPages.Head(page, "statistics.title", StatisticsPage.Path, _kind, _texts, _draft, k => Address(k, _days));
        page.Add(new Capsule("statistics.periods", [.. Periods.Select(days => new NavLink(Address(_kind, days), "statistics.period." + days.ToString(CultureInfo.InvariantCulture), days == _days))]));
        if (_off || _statistics is not { } statistics) { page.Add(new EmptyState(Ic.Activity, "statistics.off", "statistics.off_text")); return; }

        // every number in one block: the time and the sessions, what was finished, and retro games where they count (for all of the time)
        IComponent Count(long value) => new Compose((ref Html h) => h.Number((int)Math.Min(int.MaxValue, value)));
        var facts = new List<(string, IComponent)> { ("statistics.watched", Hours(statistics.WatchedMs)), ("statistics.sessions", Count(statistics.Sessions)) };
        facts.AddRange(statistics.Completed.Select(item => (CompletedKey(item.MediaTypeId), Count(item.Count))));
        if (_kind is null || _kind.Type == MediaType.Game) facts.Add(("statistics.games", Hours(statistics.GamePlayedMs)));
        page.Add(new Card(null, new Facts([.. facts]) { Cells = true }));
        if (statistics.TopWorks.Count == 0) { page.Add(new EmptyState(Ic.Activity, "statistics.empty", "statistics.empty_text")); return; }
        page.Add(new MediaItemList([.. statistics.TopWorks.Select(work => new MediaItem(work.Title, MediaCards.DetailsHref(work.WorkId))
        {
            Image = MediaCards.Image(work.PosterUrl, MediaCards.PosterWidth), Sources = MediaCards.Sources(work.PosterUrl, MediaCards.PosterWidth), Kind = MediaCards.KindWord(_texts, work.MediaTypeId, work.MediaSubtypeId),
            KindIcon = MediaCards.KindIcon(work.MediaTypeId, work.MediaSubtypeId), KindAsIcon = _kind is null, Line = Hours(work.DurationMs),
        })]) { TitleKey = "statistics.top", Beside = true, Size = _size, EagerFirst = MediaListQuery.FirstSeen });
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

// the mapped account (two trips through the session bridge), the kept size and the one read
[Page(Path, Permissions.Session), Budget(Trips = 6)]
public sealed class StatisticsPage(BaseSessionBridge bridge, ReadProfileStatisticsV1 read, TextCatalog catalog) : StatisticsBase(bridge, read, catalog)
{
    public const string Path = "/statistics";

    public override ValueTask Load(PageContext c) => LoadKind(c, null);
}

[Page(StatisticsPage.Path + "/{kind}", Permissions.Session), Budget(Trips = 6)]
public sealed class StatisticsKindPage(BaseSessionBridge bridge, ReadProfileStatisticsV1 read, TextCatalog catalog) : StatisticsBase(bridge, read, catalog)
{
    public override ValueTask Load(PageContext c)
    {
        if (LibraryKind.TryRead(c.Route("kind"), out var kind)) return LoadKind(c, kind);
        c.Fail(Error.NotFound("statistics_kind_not_found", "No such kind."));
        return ValueTask.CompletedTask;
    }
}
