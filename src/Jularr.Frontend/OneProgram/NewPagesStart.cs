using Jularr.Backend.Service.Core;
using Jularr.Web;

namespace Jularr.Frontend.OneProgram;

// The start of the new pages, after the old database update and before anything answers: base's migrations (with one backup before them), its start and
// the people. A failure leaves the maintenance page, like a failed update; the program does not start with half of it.
public sealed class NewPagesStart
{
    private WebApplication? _app;
    private Action<DatabaseUpgradeProgress>? _progress;
    private DatabaseUpgradeFailure? _backupFailure;

    // Base asks this right before its first pending migration (BaseAppOptions.BeforeMigrations).
    public async Task BackUpAsync(IReadOnlyList<string> pending, CancellationToken ct)
    {
        var app = _app ?? throw new InvalidOperationException("The new pages are started through RunAsync.");
        _progress?.Invoke(new DatabaseUpgradeProgress(DatabaseUpgradePhase.BackingUp));
        try
        {
            await DatabaseUpgrade.BackUpOnceAsync(app.Services, ct);
        }
        catch (DatabaseUpgradeException exception)
        {
            _backupFailure = new DatabaseUpgradeFailure(exception.Migration, exception.Reason, exception.Code);
            throw;
        }

        _progress?.Invoke(new DatabaseUpgradeProgress(DatabaseUpgradePhase.PreparingPages));
    }

    public async Task<DatabaseUpgradeFailure?> RunAsync(WebApplication app, Action<DatabaseUpgradeProgress>? progress, CancellationToken ct)
    {
        _app = app;
        _progress = progress;
        try
        {
            progress?.Invoke(new DatabaseUpgradeProgress(DatabaseUpgradePhase.PreparingPages));
            await JularrWebHost.PrepareAsync(app, ct, importPeople: true);
            await app.Services.GetRequiredService<OneSignIn>().CatchUpAsync(app.Services.GetRequiredService<PersonChangeAccounts>(), ct);
            return null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            app.Logger.LogCritical(exception, "The new pages could not be prepared. Jularr does not start and serves a maintenance page; with {Setting} off it starts as before.", NewPages.Setting);
            return _backupFailure ?? new DatabaseUpgradeFailure("pages", exception.Message, "new_pages_failed");
        }
    }
}
