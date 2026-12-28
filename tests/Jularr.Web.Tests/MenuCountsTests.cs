using Base.Ui;
using Jularr.Web.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jularr.Web.Tests;

/// <summary>The numbers of the administration's menu: given from memory, read again in the background when they are old, and counted as the pages they lead to count.</summary>
public sealed class MenuCountsTests
{
    private static Place At(string path) => JularrWebHost.Options.Places.Single(p => p.Path == path);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task TheNumbersComeFromMemoryAndAreReadAgainWhenOld()
    {
        var clock = new Clock();
        var reads = 0;
        var told = 0;
        var counts = new MenuCounts(_ => Task.FromResult(new MenuNumbers(Math.Min(++reads, 2), 5)), clock, NullLogger<MenuCounts>.Instance, () => told++);

        Assert.True(counts.For(At(WantedPage.Path), null!).IsNone);
        Assert.Equal(0, reads);                                             // a place without a number asks for nothing
        Assert.True(counts.For(At(ActivityPage.Path), null!).IsNone);       // the first page does not wait
        await counts.Reading;
        Assert.Equal(1, counts.For(At(ActivityPage.Path), null!).Count);
        Assert.Equal(5, counts.For(At(RequestReviewPage.Path), null!).Count);
        Assert.Equal(1, reads);

        clock.Now += MenuCounts.Fresh;
        Assert.Equal(1, counts.For(At(ActivityPage.Path), null!).Count);    // the kept number at once, the new one after the read
        await counts.Reading;
        Assert.Equal(2, counts.For(At(ActivityPage.Path), null!).Count);
        Assert.Equal(2, told);                                              // the open pages are told that a number changed

        clock.Now += MenuCounts.Fresh;
        counts.For(At(ActivityPage.Path), null!);
        await counts.Reading;
        Assert.Equal(3, reads);
        Assert.Equal(2, told);                                              // and not when it is the same
    }

    [Fact]
    public async Task AFailedReadKeepsTheNumbersAndIsNotRepeatedAtOnce()
    {
        var clock = new Clock();
        var reads = 0;
        var counts = new MenuCounts(_ => ++reads == 1 ? Task.FromResult(new MenuNumbers(3, 0)) : throw new InvalidOperationException("away"), clock, NullLogger<MenuCounts>.Instance);
        counts.For(At(ActivityPage.Path), null!);
        await counts.Reading;
        clock.Now += MenuCounts.Fresh;
        counts.For(At(ActivityPage.Path), null!);
        await counts.Reading;
        Assert.Equal(3, counts.For(At(ActivityPage.Path), null!).Count);
        Assert.Equal(2, reads);
    }

    [Fact]
    public async Task TheMenuShowsTheFailedTasksAndTheOpenRequests()
    {
        await using var db = await TestDatabase.CreateAsync();
        await JularrSchema.InstallAsync(db);
        await using var app = await DownloadsPageTests.StartAsync(db);
        var (admin, _) = await DownloadsPageTests.PeopleAsync(app, db);
        await db.ExecAsync("""
            INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId", "FinishedAt") VALUES (3, 4, now()), (3, 4, now());
            INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId", "ProgressPercent", "StartedAt") VALUES (5, 2, 40, now());
            INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (701, 1, 'A Made-Up Film');
            INSERT INTO "AcquisitionRequests" ("WorkId", "RequestedByAccountId", "UiLocaleId")
                SELECT 701, (SELECT min("Id") FROM "Accounts"), (SELECT "Id" FROM "UiLocales" WHERE "Locale" = 'en');
            INSERT INTO "InstanceModules" ("Key", "IsEnabled") VALUES ('Requests', TRUE) ON CONFLICT ("Key") DO UPDATE SET "IsEnabled" = TRUE;
            """);
        Assert.Equal(new MenuNumbers(2, 1), await MenuCountsData.ReadAsync(db.Connection, TestContext.Current.CancellationToken));

        await DownloadsPageTests.GetAsync(app, ActivityPage.Path, admin);           // the first page starts the read
        await ((MenuCounts)app.Services.GetRequiredService<IMenuBadges>()).Reading;
        var (_, body) = await DownloadsPageTests.GetAsync(app, ActivityPage.Path, admin);
        Assert.Contains("nav-badge", body);

        await db.ExecAsync("""UPDATE "InstanceModules" SET "IsEnabled" = FALSE WHERE "Key" = 'Requests';""");
        Assert.Equal(new MenuNumbers(2, 0), await MenuCountsData.ReadAsync(db.Connection, TestContext.Current.CancellationToken));
        await app.StopAsync();
    }
}
