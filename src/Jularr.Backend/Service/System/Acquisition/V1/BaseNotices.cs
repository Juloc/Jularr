using Base.Accounts;
using Base.Data;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Shared;
using Npgsql;

namespace Jularr.Backend.Service.System.Acquisition.V1
{
    // A notice into base's own notifications of this database (the bell of the base host). Without base's data source (tests) nothing is sent.
    internal sealed class BaseNotices(NpgsqlDataSource? database)
    {
        public bool IsAvailable => database is not null;

        // Any other notice; one with the same kind and key replaces the earlier one.
        public async Task SendAsync(Guid person, NotificationDraft draft, CancellationToken ct)
        {
            await using var tx = await SqlTx.BeginAsync(database!, ct);
            await NotificationStore.AddAsync(tx, person, BaseHostIdentity.AppId, draft, ct);
            await tx.CommitAsync(ct);
        }

        // The same key replaces the earlier notice, so a repeat after a crash tells nothing twice.
        public async Task SendAvailableAsync(RequestNoticeData request, CancellationToken ct)
        {
            var body = request.Locale.StartsWith("de", StringComparison.OrdinalIgnoreCase) ? "Jetzt verfügbar." : "Available now.";
            var title = request.CanonicalTitle.Length <= NotificationRules.MaxTitle ? request.CanonicalTitle : request.CanonicalTitle[..NotificationRules.MaxTitle];
            var draft = new NotificationDraft("request.available", title, body, "/requests", "ok", "request-" + request.Id);
            await using var tx = await SqlTx.BeginAsync(database!, ct);
            await NotificationStore.AddAsync(tx, request.BaseUserId, BaseHostIdentity.AppId, draft, ct);
            await tx.CommitAsync(ct);
        }
    }
}
