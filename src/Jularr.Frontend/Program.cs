using Jularr.Backend.Service.Core;
using Jularr.Frontend.Framework;
using Jularr.Frontend.OneProgram;

var builder = WebApplication.CreateBuilder(args);
JularrHost.AddServices(builder);

// The status page hands its addresses to the application at the moment the application's own server is about to bind them.
var handover = new StartupHandover();
handover.Install(builder);
var app = builder.Build();

// The configured addresses answer from here on with a status page (503, "Jularr wird aktualisiert") while the backup and the migrations run;
// the application takes them over when the database is current. A failed update was rolled back and leaves the maintenance page only.
var startup = await StartupStatusServer.StartAsync(args);
DatabaseUpgradeFailure? upgradeFailure;
try
{
    upgradeFailure = await JularrHost.PrepareDatabaseAsync(app, startup.Status.Report, startup.Stopping);
}
catch (OperationCanceledException) when (startup.Stopping.IsCancellationRequested)
{
    // Stopped while updating: nothing is left running.
    await app.DisposeAsync();
    await startup.DisposeAsync();
    return;
}

if (upgradeFailure is not null)
{
    startup.Status.Fail(upgradeFailure);
    await app.DisposeAsync();
    await startup.WaitForShutdownAsync();
    await startup.DisposeAsync();
    return;
}

startup.Status.Starting();
handover.Arm(async () =>
{
    await startup.StopAsync();
    await startup.DisposeAsync();
});

JularrHost.UsePipeline(app);
app.Run();

public partial class Program;
