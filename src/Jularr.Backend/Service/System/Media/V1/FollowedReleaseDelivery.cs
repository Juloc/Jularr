using Base.Accounts;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.System.Acquisition.V1;
using Jularr.Integrations.Logic.MusicBrainz;
using Npgsql;

namespace Jularr.Backend.Service.System.Media.V1
{
    // What happens with new proposals: the bell, and for artists that load at once the request.
    internal sealed class FollowedReleaseDelivery(MetadataCatalog catalog, BaseNotices notices, AcquisitionSearchSignal searchSignal)
    {
        private const string Kind = "music.new-release";

        // One notice per profile for all that is new since the last one; the bell is base's (see BaseNotices).
        public async Task NotifyAsync(LogicContext context, CancellationToken ct)
        {
            if (!notices.IsAvailable)
            {
                return;
            }

            var due = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadDueReleaseNoticesAsync(token), ct, mode: SqlAccessMode.ReadOnly);
            foreach (var mine in due.GroupBy(item => (item.ProfileId, item.BaseUserId)))
            {
                var items = mine.ToArray();
                try
                {
                    await notices.SendAsync(mine.Key.BaseUserId, Draft(items), ct);
                }
                catch (NpgsqlException)
                {
                    // Base's notifications cannot be written now; the next pass tries again.
                    return;
                }

                await context.ExecuteBatchAsync(async (ctx, token) =>
                {
                    await ctx.MarkReleaseNoticesSentAsync(new FollowedReleaseListData([.. items.Select(item => item.Id)]), token);
                    return true;
                }, ct);
            }
        }

        private static NotificationDraft Draft(IReadOnlyList<FollowedReleaseNoticeData> items)
        {
            var german = items[0].Locale.StartsWith("de", StringComparison.OrdinalIgnoreCase);
            var artists = string.Join(", ", items.Select(item => item.ArtistName).Distinct());
            var title = items.Count == 1 ? items[0].Title : german ? $"{items.Count} neue Veröffentlichungen" : $"{items.Count} new releases";
            var body = (german ? "Neu von " : "New from ") + artists + ".";
            // A key per newest proposal: sent again after a crash, it replaces itself.
            return new NotificationDraft(Kind, Cut(title, NotificationRules.MaxTitle), Cut(body, NotificationRules.MaxBody), null, "info",
                "follow-" + items[0].ProfileId + "-" + items.Max(item => item.Id));
        }

        private static string Cut(string text, int length) => text.Length <= length ? text : text[..length];

        // The same way a request of that person goes: the title, exclusions, then the request with its rules, limit and approval. What is refused stays a proposal.
        public async Task LoadAsync(LogicContext context, CancellationToken ct)
        {
            var due = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadDueReleaseLoadsAsync(token), ct, mode: SqlAccessMode.ReadOnly);
            foreach (var item in due)
            {
                try
                {
                    await RequestAsync(context, item, ct);
                }
                catch (ServiceUnavailableException)
                {
                    // A provider is away: the next pass tries again.
                    continue;
                }
                catch (Exception exception) when (exception is DataValidationException or KeyNotFoundException)
                {
                    // Blocked, over the limit or not for this profile.
                }

                await context.ExecuteBatchAsync(async (ctx, token) =>
                {
                    await ctx.MarkReleaseLoadTriedAsync(new FollowedReleaseListData([item.Id]), token);
                    return true;
                }, ct);
            }
        }

        private async Task RequestAsync(LogicContext context, FollowedReleaseLoadData item, CancellationToken ct)
        {
            var released = item.FirstReleaseDate is { Length: >= 4 } date && int.TryParse(date.AsSpan(0, 4), out var year) ? year : (int?)null;
            var result = new MetadataSearchResultV1(MusicMetadata.Namespace, item.ReleaseGroupId, item.Title, null, released, null, null, item.ArtistName,
                MusicBrainzClient.CoverUrl(item.ReleaseGroupId));
            var works = await MetadataCatalog.KeepAsync(context, MediaType.Music, null, [result], ct);
            var workId = works.Single().WorkId!.Value;
            await context.ExecuteBatchAsync(async (ctx, token) => { await ctx.RequireWorkNotExcludedAsync(workId, token); return true; }, ct);
            workId = await catalog.PrepareRequestAsync(context, workId, item.ProfileId, ct);
            var (_, newlyApproved) = await context.ExecuteBatchAsync((ctx, token) => ctx.CreateAcquisitionRequestAsync(new AcquisitionRequestCreationData(workId, item.ProfileId,
                item.AccountId, item.UiLocaleId, null, null, item.IsOwner), token), ct);
            if (newlyApproved)
            {
                searchSignal.RequestSearch();
            }
        }
    }
}
