using Base.Service;
using Base.Ui;
using Jularr.Web.Pages;
using Npgsql;

namespace Jularr.Web;

/// <summary>
/// The numbers of the administration's menu that ask for a person: tasks that need help (Activity) and open requests (the requests' page). base asks for them on every page and wants the answer from memory, so an answer older than
/// <see cref="Fresh"/> starts one read in the background and the kept numbers are given at once: a page never waits, and nothing is read while nobody is in the administration.
/// </summary>
// both are red, base's look for "needs a look"; the calm numbers of the agreed menu (wanted titles, open downloads, libraries) use base's quiet count, which comes with the base that has the menu's headings
public sealed class MenuCounts(Func<CancellationToken, Task<MenuNumbers>> read, TimeProvider time, ILogger<MenuCounts> log, Action? changed = null) : IMenuBadges
{
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(10);

    private volatile MenuNumbers _numbers = new(0, 0);
    private long _nextRead;       // the time in ticks from which the numbers are old
    private int _reading;

    /// <summary>The read that runs or ran last (for the tests).</summary>
    public Task Reading { get; private set; } = Task.CompletedTask;

    public MenuBadge For(Place place, Caller caller)
    {
        if (place.Path != ActivityPage.Path && place.Path != RequestReviewPage.Path) return MenuBadge.None;
        var numbers = _numbers;      // taken before the read starts: the page has the kept ones, however fast it is
        if (time.GetUtcNow().UtcTicks >= Volatile.Read(ref _nextRead) && Interlocked.Exchange(ref _reading, 1) == 0) Reading = Task.Run(ReadAsync);
        return MenuBadge.Of(place.Path == ActivityPage.Path ? numbers.TasksNeedingHelp : numbers.OpenRequests);
    }

    private async Task ReadAsync()
    {
        try
        {
            using var stop = new CancellationTokenSource(Longest);
            var before = _numbers;
            var numbers = await read(stop.Token);
            _numbers = numbers;
            if (numbers != before) changed?.Invoke();      // the pages that are open take the new numbers without a reload (MenuCountsLive, decision 1040 of base)
        }
        catch (Exception e) when (e is not OutOfMemoryException) { log.LogWarning(e, "The numbers of the menu could not be read; the last ones stay."); }
        finally
        {
            Volatile.Write(ref _nextRead, (time.GetUtcNow() + Fresh).UtcTicks);      // after a failure too, so a database that is away is not asked by every page
            Volatile.Write(ref _reading, 0);
        }
    }
}

public sealed record MenuNumbers(int TasksNeedingHelp, int OpenRequests);

/// <summary>Reads the numbers in Jularr's own tables, by the rules of the pages they lead to (<c>ReadActivitySummaryV1.TaskHelpCount</c>, <c>ReadRequestsSummaryV1.OpenCount</c>).</summary>
public static class MenuCountsData
{
    public static async Task<MenuNumbers> ReadAsync(string connection, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT
                (SELECT count(*)::integer
                    FROM public."OperationQueueStates" AS state
                    JOIN public."Operations" AS operation ON operation."Id" = state."OperationId"
                    WHERE operation."OperationTypeId" <> 2 AND state."ActivityFilterTypeId" IN (4, 6)),
                (SELECT count(*)::integer
                    FROM public."AcquisitionRequests"
                    WHERE "AcquisitionRequestStatusTypeId" = 1
                        AND EXISTS (SELECT 1 FROM public."InstanceModules" WHERE "Key" = 'Requests' AND "IsEnabled"))
            """, conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return new(reader.GetInt32(0), reader.GetInt32(1));
    }
}
