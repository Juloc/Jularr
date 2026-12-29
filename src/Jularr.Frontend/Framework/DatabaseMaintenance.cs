using System.Globalization;
using Jularr.Backend.Service.Core;
using Jularr.Frontend.Localization;

namespace Jularr.Frontend.Framework
{
    // What Jularr serves when the database update at its start failed (StartupStatusServer, which also answers while the update runs): no
    // application, no database, one page on the configured addresses that answers every request with 503 and names the migration. The update
    // was rolled back, so the previous version can be started again. The process stays up (rather than exiting) so a reverse proxy shows this page instead of a bad gateway and a restart policy does not
    // repeat the backup and the failing update in a loop; fixing it means starting the previous or a corrected version.
    public static class DatabaseMaintenance
    {
        public static async Task RunAsync(string[] args, DatabaseUpgradeFailure failure, CancellationToken cancellationToken = default)
        {
            await using var server = await StartupStatusServer.StartAsync(args, cancellationToken);
            server.Status.Fail(failure);
            await server.WaitForShutdownAsync(cancellationToken);
        }

        private static readonly string[] HintCodes = ["backup_version_mismatch", "backup_disk_full", "backup_auth_failed", "backup_tool_missing", "backup_timeout", "backup_folder_unusable"];

        // A code that has its own text and to-do wins over the step: a refusal is not a failed migration, and nothing was rolled back.
        // Everything else falls back to the step (the backup, the baseline or a migration) with the generic to-do.
        private static readonly Dictionary<string, string> CodeKeys = new(StringComparer.Ordinal)
        {
            ["database_newer"] = "databaseNewer",
            ["history_mismatch"] = "historyMismatch",
            ["changed_during_backup"] = "changedDuringBackup",
            ["install_failed"] = "installFailed",
            ["database_unreachable"] = "databaseUnreachable",
            ["database_error"] = "databaseError",
            ["new_pages_failed"] = "newPages"
        };

        // The text and the to-do for a failure, German as the catalog ships it. Pure; the page only encodes them.
        internal static (string Text, string Todo) Describe(DatabaseUpgradeFailure failure)
        {
            ArgumentNullException.ThrowIfNull(failure);
            if (failure.Code is { } code && CodeKeys.TryGetValue(code, out var key))
            {
                return (Text("maintenance.databaseUpdate.text." + key), Text("maintenance.databaseUpdate.todo." + key));
            }

            var text = failure.Migration switch
            {
                "backup" => Text("maintenance.databaseUpdate.text.backup"),
                var step when step.StartsWith("baseline", StringComparison.Ordinal) => Text("maintenance.databaseUpdate.text.baseline"),
                var step => string.Format(CultureInfo.InvariantCulture, Text("maintenance.databaseUpdate.text.migration"), step)
            };
            return (text, Text("maintenance.databaseUpdate.todo"));
        }

        // The page, in German and self-contained like the status page (same inline styles and mark, no asset, no reload: the 503 server could not
        // serve one anyway): what failed (the backup, the baseline or a migration), what to do, and for a known tool code one short hint. The
        // reason and the exception message stay in the log; they can hold paths.
        public static string Page(DatabaseUpgradeFailure failure)
        {
            ArgumentNullException.ThrowIfNull(failure);
            var encoder = StartupStatusPage.Encoder;
            var title = Text("maintenance.databaseUpdate.title");
            var (text, todo) = Describe(failure);
            var hint = failure.Code is { } code && HintCodes.Contains(code, StringComparer.Ordinal)
                ? $"<p class=\"hint\">{encoder.Encode(Text("maintenance.databaseUpdate.hint." + code))}</p>"
                : "";

            return $$"""
                <!DOCTYPE html>
                <html lang="de" dir="ltr">
                <head>
                <meta charset="utf-8" />
                <meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover" />
                <meta name="color-scheme" content="light dark" />
                <title>{{encoder.Encode(title)}}</title>
                <style>{{StartupStatusPage.Styles}}{{FailureStyles}}</style>
                </head>
                <body>
                <main data-error-code="503">
                <div class="mark mark--failed" aria-hidden="true">{{StartupStatusPage.Mark()}}</div>
                <h1>{{encoder.Encode(title)}}</h1>
                <p class="text" role="alert">{{encoder.Encode(text)}}</p>
                {{hint}}
                <p class="todo">{{encoder.Encode(todo)}}</p>
                </main>
                </body>
                </html>
                """;
        }

        // On top of the status page's styles: the mark stands still and turns muted, the hint is a soft panel, the to-do line stands out.
        private const string FailureStyles = """
            .mark--failed{animation:none;color:var(--muted)}
            .hint{margin:18px 0 0;padding:12px 16px;max-width:440px;border:1px solid var(--border);border-radius:12px;background:var(--surface);color:var(--accent-text);font-size:14px;line-height:1.5}
            .todo{margin:22px 0 0;max-width:440px;font-size:15px;font-weight:600;line-height:1.55;text-wrap:balance}
            """;

        // The German texts, parsed once on first use: the status and failure pages answer every request (no sign-in) and the start page reloads every
        // few seconds, so a lookup must not read and parse all catalogs again.
        private static readonly Lazy<IReadOnlyDictionary<string, (string English, string Text)>> German = new(() =>
            UiCatalogs.Load().FirstOrDefault(catalog => catalog.Locale == "de")?.Texts ?? new Dictionary<string, (string English, string Text)>());

        // The cached German catalog; the same instance on every call.
        public static IReadOnlyDictionary<string, (string English, string Text)> GermanTexts => German.Value;

        // German as the catalog ships it, English when the catalog lacks the text.
        internal static string Text(string key) =>
            German.Value.GetValueOrDefault(key).Text is { Length: > 0 } german
                ? german
                : UiResources.English.First(resource => resource.Key == key).EnglishText;
    }
}
