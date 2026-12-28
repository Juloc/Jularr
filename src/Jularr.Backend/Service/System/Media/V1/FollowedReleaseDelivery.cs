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
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Jularr.Backend.Service.System.Media.V1
{
    // What happens with new proposals: the bell, and for artists and series that load at once the request.
    internal sealed class FollowedReleaseDelivery(MetadataCatalog catalog, BaseNotices notices, AcquisitionSearchSignal searchSignal, ILogger logger)
    {
        // One notice per profile for all that is new since the last one; the bell is base's (see BaseNotices).
        public Task NotifyAsync(LogicContext context, CancellationToken ct) => SendNoticesAsync(context, (ctx, token) => ctx.ReadDueReleaseNoticesAsync(token), Draft,
            (ctx, ids, token) => ctx.MarkReleaseNoticesSentAsync(new FollowedReleaseListData(ids), token), ct);

        // The same for the new episodes of followed audio play series.
        public Task NotifyEpisodesAsync(LogicContext context, CancellationToken ct) => SendNoticesAsync(context, (ctx, token) => ctx.ReadDueEpisodeNoticesAsync(token), EpisodeDraft,
            (ctx, ids, token) => ctx.MarkEpisodeNoticesSentAsync(new AudioSeriesProposalListData(ids), token), ct);

        // The same for the new audiobooks of followed book authors.
        public Task NotifyAudiobooksAsync(LogicContext context, CancellationToken ct) => SendNoticesAsync(context, (ctx, token) => ctx.ReadDueAudiobookNoticesAsync(token), AudiobookDraft,
            (ctx, ids, token) => ctx.MarkAudiobookNoticesSentAsync(new BookAuthorProposalListData(ids), token), ct);

        private async Task SendNoticesAsync(LogicContext context, Func<LogicContext, CancellationToken, Task<IReadOnlyList<FollowedReleaseNoticeData>>> read,
            Func<IReadOnlyList<FollowedReleaseNoticeData>, NotificationDraft> draft, Func<LogicContext, long[], CancellationToken, Task> mark, CancellationToken ct)
        {
            if (!notices.IsAvailable)
            {
                return;
            }

            var due = await context.ExecuteBatchAsync(read, ct, mode: SqlAccessMode.ReadOnly);
            foreach (var mine in due.GroupBy(item => (item.ProfileId, item.BaseUserId)))
            {
                var items = mine.ToArray();
                try
                {
                    await notices.SendAsync(mine.Key.BaseUserId, draft(items), ct);
                }
                catch (NpgsqlException exception)
                {
                    // Base's notifications cannot be written now; the next pass tries again.
                    logger.LogWarning(exception, "The notice of new releases was not written; the next run tries again.");
                    return;
                }

                await context.ExecuteBatchAsync(async (ctx, token) =>
                {
                    await mark(ctx, [.. items.Select(item => item.Id)], token);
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
            return new NotificationDraft("music.new-release", Cut(title, NotificationRules.MaxTitle), Cut(body, NotificationRules.MaxBody), null, "info",
                "follow-" + items[0].ProfileId + "-" + items.Max(item => item.Id));
        }

        // "ArtistName" is the series here.
        private static NotificationDraft EpisodeDraft(IReadOnlyList<FollowedReleaseNoticeData> items)
        {
            var german = items[0].Locale.StartsWith("de", StringComparison.OrdinalIgnoreCase);
            var series = string.Join(", ", items.Select(item => item.ArtistName).Distinct());
            var title = items.Count == 1 ? items[0].Title : german ? $"{items.Count} neue Folgen" : $"{items.Count} new episodes";
            var body = (items.Count == 1 ? german ? "Neue Folge von " : "New episode of " : german ? "Neue Folgen von " : "New episodes of ") + series + ".";
            return new NotificationDraft("audiobooks.new-episode", Cut(title, NotificationRules.MaxTitle), Cut(body, NotificationRules.MaxBody), null, "info",
                "follow-series-" + items[0].ProfileId + "-" + items.Max(item => item.Id));
        }

        // "ArtistName" is the author here.
        private static NotificationDraft AudiobookDraft(IReadOnlyList<FollowedReleaseNoticeData> items)
        {
            var german = items[0].Locale.StartsWith("de", StringComparison.OrdinalIgnoreCase);
            var authors = string.Join(", ", items.Select(item => item.ArtistName).Distinct());
            var title = items.Count == 1 ? items[0].Title : german ? $"{items.Count} neue Hörbücher" : $"{items.Count} new audiobooks";
            var body = (german ? "Neu von " : "New from ") + authors + ".";
            return new NotificationDraft("audiobooks.new-audiobook", Cut(title, NotificationRules.MaxTitle), Cut(body, NotificationRules.MaxBody), null, "info",
                "follow-author-" + items[0].ProfileId + "-" + items.Max(item => item.Id));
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

        // The same for the episodes of series that load at once: an ordinary request of the audiobook.
        public async Task LoadEpisodesAsync(LogicContext context, CancellationToken ct)
        {
            var due = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadDueEpisodeLoadsAsync(token), ct, mode: SqlAccessMode.ReadOnly);
            foreach (var item in due)
            {
                var data = new AudioSeriesEpisodeRequestData(item.ProfileId, item.Id, item.AccountId, item.IsOwner);
                await LoadProposalAsync(context, item.Id, (ctx, token) => ctx.RequestEpisodeAsync(data, token),
                    (ctx, token) => ctx.MarkEpisodeLoadTriedAsync(new AudioSeriesProposalListData([item.Id]), token), ct);
            }
        }

        // The same for the titles of followed book authors that load at once.
        public async Task LoadAudiobooksAsync(LogicContext context, CancellationToken ct)
        {
            var due = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadDueAudiobookLoadsAsync(token), ct, mode: SqlAccessMode.ReadOnly);
            foreach (var item in due)
            {
                var data = new BookAuthorRequestData(item.ProfileId, item.Id, item.AccountId, item.IsOwner);
                await LoadProposalAsync(context, item.Id, (ctx, token) => ctx.RequestNewAudiobookAsync(data, token),
                    (ctx, token) => ctx.MarkAudiobookLoadTriedAsync(new BookAuthorProposalListData([item.Id]), token), ct);
            }
        }

        // Requests one proposal and marks it tried. A refused or failed one stays a proposal and stops no other; one that could not be written is tried again.
        private async Task LoadProposalAsync(LogicContext context, long proposalId, Func<LogicContext, CancellationToken, Task<(AcquisitionRequestData, bool)>> request,
            Func<LogicContext, CancellationToken, Task> markTried, CancellationToken ct)
        {
            try
            {
                var (_, newlyApproved) = await context.ExecuteBatchAsync(request, ct);
                if (newlyApproved)
                {
                    searchSignal.RequestSearch();
                }
            }
            catch (NpgsqlException exception)
            {
                logger.LogWarning(exception, "The request of proposal {ProposalId} was not written; the next run tries again.", proposalId);
                return;
            }
            catch (Exception exception) when (exception is DataValidationException or KeyNotFoundException)
            {
                // Blocked, over the limit, excluded or not for this profile.
                logger.LogInformation(exception, "The request of proposal {ProposalId} was refused; it stays a proposal.", proposalId);
            }

            await context.ExecuteBatchAsync(async (ctx, token) =>
            {
                await markTried(ctx, token);
                return true;
            }, ct);
        }

        private async Task RequestAsync(LogicContext context, FollowedReleaseLoadData item, CancellationToken ct)
        {
            var released = item.FirstReleaseDate is { Length: >= 4 } date && int.TryParse(date.AsSpan(0, 4), out var year) ? year : (int?)null;
            var result = new MetadataSearchResultV1(MusicMetadata.Namespace, item.ReleaseGroupId, item.Title, null, released, null, null, item.ArtistName,
                MusicBrainzClient.CoverUrl(item.ReleaseGroupId));
            await context.ExecuteBatchAsync(async (ctx, token) => { await ctx.RequireReleaseGroupNotBookAsync(item.ReleaseGroupId, token); return true; }, ct,
                mode: SqlAccessMode.ReadOnly);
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
