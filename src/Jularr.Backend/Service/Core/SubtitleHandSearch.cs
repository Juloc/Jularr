using System.Globalization;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Media;
using Jularr.Integrations.Data.Subtitles;
using Microsoft.Extensions.Caching.Memory;
using System.Threading.RateLimiting;

namespace Jularr.Backend.Service.Core
{
    // A subtitle search by hand, the same for the Owner and for an account: the offers of every provider are kept under the caller's own key, and only one of them
    // can be downloaded, to beside the video.
    internal sealed class SubtitleHandSearch(SubtitleFiles files, SubtitleProviders providers, IMemoryCache offers)
    {
        // Every provider's offers in that language, the closest release first; the choice is kept for the download.
        public async Task<IReadOnlyList<HandSubtitleOffer>> SearchAsync(LogicContext context, long storedFileId, string language, string cacheKey, CancellationToken ct)
        {
            var code = LanguageCodes.ToTwoLetter(language) ?? throw new DataValidationException("Language", "invalid_type");
            var (source, connections) = await ReadAsync(context, storedFileId, ct);
            if (source is null)
            {
                throw new KeyNotFoundException("The video has no subtitle source.");
            }

            var query = SubtitleFiles.Query(source, [code]);
            var found = new List<(AcquisitionConnectionData Provider, SubtitleOffer Offer)>();
            foreach (var provider in connections)
            {
                try
                {
                    found.AddRange((await providers.SearchAsync(provider, query, ct))
                        .Where(offer => LanguageCodes.ToTwoLetter(offer.Language) == code && !offer.IsForeignOnly).Select(offer => (provider, offer)));
                }
                catch (SubtitleException exception)
                {
                    throw new ServiceUnavailableException(exception.Code, exception);
                }
            }

            var ranked = found.OrderByDescending(item => SubtitleFiles.Similarity(item.Offer.ReleaseName, source)).ThenBy(item => item.Offer.IsHearingImpaired)
                .ThenByDescending(item => item.Offer.Downloads).Take(50)
                .Select((item, index) => new HandSubtitleOffer(index.ToString(CultureInfo.InvariantCulture), item.Provider.Id, item.Provider.Name, code, item.Offer)).ToArray();
            offers.Set(cacheKey, ranked.ToDictionary(item => item.Id), new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30), Size = Math.Max(1, ranked.Length) });
            return ranked;
        }

        // Only an offer of the last search under that key.
        public HandSubtitleOffer Find(string cacheKey, string offerId) =>
            offers.TryGetValue(cacheKey, out Dictionary<string, HandSubtitleOffer>? kept) && kept!.TryGetValue(offerId, out var chosen)
                ? chosen
                : throw new DataValidationException("OfferId", "invalid_transition");

        // A subtitle of that language beside the video stays; the path is the subtitle file's, the new one's or the one already there.
        public async Task<HandSubtitleFile> DownloadAsync(LogicContext context, long storedFileId, HandSubtitleOffer chosen, long? accountId, CancellationToken ct)
        {
            var (source, connections) = await ReadAsync(context, storedFileId, ct);
            var provider = connections.FirstOrDefault(connection => connection.Id == chosen.ProviderId);
            if (source is null || provider is null)
            {
                throw new KeyNotFoundException("The video or its subtitle provider is gone.");
            }

            byte[] bytes;
            try
            {
                bytes = await providers.DownloadAsync(provider, chosen.Offer, SubtitleFiles.Query(source, [chosen.Language]), ct);
            }
            catch (SubtitleException exception)
            {
                throw new ServiceUnavailableException(exception.Code, exception);
            }

            if (!SubtitleFiles.IsSubtitle(bytes))
            {
                throw new ServiceUnavailableException("acquisition_invalid_response");
            }

            var folder = await files.FolderAsync(context, source, ct) ?? throw new ServiceUnavailableException("storage_unavailable");
            var path = SubtitleFiles.FileName(source, chosen.Language);
            var isNew = await SubtitleFiles.SaveAsync(context, source, folder, path, bytes, ct, accountId);
            var stored = await context.ExecuteBatchAsync((ctx, token) => ReadFileAsync(ctx, new LibraryFilePathData(source.LibraryRootId, path), token), ct)
                ?? throw new KeyNotFoundException("The subtitle was not found.");
            return new HandSubtitleFile(stored.Id, isNew);
        }

        // The subtitle file's row: it belongs to the video's asset, unlike the file of a finished download.
        private static Task<StoredFileIdData?> ReadFileAsync(LogicContext ctx, LibraryFilePathData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."Id"
                FROM
                    "StoredFiles" AS file
                WHERE
                    file."LibraryRootId" = @LibraryRootId
                    AND file."RelativePath" = @RelativePath;
                """;
            sql.Parameters.Add(data);
            return ctx.ReadOptionalAsync<StoredFileIdData>(sql, ct);
        }

        private static Task<(SubtitleSourceData?, IReadOnlyList<AcquisitionConnectionData>)> ReadAsync(LogicContext context, long storedFileId, CancellationToken ct) =>
            context.ExecuteBatchAsync(async (ctx, token) =>
                (await SubtitleFiles.ReadSourceAsync(ctx, new SubtitleSourceParameters(storedFileId), token), await ctx.ReadEnabledConnectionsAsync(AcquisitionConnectionRole.Subtitles, token)), ct);
    }

    internal sealed record HandSubtitleOffer(string Id, long ProviderId, string ProviderName, string Language, SubtitleOffer Offer);

    internal sealed record HandSubtitleFile(long StoredFileId, bool IsNew);

    // What one account may ask of the subtitle providers: their keys and daily allowance are the instance's.
    internal sealed class SubtitleSearchBudget : IDisposable
    {
        public const int PerHour = 10;

        private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(key =>
            RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions { PermitLimit = PerHour, Window = TimeSpan.FromHours(1), QueueLimit = 0 }));

        // One search or download of the account, or the refusal.
        public void Spend(string kind, long accountId)
        {
            using var lease = _limiter.AttemptAcquire(kind + "." + accountId.ToString(CultureInfo.InvariantCulture));
            if (!lease.IsAcquired)
            {
                throw new ServiceUnavailableException("rate_limit_exceeded");
            }
        }

        public void Dispose() => _limiter.Dispose();
    }
}
