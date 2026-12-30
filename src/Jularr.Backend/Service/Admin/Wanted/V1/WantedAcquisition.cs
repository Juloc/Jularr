using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Jularr.Backend.Data.Admin.Wanted.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Network;
using Jularr.Backend.Service.Admin.Acquisition.V1;
using Jularr.Backend.Service.Admin.Activity.V1;
using Jularr.Integrations.Data.Newznab;
using Jularr.Integrations.Data.AnnasArchive;
using Jularr.Integrations.Data.Nas;
using Jularr.Integrations.Data.Sabnzbd;
using Jularr.Integrations.Data.Qbittorrent;
using Jularr.Integrations.Logic.Newznab;
using Jularr.Integrations.Logic.Sabnzbd;
using Jularr.Integrations.Logic.Qbittorrent;
using Jularr.Integrations.Logic.Storage;
using Jularr.Integrations.Logic.Torrent;
using Jularr.Backend.Data.Logic.Instance;
using Jularr.Backend.Logic.Instance;
using Jularr.Backend.Data.Enums.Sql;
using Microsoft.AspNetCore.DataProtection;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Data.Enums.Storage;
using Jularr.Backend.Logic.Storage;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Jularr.Backend.Service.Admin.Wanted.V1
{
    // Indexer and client I/O of one wanted Work; the decisions belong to AcquisitionSelectionLogic.
    internal sealed class WantedAcquisition
    {
        private const int PageLimit = 100;
        // The queries one indexer is asked at the same time; a normal search plans at most eight.
        private const int QueriesAtOnce = 8;
        private const int MaximumCachedOffers = 2000;
        private static readonly TimeSpan OfferLifetime = TimeSpan.FromMinutes(30);
        private static readonly TimeSpan IndexerWait = TimeSpan.FromMinutes(30);
        private static readonly TimeSpan TunnelWait = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan FailedGrabRetry = TimeSpan.FromMinutes(30);

        private readonly NewznabClient _newznab;
        private readonly SabnzbdClient _sabnzbd;
        private readonly QbittorrentClient _qbittorrent;
        private readonly DirectSources _direct;
        private readonly NyaaSources _nyaa;
        private readonly RoutedClients _routes;
        private readonly IDataProtector _protector;
        private readonly IMemoryCache _offers;
        private readonly object _offerLock = new();
        private readonly TimeProvider _time;
        private readonly DownloadStorage _downloads;
        private readonly StorageAccess _storage;
        private readonly WorkSignals _signals;
        private readonly ActiveSearches _searches;
        private readonly ILogger<WantedAcquisition> _logger;

        public WantedAcquisition(NewznabClient newznab, SabnzbdClient sabnzbd, QbittorrentClient qbittorrent, DirectSources direct, NyaaSources nyaa, RoutedClients routes,
            IDataProtectionProvider protection, IMemoryCache offers, TimeProvider time, DownloadStorage downloads, StorageAccess storage, WorkSignals signals, ActiveSearches searches, ILogger<WantedAcquisition> logger)
        {
            _logger = logger;
            _searches = searches;
            _storage = storage;
            _signals = signals;
            _downloads = downloads;
            _qbittorrent = qbittorrent;
            _time = time;
            _newznab = newznab;
            _sabnzbd = sabnzbd;
            _direct = direct;
            _nyaa = nyaa;
            _routes = routes;
            _protector = protection.CreateProtector(AcquisitionConnectionInput.ProtectorPurpose);
            _offers = offers;
        }

        // The sources a search of this target asks, as the person sees them.
        public SearchSources ReadSources(WantedTargetData target, IReadOnlyList<AcquisitionConnectionData> connections, bool automatic = false) =>
            SearchSources.Of(connections, target, automatic, _time.GetUtcNow().UtcDateTime);

        // Automatic searches leave out manual-only, backed-off and exhausted indexers; every indexer asked records its use.
        public async Task<WantedSearchResult> SearchAsync(LogicContext context, WantedTargetData target, IReadOnlyList<AcquisitionConnectionData> indexers, SearchDepth depth, bool automatic,
            CancellationToken ct, UnitScope? scope = null, string? focusLanguage = null, IReadOnlySet<long>? only = null)
        {
            // Only targets with a profile can be ranked.
            if (target.Definition is null)
            {
                throw new DataValidationException(nameof(WantedItemParameters.WantedItemId), "invalid_transition");
            }

            var kind = AcquisitionSelectionLogic.GetKind(target.MediaTypeId, target.MediaSubtypeId, target.IsAudiobook);

            // Read once, before the sources are asked at the same time: a context runs one batch at a time.
            var routeScope = await _routes.ReadScopeAsync(context, indexers.Any(indexer => indexer.UseVpn), ct);

            // The pages show what is being searched while it runs.
            using var searching = _searches.Begin(target.WantedItemId, scope?.ParentNumber, scope?.UnitNumber);

            var now = _time.GetUtcNow().UtcDateTime;
            var profile = AcquisitionSelectionLogic.ReadProfile(target);
            var intent = AcquisitionSelectionLogic.ReadIntent(target, kind, scope);
            var budget = SearchBudget.For(depth);
            var offers = new ConcurrentDictionary<string, ReleaseOffer>(StringComparer.Ordinal);
            var failures = 0;
            var sourceErrors = new ConcurrentBag<string>();
            using var annaSearch = new AnnasArchiveSearchContext();
            var served = SearchSources.Of(indexers, target, automatic, now, only);
            var newznab = served.Indexers;
            var catalogs = served.Catalogs;
            var torrents = served.Torrents;
            var skipped = served.Skipped.Count;
            var uses = new ConcurrentDictionary<long, IndexerUse>();
            var plans = newznab.ToDictionary(indexer => indexer.Id, indexer => SearchPlanner.Plan(intent, ReadCapabilities(indexer), depth));

            // Direct book sources answer one title and author query; they are asked at the same time as the indexers.
            var direct = SearchDirectSourcesAsync(catalogs, target, budget, offers, ct);
            var nyaaSearch = SearchNyaaSourcesAsync(torrents, target, budget, offers, ct);

            // The torrent index answers for the light novels; it is asked at the same time as the indexers.
            async Task SearchNyaaSourcesAsync(IReadOnlyList<AcquisitionConnectionData> sources, WantedTargetData wanted, SearchBudget limits,
                ConcurrentDictionary<string, ReleaseOffer> found, CancellationToken token)
            {
                await Parallel.ForEachAsync(sources, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, sources.Count), CancellationToken = token },
                    async (source, inner) =>
                    {
                        var use = uses.GetOrAdd(source.Id, _ => new IndexerUse());
                        if (!AcquisitionConnectionLogic.HasQueries(source, use.Queries)) return;
                        Interlocked.Increment(ref use.Queries);
                        IReadOnlyList<ReleaseOffer>? answers;
                        try
                        {
                            answers = await _nyaa.SearchAsync(routeScope, source, wanted, inner);
                        }
                        catch (Exception exception) when (RoutedClients.TunnelLost(exception) is not null)
                        {
                            // No tunnel is no fault of the source: it neither backs off nor records a use (as with the Newznab indexers).
                            use.TunnelDown = true;
                            use.Failed = true;
                            Interlocked.Increment(ref failures);
                            sourceErrors.Add("vpn_unavailable");
                            return;
                        }

                        if (answers is null)
                        {
                            use.Failed = true;
                            Interlocked.Increment(ref failures);
                            return;
                        }

                        foreach (var offer in answers.Take(limits.MaxResults))
                        {
                            found.TryAdd(offer.Identity, offer);
                        }
                    });
            }

            // The direct sources answer at the same time as the indexers; each of them on its own.
            async Task SearchDirectSourcesAsync(IReadOnlyList<AcquisitionConnectionData> sources, WantedTargetData wanted, SearchBudget limits,
                ConcurrentDictionary<string, ReleaseOffer> found, CancellationToken token)
            {
                await Parallel.ForEachAsync(sources, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, sources.Count), CancellationToken = token },
                    async (source, inner) =>
                    {
                        // Include waiting for Chrome and every title/ISBN variant in the source's budget.
                        using var share = new CancellationTokenSource(limits.IndexerTimeout, _time);
                        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(inner, share.Token);
                        IReadOnlyList<ReleaseOffer>? answers;
                        try
                        {
                            answers = await _direct.SearchAsync(routeScope, source, wanted, timeout.Token, Enough, annaSearch);
                        }
                        catch (OperationCanceledException) when (!inner.IsCancellationRequested)
                        {
                            sourceErrors.Add("source_timeout");
                            Interlocked.Increment(ref failures);
                            return;
                        }
                        catch (DirectSourceException exception)
                        {
                            sourceErrors.Add(exception.ErrorKey);
                            Interlocked.Increment(ref failures);
                            return;
                        }

                        if (answers is null)
                        {
                            Interlocked.Increment(ref failures);
                            return;
                        }

                        foreach (var offer in answers.Take(limits.MaxResults))
                        {
                            found.TryAdd(offer.Identity, offer);
                        }
                    });
            }

            // One way of one source is enough when the choice already has something to take; the indexers count too. A manual search asks every way.
            bool Enough(IReadOnlyList<ReleaseOffer> found)
            {
                if (!automatic) return false;
                var all = found.Concat(offers.Values).ToArray();
                return AcquisitionSelectionLogic.Select(profile, target, kind, scope, all, focusLanguage, automatic).Ranked.Any(evaluation =>
                    evaluation.IsSelectable && (!profile.IsBook || profile.LanguageOrder.Length == 0
                        || UpgradePolicy.IsRequested(profile, evaluation.Candidate.Languages)));
            }

            var selection = AcquisitionSelectionLogic.Select(profile, target, kind, scope, offers.Values, focusLanguage, automatic);

            async Task SearchIndexersAsync()
            {
                // Like Sonarr: first the planner's first round (tier 0: the ID with season and episode, else the title; SearchPlanner). Only when
                // that brings nothing (an automatic search: nothing it can take) the other planned queries follow, all at once.
                await AskIndexersAsync(plan => plan.Where(query => query.Tier == 0));
                await direct;
                await nyaaSearch;
                selection = AcquisitionSelectionLogic.Select(profile, target, kind, scope, offers.Values, focusLanguage, automatic);
                var enough = automatic
                    ? selection.Ranked.Any(evaluation => evaluation.IsSelectable
                        && (!profile.IsBook || profile.LanguageOrder.Length == 0 || UpgradePolicy.IsRequested(profile, evaluation.Candidate.Languages)))
                    : !offers.IsEmpty;
                if (!enough && plans.Values.Any(plan => plan.Any(query => query.Tier > 0)))
                {
                    await AskIndexersAsync(plan => plan.Where(query => query.Tier > 0));
                }
            }

            // One round over the indexers; an indexer that failed is not asked again in the same search and counts once.
            async Task AskIndexersAsync(Func<IReadOnlyList<PlannedQuery>, IEnumerable<PlannedQuery>> pick)
            {
                await Parallel.ForEachAsync(newznab, new ParallelOptions { MaxDegreeOfParallelism = budget.MaxConcurrentIndexers, CancellationToken = ct }, async (indexer, token) =>
                {
                    var use = uses.GetOrAdd(indexer.Id, _ => new IndexerUse());
                    var queries = pick(plans[indexer.Id]).ToArray();
                    if (use.Failed || queries.Length == 0 || offers.Count >= budget.MaxResults) return;
                    if (!await SearchIndexerAsync(routeScope, indexer, kind, target.PlatformIgdbId, queries, budget, offers, use, automatic, token))
                    {
                        use.Failed = true;
                        Interlocked.Increment(ref failures);
                        if (use.TunnelDown) sourceErrors.Add("vpn_unavailable");
                    }
                });
            }

            // Join every source on cancellation before disposing their shared Anna search context.
            await Task.WhenAll(direct, nyaaSearch, SearchIndexersAsync());
            selection = AcquisitionSelectionLogic.Select(profile, target, kind, scope, offers.Values, focusLanguage, automatic);

            // Manual grabs pick from what was shown, the rejected ones only with an explicit override.
            CacheOffers(target.WantedItemId, indexers, offers, selection);

            // Every release group the search saw joins the media type's list, so it can be rated before anything is taken.
            var groups = ReleaseGroupLogic.Sightings(selection.Ranked.Select(evaluation => evaluation.Candidate.Parsed?.ReleaseGroup));
            await context.ExecuteBatchAsync(async (ctx, token) =>
            {
                foreach (var (id, use) in uses.Where(pair => !pair.Value.TunnelDown))
                {
                    await ctx.RecordIndexerUseAsync(new IndexerUseData(id, use.Queries, !use.Failed, use.RetryAfterSeconds > 0 ? use.RetryAfterSeconds : null), token);
                }

                await ctx.RecordReleaseGroupsAsync(new ReleaseGroupSightingsData(groups, now, AcquisitionMediaKinds.Of(target.MediaTypeId, target.MediaSubtypeId)), token);
                return true;
            }, ct);

            // Indexers left out for backoff or limits count as unavailable, not as empty; a search of one source names the reason.
            var count = catalogs.Count + torrents.Count + newznab.Count + skipped;
            var unavailable = count > 0 && failures + skipped >= count && offers.IsEmpty;
            var errorKey = unavailable && skipped == 0 && sourceErrors.Count == failures && sourceErrors.Distinct().Count() == 1 ? sourceErrors.First() : null;
            if (unavailable && count == 1)
            {
                errorKey ??= skipped == 1 ? "acquisition_query_limit_reached" : uses.Values.Any(use => use.RetryAfterSeconds > 0) ? "acquisition_rate_limited" : null;
            }

            return new WantedSearchResult(selection, offers, unavailable, AcquisitionSelectionLogic.OutcomeKey(selection.Outcome, unavailable), errorKey);
        }

        // The releases of the last searches of this target: a search replaces what its sources found before and keeps the rest, within one bound.
        private void CacheOffers(long wantedItemId, IReadOnlyList<AcquisitionConnectionData> searched, IReadOnlyDictionary<string, ReleaseOffer> offers, SelectionResult selection)
        {
            var rejected = selection.Ranked.Where(evaluation => evaluation.Decision == SelectionDecision.Rejected).Select(evaluation => evaluation.Candidate.Id).ToHashSet(StringComparer.Ordinal);
            var known = selection.Ranked.Select(evaluation => evaluation.Candidate.Id).ToHashSet(StringComparer.Ordinal);
            var searchedIds = searched.Select(connection => connection.Id).ToHashSet();
            lock (_offerLock)
            {
                var next = new OfferSet();
                foreach (var (id, offer) in offers.Where(pair => known.Contains(pair.Key)))
                {
                    (rejected.Contains(id) ? next.Rejected : next.Allowed)[offer.Handle] = offer;
                }

                if (_offers.TryGetValue(CacheKey(wantedItemId), out OfferSet? previous) && previous is not null)
                {
                    foreach (var (id, offer) in previous.Allowed.Concat(previous.Rejected).Where(pair => !searchedIds.Contains(pair.Value.ConnectionId)))
                    {
                        if (next.Count >= MaximumCachedOffers) break;
                        (previous.Rejected.ContainsKey(id) ? next.Rejected : next.Allowed)[id] = offer;
                    }
                }

                _offers.Set(CacheKey(wantedItemId), next, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = OfferLifetime, Size = Math.Max(1, next.Count) });
            }
        }

        // A rejected release is found only when the person overrides the rejection.
        public ReleaseOffer? FindOffer(long wantedItemId, string candidateId, bool includeRejected = false)
        {
            if (!_offers.TryGetValue(CacheKey(wantedItemId), out OfferSet? offers) || offers is null)
            {
                return null;
            }

            return offers.Allowed.TryGetValue(candidateId, out var offer) || includeRejected && offers.Rejected.TryGetValue(candidateId, out offer) ? offer : null;
        }

        // Now instead of on schedule: the profile chooses as the automatic search does and the best release is taken at once.
        public async Task<AutomaticSearchResultV1> SearchAutomaticallyAsync(LogicContext context, long wantedItemId, int? parentUnitNumber, int? unitNumber, string? language, long? accountId, CancellationToken ct)
        {
            var (target, indexers, clients) = await context.ExecuteBatchAsync(async (ctx, token) => (await ctx.ReadWantedTargetAsync(wantedItemId, token),
                await ctx.ReadEnabledConnectionsAsync(AcquisitionConnectionRole.Search, token), await ctx.ReadEnabledConnectionsAsync(AcquisitionConnectionRole.Download, token)), ct);
            if (target.Definition is null)
            {
                return new AutomaticSearchResultV1("profile_missing", null);
            }

            if (target.IsDownloading && target.MediaTypeId != MediaType.Series)
            {
                throw new DataValidationException(nameof(WantedItemParametersV1.WantedItemId), "in_use");
            }

            var scope = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadSearchScopeAsync(target, parentUnitNumber, unitNumber, token), ct);
            var result = await SearchAsync(context, target, indexers, SearchDepth.Normal, automatic: true, ct, scope, language);
            if (result.IndexersUnavailable)
            {
                throw new ServiceUnavailableException(result.ErrorKey ?? "acquisition_unavailable");
            }

            // The language a book was searched for is searched now, whatever came of it.
            if (language is { Length: 2 })
            {
                await context.ExecuteBatchAsync(async (ctx, token) => { await ctx.RecordBookLanguageSearchAsync(new BookLanguageSearchData(wantedItemId, language.ToLowerInvariant()), token); return true; }, ct);
            }

            if (result.Selection.Winner is not { } winner)
            {
                return new AutomaticSearchResultV1(result.OutcomeKey, null);
            }

            var offer = result.Offers[winner.Candidate.Id];
            await GrabAsync(context, target, offer, winner.Score?.QualityKey, clients, ct, accountId, languages: winner.Candidate.Languages);
            return new AutomaticSearchResultV1("grabbed", TextLimit.Cut(offer.Title, 1000));
        }

        // A queued whole-title search reassesses installed evidence and claims each missing or upgradable unit once.
        public async Task<string> SearchWholeTargetAsync(LogicContext context, long wantedItemId, CancellationToken ct)
        {
            var (target, indexers, clients) = await context.ExecuteBatchAsync(async (ctx, token) => (await ctx.ReadWantedTargetAsync(wantedItemId, token),
                await ctx.ReadEnabledConnectionsAsync(AcquisitionConnectionRole.Search, token), await ctx.ReadEnabledConnectionsAsync(AcquisitionConnectionRole.Download, token)), ct);
            if (target.IsPaused) return "paused";
            if (target.Definition is null) return "profile_missing";
            var profile = AcquisitionSelectionLogic.ReadProfile(target);
            var kind = AcquisitionSelectionLogic.GetKind(target.MediaTypeId, target.MediaSubtypeId, target.IsAudiobook);
            if (target.MediaTypeId != MediaType.Series && target.MediaSubtypeId != MediaSubtype.Manga)
            {
                if (target.IsDownloading) return "in_use";
                if (target.HasMedia)
                {
                    if (AcquisitionSelectionLogic.Installed(profile, target) is not { } installed) return "evidence_missing";
                    if (!AcquisitionSelectionLogic.NeedsUpgrade(profile, installed)) return "unchanged";
                }
                var result = await SearchAsync(context, target, indexers, SearchDepth.Normal, automatic: true, ct);
                if (result.Selection.Winner is not { } winner) return result.OutcomeKey;
                await GrabAsync(context, target, result.Offers[winner.Candidate.Id], winner.Score?.QualityKey, clients, ct, automatic: true, languages: winner.Candidate.Languages);
                return "grabbed";
            }

            var units = AcquisitionSelectionLogic.ReassessUnits(profile, target, await context.ExecuteBatchAsync((ctx, token) => ctx.ReadUnitStatesAsync(wantedItemId, token), ct));
            var grabbed = false;
            var outcome = "unchanged";
            foreach (var parent in units.Where(unit => unit.NeedsSearch).Select(unit => unit.ParentNumber).Distinct().ToArray())
            {
                var first = true;
                while (AcquisitionSelectionLogic.ReadNextUnitScope(units, parent, first) is { } scope)
                {
                    ct.ThrowIfCancellationRequested();
                    first = false;
                    indexers = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadEnabledConnectionsAsync(AcquisitionConnectionRole.Search, token), ct);
                    var result = await SearchAsync(context, target, indexers, SearchDepth.Normal, automatic: true, ct, scope);
                    if (result.Selection.Winner is { } winner)
                    {
                        await GrabAsync(context, target, result.Offers[winner.Candidate.Id], winner.Score?.QualityKey, clients, ct, automatic: true, languages: winner.Candidate.Languages);
                        grabbed = true;
                        units = AcquisitionSelectionLogic.Claim(units, scope, kind, winner.Candidate.Parsed);
                    }
                    else
                    {
                        outcome = result.OutcomeKey;
                        // An empty pack search still leaves single-unit queries; each unit is tried at most once in this run.
                        units = units.Select(unit => unit.WorkUnitId == scope.Unit.Id
                            ? new UnitStateData(unit.WorkUnitId, unit.ParentNumber, unit.Number, unit.IsAvailable, unit.HasMedia, true, unit.AbsoluteNumber, unit.ReleasedOn, unit.NeedsUpgrade, unit.Title)
                            : unit).ToArray();
                        if (result.IndexersUnavailable) break;
                    }
                }
            }

            return grabbed ? "grabbed" : outcome;
        }

        // The new releases a feed showed for one wanted title, judged as a search's would be (profile, languages, blocked releases, formats, upgrades), and the best taken at once.
        // A series or Manga judges each release for the season, episodes or volumes it names; a season pack goes before its episodes. Returns the titles grabbed.
        public async Task<IReadOnlyList<string>> TakeFromFeedAsync(LogicContext context, long wantedItemId, IReadOnlyList<ReleaseOffer> offers, IReadOnlyList<AcquisitionConnectionData> clients,
            bool secondVersions, CancellationToken ct)
        {
            var target = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadWantedTargetAsync(wantedItemId, token), ct);
            if (target.IsPaused || target.Definition is null)
            {
                return [];
            }

            var profile = AcquisitionSelectionLogic.ReadProfile(target);
            var kind = AcquisitionSelectionLogic.GetKind(target.MediaTypeId, target.MediaSubtypeId, target.IsAudiobook);
            var grabbed = new List<string>();
            if (target.MediaTypeId == MediaType.Series || target.MediaSubtypeId == MediaSubtype.Manga)
            {
                var units = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadUnitStatesAsync(wantedItemId, token), ct);
                if (target.MediaTypeId == MediaType.Series || units.Count > 0)
                {
                    units = AcquisitionSelectionLogic.ReassessUnits(profile, target, units);
                    var episodes = EpisodeNumbering.Episodes(units);
                    var groups = offers.Select(offer => (Offer: offer, Coverage: AcquisitionSelectionLogic.ReadCoverage(kind, offer.Title, episodes)))
                        .Where(item => kind == AcquisitionKind.Manga || item.Coverage.Parent is not null)
                        .GroupBy(item => (item.Coverage.Parent, item.Coverage.Start))
                        .OrderBy(group => group.Key.Start is not null).ThenBy(group => group.Key.Parent).ThenBy(group => group.Key.Start);
                    foreach (var group in groups)
                    {
                        var (parent, start) = group.Key;
                        var end = group.Max(item => item.Coverage.End) ?? start;
                        if (!units.Any(unit => unit.NeedsSearch && unit.ParentNumber == parent && (start is null || unit.Number >= start && unit.Number <= end)))
                        {
                            continue;
                        }

                        var scope = AcquisitionSelectionLogic.ReadUnitScope(units, parent, start);
                        if (await TakeBestAsync(context, target, profile, kind, scope, group.Select(item => item.Offer), clients, secondVersions, ct) is { } winner)
                        {
                            grabbed.Add(winner.Offer.Title);
                            units = AcquisitionSelectionLogic.Claim(units, scope, kind, winner.Parsed);
                        }
                    }

                    return grabbed;
                }
            }

            if (!target.IsDownloading && await TakeBestAsync(context, target, profile, kind, null, offers, clients, secondVersions, ct) is { } taken)
            {
                grabbed.Add(taken.Offer.Title);
            }

            return grabbed;
        }

        // The automatic choice among the releases, grabbed; a refused grab (a running download, a limit, no client) leaves the title for the next release.
        private async Task<(ReleaseOffer Offer, ReleaseInfo? Parsed)?> TakeBestAsync(LogicContext context, WantedTargetData target, QualityProfile profile, AcquisitionKind kind, UnitScope? scope,
            IEnumerable<ReleaseOffer> offers, IReadOnlyList<AcquisitionConnectionData> clients, bool secondVersions, CancellationToken ct)
        {
            var byIdentity = offers.GroupBy(offer => offer.Identity, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Aggregate(AcquisitionSelectionLogic.Merge), StringComparer.Ordinal);
            var selection = AcquisitionSelectionLogic.Select(profile, target, kind, scope, byIdentity.Values, automatic: true, secondVersions: secondVersions);
            if (selection.Winner is not { } winner)
            {
                return null;
            }

            var offer = byIdentity[winner.Candidate.Id];
            try
            {
                await GrabAsync(context, target, offer, winner.Score?.QualityKey, clients, ct, automatic: true, languages: winner.Candidate.Languages);
            }
            catch (Exception exception) when (exception is ServiceUnavailableException or DataValidationException)
            {
                _logger.LogInformation("The feed release \"{Release}\" for wanted target {WantedItemId} was not grabbed: {Reason}.", Limit(offer.Title, 200), target.WantedItemId,
                    exception is ServiceUnavailableException unavailable ? unavailable.Code : ((DataValidationException)exception).Code);
                return null;
            }

            return (offer, winner.Candidate.Parsed);
        }

        // Returns whether the download also went first in its client's queue, when that was asked for.
        public async Task<bool> GrabAsync(LogicContext context, WantedTargetData target, ReleaseOffer offer, string? qualityKey, IReadOnlyList<AcquisitionConnectionData> clients, CancellationToken ct,
            long? accountId = null, bool automatic = false, bool startsNow = false, IReadOnlyList<string>? languages = null, bool chosenByHand = false)
        {
            // A book is wanted once per language: the grab is for the missing language the release carries (the person chose it by hand: the one its name tags).
            var targetLanguage = target.MissingLanguages.Length == 0 ? null : AcquisitionSelectionLogic.TargetLanguage(target, languages ?? BookReleaseJudge.Parse(offer.Title).Book!.Languages);
            // A direct-source book writes to Jularr's own workspace. Check the actual path
            // before creating an operation; a missing mount must never fall back to the VM.
            if (DirectSources.IsDirectOffer(offer.Guid) && offer.DownloadUri is { } source)
            {
                var paths = await _downloads.OpenAsync(context, DownloadStorageArea.Direct, ct);
                var direct = new AcquisitionGrabData(target.WantedItemId, offer.ConnectionId, Limit(offer.Identity, 600), Limit(offer.Title, 1000), qualityKey, offer.ConnectionId, null, null, null,
                    source.ToString(), accountId) { RequiresActiveMonitoring = automatic, TargetLanguage = targetLanguage };
                var reserved = await context.ExecuteBatchAsync(async (ctx, token) =>
                {
                    await ctx.RequireDownloadStorageSettingsAsync(paths.Settings, token);
                    var id = await ctx.ReserveDownloadAsync(direct, token);
                    await ctx.StartDownloadAsync(new DownloadStartData(id, Limit(offer.Guid!, 128)), token);
                    return id;
                }, ct);

                // Tracking and the downloader look at the new download at once.
                _signals.Downloads.Notify();
                return startsNow && await PrioritizeAsync(context, reserved, ct);
            }

            // The episodes or volumes the release covers, so concurrent grabs of the same ones cannot start a second download.
            var kind = AcquisitionSelectionLogic.GetKind(target.MediaTypeId, target.MediaSubtypeId, target.IsAudiobook);
            var episodes = kind is AcquisitionKind.Tv or AcquisitionKind.Anime
                ? EpisodeNumbering.Episodes(await context.ExecuteBatchAsync((ctx, token) => ctx.ReadUnitStatesAsync(target.WantedItemId, token), ct))
                : [];
            var (parent, start, end) = AcquisitionSelectionLogic.ReadCoverage(kind, offer.Title, episodes);
            var grab = new AcquisitionGrabData(target.WantedItemId, offer.ConnectionId <= 0 ? null : offer.ConnectionId, Limit(offer.Identity, 600), Limit(offer.Title, 1000), qualityKey, 0, parent, start, end,
                requestedByAccountId: accountId) { IndexerFlags = [.. offer.IndexerFlags], RequiresActiveMonitoring = automatic, TargetLanguage = targetLanguage, IsChosenByHand = chosenByHand };
            return await SendAsync(context, grab, offer, clients, target.MediaTypeId, target.MediaSubtypeId, ct, startsNow);
        }

        // A release of the search across the indexers sent to the downloader without a work (Prowlarr's download): it downloads like any other and waits in the queue,
        // not imported, for a person.
        public Task<bool> DownloadAsync(LogicContext context, ReleaseOffer offer, IReadOnlyList<AcquisitionConnectionData> clients, long? accountId, CancellationToken ct) =>
            SendAsync(context, new AcquisitionGrabData(null, offer.ConnectionId <= 0 ? null : offer.ConnectionId, Limit(offer.Identity, 600), Limit(offer.Title, 1000), null, 0, null, null, null,
                requestedByAccountId: accountId) { IndexerFlags = [.. offer.IndexerFlags] }, offer, clients, null, null, ct);

        // The release to the best client of its kind: reserved first, so concurrent grabs cannot start a second download, then handed over.
        private async Task<bool> SendAsync(LogicContext context, AcquisitionGrabData reservation, ReleaseOffer offer, IReadOnlyList<AcquisitionConnectionData> clients, MediaType? mediaType,
            MediaSubtype? subtype, CancellationToken ct, bool startsNow = false)
        {
            // Select a downloader only after filtering by offer transport and media coverage.
            var isTorrent = offer.Transport == DownloadTransport.Torrent
                || offer.DownloadUri?.Scheme.Equals("magnet", StringComparison.OrdinalIgnoreCase) == true
                || offer.DownloadUri?.AbsolutePath.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase) == true;
            // Jularr's own torrent engine takes torrents only while its module is on.
            var compatibleTypes = !isTorrent ? new[] { AcquisitionConnectionType.Sabnzbd, AcquisitionConnectionType.Usenet }
                : (await context.ExecuteBatchAsync((ctx, token) => ctx.ReadModuleStatesAsync(new InstanceModuleParameters(["Torrent"]), token), ct, SqlAccessMode.ReadOnly)).Any(module => module.IsEnabled)
                    ? new[] { AcquisitionConnectionType.Qbittorrent, AcquisitionConnectionType.Torrent }
                    : new[] { AcquisitionConnectionType.Qbittorrent };
            // An indexer that chose VPN is reached only through its tunnel: SABnzbd and qBittorrent would fetch its link from the host's own address, so only
            // Jularr's own downloaders (which fetch the file through the tunnel) take its releases.
            var useVpn = await IndexerUsesVpnAsync(context, offer.ConnectionId, ct);
            if (useVpn) compatibleTypes = [.. compatibleTypes.Where(type => !NetworkSources.IsLanOnly(type))];
            var client = DownloadClientSelectionLogic.Select(clients, mediaType, _time.GetUtcNow().UtcDateTime, compatibleTypes);
            if (client is null)
            {
                throw new ServiceUnavailableException("acquisition_no_download_client");
            }

            if (offer.DownloadUri is null)
            {
                throw new DataValidationException("CandidateId", "invalid_transition");
            }

            // SABnzbd owns the download folder. Do not send a release that Jularr cannot import; one without a work is not imported by Jularr.
            if (reservation.WantedItemId is not null && client.AcquisitionConnectionTypeId is AcquisitionConnectionType.Sabnzbd or AcquisitionConnectionType.Qbittorrent)
            {
                await RequireClientImportSourceAsync(context, client, ct);
            }

            // Refuse native downloads before reserving an operation or using an indexer grab.
            DownloadStoragePaths? nativePaths = null;
            if (client.AcquisitionConnectionTypeId is AcquisitionConnectionType.Usenet or AcquisitionConnectionType.Torrent)
            {
                nativePaths = await _downloads.OpenAsync(context, client.AcquisitionConnectionTypeId == AcquisitionConnectionType.Usenet ? DownloadStorageArea.Usenet : DownloadStorageArea.Torrent, ct);
            }

            var manual = offer.ConnectionId <= 0;
            var grab = new AcquisitionGrabData(reservation.WantedItemId, reservation.IndexerConnectionId, reservation.ReleaseIdentity, reservation.Title, reservation.QualityKey, client.Id,
                reservation.ParentUnitNumber, reservation.UnitStart, reservation.UnitEnd, reservation.SourceUrl, reservation.RequestedByAccountId)
                { IndexerFlags = reservation.IndexerFlags, RequiresActiveMonitoring = reservation.RequiresActiveMonitoring, TargetLanguage = reservation.TargetLanguage, IsChosenByHand = reservation.IsChosenByHand };
            var operationId = await context.ExecuteBatchAsync(async (ctx, token) =>
            {
                if (nativePaths is not null) await ctx.RequireDownloadStorageSettingsAsync(nativePaths.Settings, token);

                // The grab counts against its indexer's daily limit together with the reservation, so a refused reservation counts nothing; a download added by hand (connection 0) has no indexer.
                if (!manual && !await ctx.CountIndexerGrabAsync(new AcquisitionConnectionParameters(offer.ConnectionId), token))
                {
                    throw new ServiceUnavailableException("acquisition_limit_reached");
                }

                return await ctx.ReserveDownloadAsync(grab, token);
            }, ct);

            // The best client by priority receives the release; Jularr's own downloaders keep the NZB or the torrent in staging.
            string? failure = null;
            string? externalId = null;
            NewznabException? rateLimited = null;
            var tunnelDown = false;
            try
            {
                if (client.AcquisitionConnectionTypeId is AcquisitionConnectionType.Usenet or AcquisitionConnectionType.Torrent)
                {
                    (externalId, failure, rateLimited, tunnelDown) = await FetchReleaseFileAsync(context, client.AcquisitionConnectionTypeId, nativePaths!, operationId, offer.DownloadUri, offer.ConnectionId,
                        useVpn, mediaType, subtype, ct);
                }
                else if (client.AcquisitionConnectionTypeId == AcquisitionConnectionType.Qbittorrent)
                {
                    // New torrents receive the same media-scoped, operation-owned folder as native jobs.
                    // The client retains ownership while seeding; importing never moves its payload.
                    var connection = new QbittorrentConnection(client.HttpAddress, client.Username, AcquisitionConnectionInput.Unprotect(_protector, client.ProtectedPassword));
                    try
                    {
                        var savePath = DownloadWorkspaceLayout.ExternalJobDirectory(client.RemotePath!, operationId, mediaType, subtype);
                        var result = await _qbittorrent.GrabAsync(connection,
                            new QbittorrentGrabRequest(offer.DownloadUri, savePath, offer.Title), ct);
                        if (result.Success && result.Hash is { } hash)
                        {
                            externalId = hash;
                        }
                        else
                        {
                            failure = result.ReasonKey ?? "acquisition_grab_failed";
                        }
                    }
                    catch (Exception exception) when (exception is HttpRequestException or QbittorrentException or JsonException
                        || exception is TaskCanceledException && !ct.IsCancellationRequested)
                    {
                        failure = "acquisition_unavailable";
                    }
                }
                else
                {
                    SabnzbdGrabResult? result = null;
                    try
                    {
                        var connection = new SabnzbdConnection(client.HttpAddress, AcquisitionConnectionInput.Unprotect(_protector, client.ProtectedApiKey));
                        result = await _sabnzbd.GrabAsync(connection, new SabnzbdGrabRequest(offer.DownloadUri, offer.Title, client.DownloadCategory), ct);
                    }
                    catch (Exception exception) when (exception is HttpRequestException || exception is TaskCanceledException && !ct.IsCancellationRequested)
                    {
                        failure = "acquisition_unavailable";
                    }
                    catch (SabnzbdException)
                    {
                        failure = "acquisition_grab_failed";
                    }

                    externalId = result is { Success: true, NzoIds.Count: > 0 } ? result.NzoIds[0] : null;
                    failure ??= externalId is null ? "acquisition_grab_failed" : null;
                }
            }
            catch
            {
                // Whatever else goes wrong before the download has started: the reservation must not keep its target taken.
                await ReleaseReservationAsync(context, operationId, manual, offer.ConnectionId);
                throw;
            }

            // A limit of the indexer is no failure: the grab waits in the queue for the indexer's pause and is fetched again then (Sonarr's pending release).
            if (rateLimited is not null)
            {
                await WaitForIndexerAsync(context, operationId, offer.ConnectionId, offer.DownloadUri, rateLimited, ct);
                return false;
            }

            // The indexer's tunnel is not up: the grab waits in the queue for it, never fetched directly and never failed.
            if (tunnelDown)
            {
                await WaitForTunnelAsync(context, operationId, offer.DownloadUri, ct);
                return false;
            }

            // A refused grab releases the reservation and its indexer count; the target is searched again.
            if (failure is not null)
            {
                if (!manual)
                {
                    await context.ExecuteBatchAsync(async (ctx, token) =>
                    {
                        await ctx.ReturnIndexerGrabAsync(new AcquisitionConnectionParameters(offer.ConnectionId), token);
                        return true;
                    }, ct);
                }

                await context.ExecuteBatchAsync(async (ctx, token) =>
                {
                    await ctx.FailDownloadAsync(new DownloadFailureData(operationId, failure, _time.GetUtcNow().UtcDateTime + FailedGrabRetry), token);
                    return true;
                }, ct);
                throw new ServiceUnavailableException(failure);
            }

            await context.ExecuteBatchAsync(async (ctx, token) =>
            {
                await ctx.StartDownloadAsync(new DownloadStartData(operationId, Limit(externalId!, 128)), token);
                return true;
            }, ct);
            _signals.Downloads.Notify();
            if (client.AcquisitionConnectionTypeId == AcquisitionConnectionType.Torrent) _signals.Torrents.Notify();
            return startsNow && await PrioritizeAsync(context, operationId, ct);
        }

        // Also when the request was cancelled; a failure here must not hide the one that led to it.
        private async Task ReleaseReservationAsync(LogicContext context, long operationId, bool manual, long indexerId)
        {
            try
            {
                await context.ExecuteBatchAsync(async (ctx, token) =>
                {
                    if (!manual) await ctx.ReturnIndexerGrabAsync(new AcquisitionConnectionParameters(indexerId), token);
                    await ctx.FailDownloadAsync(new DownloadFailureData(operationId, "acquisition_grab_failed", _time.GetUtcNow().UtcDateTime + FailedGrabRetry), token);
                    return true;
                }, CancellationToken.None);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "The reservation of operation {OperationId} could not be released.", operationId);
            }
        }

        // The NZB or the torrent of a release into the staging folder of a job of Jularr's own Usenet or torrent downloader; a limit of the indexer comes back on its own.
        private async Task<(string? ExternalId, string? Failure, NewznabException? RateLimited, bool TunnelDown)> FetchReleaseFileAsync(LogicContext context, AcquisitionConnectionType clientType,
            DownloadStoragePaths nativePaths, long operationId, Uri downloadUri, long indexerId, bool useVpn, MediaType? mediaType, MediaSubtype? subtype, CancellationToken ct)
        {
            string? failure = null;
            string? externalId = null;
            NewznabException? rateLimited = null;
            var tunnelDown = false;
            if (clientType == AcquisitionConnectionType.Usenet)
            {
                var staging = await nativePaths.PrepareIncompleteAsync(operationId, ct, mediaType, subtype);
                var stage = "workspace";
                try
                {
                    Directory.CreateDirectory(staging);
                    File.Delete(Path.Combine(staging, UsenetJob.NzbName));
                    stage = "transfer";
                    using var route = await _routes.OpenAsync(context, useVpn, _newznab, ct);
                    await route.Client.DownloadNzbAsync(downloadUri, Path.Combine(staging, UsenetJob.NzbName), ct,
                        bytes => nativePaths.ReserveWrite(operationId, staging, bytes));
                    externalId = UsenetJob.ExternalId;
                }
                catch (Exception exception) when (RoutedClients.TunnelLost(exception) is not null)
                {
                    tunnelDown = true;
                }
                catch (NewznabException exception)
                {
                    // Never log an exception: its message or inner exception can contain the signed URL.
                    _logger.LogWarning("NZB download failed for operation {OperationId}, indexer {IndexerId}: {Failure}; HTTP {StatusCode}; timeout {TimedOut}; transport {TransportError}.",
                        operationId, indexerId, exception.Failure, (int?)exception.StatusCode, exception.InnerException is OperationCanceledException,
                        exception.InnerException is HttpRequestException transport ? transport.HttpRequestError : (HttpRequestError?)null);
                    failure = GrabFailureKey(exception);
                    rateLimited = exception.Failure == NewznabFailure.RateLimited ? exception : null;
                }
                catch (IOException exception)
                {
                    _logger.LogWarning("NZB I/O failed for operation {OperationId}, indexer {IndexerId}, stage {Stage}: {ExceptionType}; HResult {HResult}.",
                        operationId, indexerId, stage, exception.GetType().Name, exception.HResult);
                    failure = "acquisition_unavailable";
                }
                catch (UnauthorizedAccessException exception)
                {
                    _logger.LogWarning("NZB access denied for operation {OperationId}, indexer {IndexerId}, stage {Stage}: {ExceptionType}; HResult {HResult}.",
                        operationId, indexerId, stage, exception.GetType().Name, exception.HResult);
                    throw;
                }

                if ((failure is not null || tunnelDown) && Directory.Exists(staging))
                {
                    Directory.Delete(staging, recursive: true);
                }
            }
            else
            {
                // Jularr's own engine keeps the magnet or the checked .torrent in staging; peers are reached only later, through the VPN.
                var staging = await nativePaths.PrepareIncompleteAsync(operationId, ct, mediaType, subtype);
                try
                {
                    Directory.CreateDirectory(staging);
                    byte[] infoHash;
                    if (downloadUri.Scheme.Equals("magnet", StringComparison.OrdinalIgnoreCase))
                    {
                        infoHash = MagnetLink.Parse(downloadUri.OriginalString).InfoHash;
                        await File.WriteAllTextAsync(Path.Combine(staging, TorrentDownloader.MagnetName), downloadUri.OriginalString, ct);
                    }
                    else
                    {
                        var file = Path.Combine(staging, TorrentDownloader.TorrentName);
                        File.Delete(file);
                        using var route = await _routes.OpenAsync(context, useVpn, _newznab, ct);
                        await route.Client.DownloadNzbAsync(downloadUri, file, ct, bytes => nativePaths.ReserveWrite(operationId, staging, bytes));
                        infoHash = TorrentMetainfo.Parse(await File.ReadAllBytesAsync(file, ct)).InfoHash;
                    }

                    // A retry of the same torrent goes on with the verified pieces of the earlier try.
                    await TorrentResume.TakeOverAsync(staging, infoHash,
                        async earlierId => (await context.ExecuteBatchAsync((ctx, token) => ctx.ReadActiveDownloadsAsync(token, earlierId), ct)).Count > 0, ct);
                    externalId = TorrentJob.ExternalId;
                }
                catch (Exception exception) when (RoutedClients.TunnelLost(exception) is not null)
                {
                    tunnelDown = true;
                }
                catch (NewznabException exception)
                {
                    failure = GrabFailureKey(exception);
                    rateLimited = exception.Failure == NewznabFailure.RateLimited ? exception : null;
                }
                catch (InvalidDataException)
                {
                    failure = "acquisition_grab_failed";
                }
                catch (IOException)
                {
                    failure = "acquisition_unavailable";
                }

                if ((failure is not null || tunnelDown) && Directory.Exists(staging))
                {
                    Directory.Delete(staging, recursive: true);
                }
            }

            return (externalId, failure, rateLimited, tunnelDown);
        }

        // The tunnel an indexer chose is not up: the grab rests in the queue with the reason and is fetched again, from the same protected link, after a short rest.
        private async Task WaitForTunnelAsync(LogicContext context, long operationId, Uri downloadUri, CancellationToken ct)
        {
            var until = _time.GetUtcNow().UtcDateTime + TunnelWait;
            await context.ExecuteBatchAsync(async (ctx, token) =>
            {
                await ctx.WaitForIndexerAsync(new DownloadIndexerWaitData(operationId, until, _protector.Protect(Encoding.UTF8.GetBytes(downloadUri.OriginalString))), token);
                await ctx.SetDownloadHintAsync(new DownloadHintData(operationId, "vpn_unavailable"), token);
                return true;
            }, ct);
        }

        // Whether the indexer of a release is reached through a VPN; a release added by hand (connection 0) has no indexer to ask.
        private static async Task<bool> IndexerUsesVpnAsync(LogicContext context, long indexerId, CancellationToken ct)
        {
            if (indexerId <= 0) return false;
            try
            {
                return (await context.ExecuteBatchAsync((ctx, token) => ctx.ReadAcquisitionConnectionAsync(indexerId, token), ct, SqlAccessMode.ReadOnly)).UseVpn;
            }
            catch (KeyNotFoundException)
            {
                // An indexer that is gone cannot say how to reach it: the release is refused, never fetched directly.
                throw new DataValidationException("CandidateId", "indexer_removed");
            }
        }

        // The grab waits in the queue, not failed, until the indexer's pause ends; its link waits protected like a key. The indexer rests for the wait it asked for.
        private async Task WaitForIndexerAsync(LogicContext context, long operationId, long indexerId, Uri downloadUri, NewznabException rateLimited, CancellationToken ct)
        {
            var until = _time.GetUtcNow().UtcDateTime + (rateLimited.RetryAfter is { } asked && asked > IndexerWait ? asked : IndexerWait);
            await context.ExecuteBatchAsync(async (ctx, token) =>
            {
                await ctx.RecordIndexerUseAsync(new IndexerUseData(indexerId, 0, false, rateLimited.RetryAfter is { } wait ? (int)Math.Ceiling(wait.TotalSeconds) : null), token);
                await ctx.WaitForIndexerAsync(new DownloadIndexerWaitData(operationId, until, _protector.Protect(Encoding.UTF8.GetBytes(downloadUri.OriginalString))), token);
                // Every wait names its own reason: one that came from the tunnel does not outlast it.
                await ctx.SetDownloadHintAsync(new DownloadHintData(operationId, null), token);
                return true;
            }, ct);
            _logger.LogInformation("The indexer {IndexerId} limited the grab of operation {OperationId}; it is fetched again after {WaitUntil:u}.", indexerId, operationId, until);
        }

        // A grab its indexer limited, once the pause is over: the same release is fetched again, with no new search. A pause that lasts longer keeps it waiting;
        // anything else the fetch says is a failed download, which searches the title again.
        public async Task ResumeLimitedGrabAsync(LogicContext context, DownloadData download, AcquisitionConnectionType clientType, CancellationToken ct)
        {
            var now = _time.GetUtcNow().UtcDateTime;
            AcquisitionConnectionData? indexer = null;
            try
            {
                indexer = download.IndexerConnectionId is { } indexerId ? await context.ExecuteBatchAsync((ctx, token) => ctx.ReadAcquisitionConnectionAsync(indexerId, token), ct) : null;
            }
            catch (KeyNotFoundException)
            {
            }

            if (indexer is null || download.ProtectedDownloadUrl is null)
            {
                await context.ExecuteBatchAsync(async (ctx, token) =>
                {
                    await ctx.FailDownloadAsync(new DownloadFailureData(download.OperationId, "indexer_removed", now), token);
                    return true;
                }, ct);
                return;
            }

            if (indexer.RetryAt is { } retryAt && retryAt > now)
            {
                await context.ExecuteBatchAsync(async (ctx, token) =>
                {
                    await ctx.WaitForIndexerAsync(new DownloadIndexerWaitData(download.OperationId, retryAt, download.ProtectedDownloadUrl), token);
                    await ctx.SetDownloadHintAsync(new DownloadHintData(download.OperationId, null), token);
                    return true;
                }, ct);
                return;
            }

            // Without its storage the grab waits a while longer.
            var downloadUri = new Uri(Encoding.UTF8.GetString(_protector.Unprotect(download.ProtectedDownloadUrl)));
            DownloadStoragePaths paths;
            try
            {
                paths = await _downloads.OpenAsync(context, clientType == AcquisitionConnectionType.Usenet ? DownloadStorageArea.Usenet : DownloadStorageArea.Torrent, ct);
            }
            catch (ServiceUnavailableException)
            {
                await context.ExecuteBatchAsync(async (ctx, token) =>
                {
                    await ctx.WaitForIndexerAsync(new DownloadIndexerWaitData(download.OperationId, now + IndexerWait, download.ProtectedDownloadUrl), token);
                    await ctx.SetDownloadHintAsync(new DownloadHintData(download.OperationId, null), token);
                    return true;
                }, ct);
                return;
            }

            var (externalId, failure, rateLimited, tunnelDown) = await FetchReleaseFileAsync(context, clientType, paths, download.OperationId, downloadUri, indexer.Id, indexer.UseVpn,
                download.MediaTypeId, download.MediaSubtypeId, ct);
            if (tunnelDown)
            {
                await WaitForTunnelAsync(context, download.OperationId, downloadUri, ct);
                return;
            }

            if (rateLimited is not null)
            {
                await WaitForIndexerAsync(context, download.OperationId, indexer.Id, downloadUri, rateLimited, ct);
                return;
            }

            await context.ExecuteBatchAsync(async (ctx, token) =>
            {
                if (failure is not null)
                {
                    await ctx.FailDownloadAsync(new DownloadFailureData(download.OperationId, failure, now), token);
                }
                else
                {
                    await ctx.StartDownloadAsync(new DownloadStartData(download.OperationId, Limit(externalId!, 128)), token);
                    await ctx.SetDownloadHintAsync(new DownloadHintData(download.OperationId, null), token);
                }

                return true;
            }, ct);
            if (failure is null)
            {
                _signals.Downloads.Notify();
                if (clientType == AcquisitionConnectionType.Torrent) _signals.Torrents.Notify();
            }
        }

        // The download goes before the others: SABnzbd and Jularr's own downloaders take the forced priority, qBittorrent puts the torrent first. The download is queued either way.
        private async Task<bool> PrioritizeAsync(LogicContext context, long operationId, CancellationToken ct)
        {
            if (await context.ExecuteBatchAsync((ctx, token) => ctx.ReadDownloadActionAsync(operationId, token), ct) is not { } download)
            {
                return false;
            }

            try
            {
                return download.AcquisitionConnectionTypeId == AcquisitionConnectionType.Qbittorrent
                    ? await DownloadActions.MoveAsync(context, _sabnzbd, _qbittorrent, _protector, download, null, true, ct)
                    : await DownloadActions.PrioritizeAsync(context, _sabnzbd, _protector, download, DownloadPriorityType.Force, ct);
            }
            catch (ServiceUnavailableException)
            {
                return false;
            }
        }

        private async Task RequireClientImportSourceAsync(LogicContext context, AcquisitionConnectionData client, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(client.RemotePath) || client.DownloadStorageMountId is null && string.IsNullOrWhiteSpace(client.LocalPath)
                || client.AcquisitionConnectionTypeId == AcquisitionConnectionType.Qbittorrent
                    && client.RemotePath.TrimEnd('/', '\\').Length == 0)
            {
                throw new ServiceUnavailableException("acquisition_import_path_unconfigured");
            }

            try
            {
                if (client.DownloadStorageMountId is { } mountId)
                {
                    var mount = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadStorageMountAsync(mountId, token), ct);
                    if (await _storage.Open(mount).GetAsync(client.LocalPath ?? "", ct) is not { IsDirectory: true })
                    {
                        throw new ServiceUnavailableException("acquisition_import_path_unconfigured");
                    }
                }
                else
                {
                    var directory = StorageFileSystem.ResolveDirectory(client.LocalPath!, "");
                    if (!Directory.Exists(directory))
                    {
                        throw new ServiceUnavailableException("acquisition_import_path_unconfigured");
                    }
                }
            }
            catch (Exception exception) when (exception is NasMountException or IOException or UnauthorizedAccessException)
            {
                throw new ServiceUnavailableException("acquisition_import_path_unconfigured");
            }
        }

        private async Task<bool> SearchIndexerAsync(RouteScope scope, AcquisitionConnectionData indexer, AcquisitionKind kind, int? igdbPlatform, IEnumerable<PlannedQuery> queries, SearchBudget budget,
            ConcurrentDictionary<string, ReleaseOffer> offers, IndexerUse use, bool automatic, CancellationToken ct)
        {
            // A slow indexer only costs its own share.
            using var share = new CancellationTokenSource(budget.IndexerTimeout, _time);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct, share.Token);
            var capabilities = ReadCapabilities(indexer);
            var categories = AcquisitionSelectionLogic.ReadCategories(kind, indexer.Categories, capabilities, igdbPlatform);
            var limit = Math.Min(PageLimit, capabilities?.MaximumLimit ?? PageLimit);
            var connection = new NewznabConnection(indexer.HttpAddress, AcquisitionConnectionInput.IndexerKey(_protector, indexer.ProtectedApiKey));
            try
            {
                // An indexer that chose VPN is asked through its tunnel only; the lease lasts for the round.
                using var route = await _routes.OpenAsync(scope, indexer.UseVpn, _newznab, ct);
                // The queries of one round go out together (an indexer answers each in about a second); the first failure stops the rest.
                await Parallel.ForEachAsync(queries, new ParallelOptions { MaxDegreeOfParallelism = QueriesAtOnce, CancellationToken = timeout.Token }, async (query, token) =>
                {
                    // Full pages continue up to the page budget; the result budget covers the whole search.
                    for (var page = 0; page < budget.MaxPages && offers.Count < budget.MaxResults; page++)
                    {
                        // The daily query limit also holds within one search: a query is counted before it is sent.
                        if (!AcquisitionConnectionLogic.HasQueries(indexer, Interlocked.Increment(ref use.Queries) - 1))
                        {
                            Interlocked.Decrement(ref use.Queries);
                            return;
                        }

                        var items = await route.Client.SearchAsync(connection, new NewznabQuery(query.Mode, query.Text, query.Parameters, query.AnyCategory ? [] : categories, limit, page * limit), token);
                        foreach (var item in items)
                        {
                            var offer = new ReleaseOffer(item.Title, indexer.Id, indexer.Name, indexer.Priority, item.Guid, item.DownloadUri, item.InfoUrl, item.SizeBytes, item.PublishedAt, [query.Stage])
                                { IndexerFlags = item.IndexerFlags, IsAudiobook = item.IsAudiobook };
                            offers.AddOrUpdate(offer.Identity, offer, (_, existing) => AcquisitionSelectionLogic.Merge(existing, offer));
                        }

                        if (items.Count < limit)
                        {
                            break;
                        }
                    }
                });

                return true;
            }
            catch (Exception exception) when (RoutedClients.TunnelLost(exception) is not null)
            {
                // A tunnel that is not up is no fault of the indexer: it neither backs off nor records a use.
                use.TunnelDown = true;
                return false;
            }
            catch (NewznabException exception)
            {
                // The wait the indexer asked for outlasts the usual backoff.
                if (exception.RetryAfter is { } wait)
                {
                    use.RetryAfterSeconds = Math.Max(use.RetryAfterSeconds, (int)Math.Ceiling(wait.TotalSeconds));
                }

                return false;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return false;
            }
        }

        private static string GrabFailureKey(NewznabException exception) => exception.Failure switch
        {
            NewznabFailure.Unavailable => "acquisition_unavailable",
            NewznabFailure.RateLimited => "acquisition_rate_limited",
            NewznabFailure.NotFound => "acquisition_file_missing",
            _ => "acquisition_grab_failed"
        };

        private sealed class OfferSet
        {
            public Dictionary<string, ReleaseOffer> Allowed { get; } = new(StringComparer.Ordinal);
            public Dictionary<string, ReleaseOffer> Rejected { get; } = new(StringComparer.Ordinal);
            public int Count => Allowed.Count + Rejected.Count;
        }

        private sealed class IndexerUse
        {
            public int Queries;
            public int RetryAfterSeconds;
            public bool Failed;
            public bool TunnelDown;
        }

        internal static NewznabCapabilities? ReadCapabilities(AcquisitionConnectionData indexer) =>
            indexer.Capabilities is null ? null : JsonSerializer.Deserialize<NewznabCapabilities>(indexer.Capabilities);

        private static string CacheKey(long wantedItemId) => "acquisition.offers." + wantedItemId.ToString(CultureInfo.InvariantCulture);

        private static string Limit(string value, int length) => value.Length <= length ? value : value[..length];
    }
}
