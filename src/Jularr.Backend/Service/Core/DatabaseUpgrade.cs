using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jularr.Backend.Service.Core
{
    // The step that failed (a migration name, "backup" or "baseline") and why; the reason is for the log, never for a page; the code (when known) is a safe short word the page may turn into a hint.
    public sealed record DatabaseUpgradeFailure(string Migration, string Reason, string? Code = null);

    // What the start of a new version is doing: looking at the database, making the backup, applying migrations (Done of Total).
    public enum DatabaseUpgradePhase { Checking, BackingUp, Migrating, PreparingPages }

    public sealed record DatabaseUpgradeProgress(DatabaseUpgradePhase Phase, int Done = 0, int Total = 0);

    // The database update at the start of a new version, run before the web host starts serving. The host calls it once; DatabaseBaseline
    // also runs as a hosted service, where a database that is current costs one version read.
    public static class DatabaseUpgrade
    {
        // Null when the database is current (after any migrations and their backup). A failed update was rolled back (or never began); it is logged
        // here and returned, and the caller serves its maintenance page instead of the application.
        // The progress callback is told each phase as it begins, for the status page shown while the start is busy.
        // The one backup before a second set of migrations of the same database (base's, when the new pages are switched on): the same folder, check and
        // retention as the update backup. None when this start already made one, or began with an empty database. Call only after RunAsync.
        public static async Task BackUpOnceAsync(IServiceProvider services, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(services);
            await services.GetRequiredService<DatabaseBaseline>().BackUpOnceAsync(cancellationToken);
        }

        public static async Task<DatabaseUpgradeFailure?> RunAsync(IServiceProvider services, CancellationToken cancellationToken = default, Action<DatabaseUpgradeProgress>? progress = null)
        {
            ArgumentNullException.ThrowIfNull(services);
            try
            {
                var baseline = services.GetRequiredService<DatabaseBaseline>();
                baseline.Progress = progress;
                progress?.Invoke(new DatabaseUpgradeProgress(DatabaseUpgradePhase.Checking));
                try
                {
                    await baseline.StartAsync(cancellationToken);
                }
                finally
                {
                    baseline.Progress = null;
                }

                return null;
            }
            catch (DatabaseUpgradeException exception)
            {
                var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Jularr.DatabaseUpgrade");
                logger.LogCritical(exception,
                    "Database update failed at {Migration}: {Reason}. Nothing was changed by the failed step; Jularr does not start and serves a maintenance page. If a backup was made before the update, it is in the backup folder.",
                    exception.Migration, exception.Reason);
                return new DatabaseUpgradeFailure(exception.Migration, exception.Reason, exception.Code);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // Anything else (a rejected command, a failed commit, a missing right): the status page must not vanish and a restart policy must not loop.
                var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Jularr.DatabaseUpgrade");
                logger.LogCritical(exception, "Database update stopped with an unexpected error. The database was not changed by the failed step; Jularr does not start and serves a maintenance page.");
                return new DatabaseUpgradeFailure("database", exception.Message, "database_error");
            }
        }
    }
}
