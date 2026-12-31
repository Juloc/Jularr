using System.Globalization;
using System.Text.Json;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Fields.Library;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Logic.Operation;
using Jularr.Backend.Data.System.Acquisition.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Storage;
using Jularr.Backend.Data.Enums.Storage;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Operation;
using Jularr.Backend.Service.Admin.Acquisition.V1;
using Jularr.Backend.Service.Admin.Media.V1;
using Jularr.Backend.Service.Admin.Provider.V1;
using Jularr.Backend.Service.Admin.Wanted.V1;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Sabnzbd;
using Jularr.Integrations.Data.Qbittorrent;
using Jularr.Integrations.Data.Usenet;
using Jularr.Integrations.Logic.Sabnzbd;
using Jularr.Integrations.Logic.Qbittorrent;
using Jularr.Integrations.Data.Nas;
using Jularr.Integrations.Data.Storage;
using Jularr.Integrations.Logic.Storage;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using OperationKind = Jularr.Backend.Data.Enums.Operation.OperationType;

namespace Jularr.Backend.Service.System.Acquisition.V1
{
    // The automatic search, as Sonarr's: a title is searched at every source once an event makes it due (it was added, its monitor resumed, a person pressed a search button,
    // a download of it failed) and again only for a retry. New releases and upgrades come from the indexers' feeds; only the sources without a feed are searched on their own rhythm.
    public sealed class SearchDueWantedV1 : SystemService<AcquisitionCycleParametersV1, NoData>
    {
        private const int BatchSize = 5;
        private const string InUseKey = "in_use";
        private static readonly TimeSpan Retry = TimeSpan.FromMinutes(30);
        private readonly WantedAcquisition _acquisition;
        private readonly TimeProvider _time;

        private readonly BaseNotices _notices;

        internal SearchDueWantedV1(WantedAcquisition acquisition, TimeProvider time, BaseNotices notices)
        {
            _notices = notices;
            _acquisition = acquisition;
            _time = time;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(AcquisitionCycleParametersV1 parameters) => ModuleRequirement.All("Acquisition");
        protected override ServicePermission GetPermission(AcquisitionCycleParametersV1 parameters, Type resultType) => new("system.acquisition");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var now = _time.GetUtcNow().UtcDateTime;
            var (due, connections, clients) = await Context.ExecuteBatchAsync(async (ctx, ct) => (await ctx.ReadDueWantedItemsAsync(new WantedDueData(now, BatchSize), ct),
                await ctx.ReadEnabledConnectionsAsync(AcquisitionConnectionRole.Search, ct), await ctx.ReadEnabledConnectionsAsync(AcquisitionConnectionRole.Download, ct)),
                CancellationToken);
            await SendNoticesAsync();
            if (connections.Count == 0)
            {
                return new UpdateResult(due.Count == 0);
            }

            foreach (var item in due)
            {
                // Sources are read per search, so today's counts and backoffs stay current through the cycle.
                (var target, connections) = await Context.ExecuteBatchAsync(async (ctx, ct) =>
                    (await ctx.ReadWantedTargetAsync(item.WantedItemId, ct), await ctx.ReadEnabledConnectionsAsync(AcquisitionConnectionRole.Search, ct)), CancellationToken);
                var plan = Plan(target, item, connections, now);
                try
                {
                    await SearchTargetAsync(target, plan, connections, clients);
                }
                catch (Exception) when (!CancellationToken.IsCancellationRequested)
                {
                    // A failed search still moves its target on, so it is not searched again in every cycle; the failure is raised.
                    await RecordAsync(target.WantedItemId, plan, "search_failed", true);
                    throw;
                }
            }

            return new UpdateResult(true);
        }

        // "Tell me": the requesters who asked to keep searching hear once their title is there. A failed send (base's tables missing) is tried again in the next cycle.
        private async Task SendNoticesAsync()
        {
            var notices = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadDueRequestNoticesAsync(ct), CancellationToken);
            foreach (var notice in notices.Where(_ => _notices.IsAvailable))
            {
                try
                {
                    if (!notice.IsTold)
                    {
                        await _notices.SendAvailableAsync(notice, CancellationToken);
                    }
                }
                catch (NpgsqlException)
                {
                    return;
                }

                await Context.ExecuteBatchAsync(async (ctx, ct) =>
                {
                    await ctx.MarkRequestNoticeSentAsync(notice, ct);
                    return true;
                }, CancellationToken);
            }
        }

        // Which sources a due title asks: all on an event or a retry, else the sources without a feed whose rhythm came round; and when those are next due.
        internal static SearchPlan Plan(WantedTargetData target, WantedDueItemData due, IReadOnlyList<AcquisitionConnectionData> connections, DateTime now)
        {
            var rhythm = SearchSources.Automatic(connections, target, now).Where(source => !AcquisitionConnectionLogic.HasFeed(source, target.MediaTypeId)).ToArray();
            DateTime? next = rhythm.Length == 0 ? null : rhythm.Min(source => AcquisitionConnectionLogic.NextPeriodicSearch(source, target.WantedItemId, now));
            var only = due.SearchesAll ? null : rhythm.Where(source => AcquisitionConnectionLogic.IsPeriodicDue(source, target.WantedItemId, due.LastSearchedAt, now))
                .Select(source => source.Id).ToHashSet();
            return new SearchPlan(due.SearchesAll, only, next, now);
        }

        private async Task SearchTargetAsync(WantedTargetData target, SearchPlan plan, IReadOnlyList<AcquisitionConnectionData> connections, IReadOnlyList<AcquisitionConnectionData> clients)
        {
            // Nothing of the rhythm is due (an interval changed since): only the next moment is kept.
            if (plan.Only is { Count: 0 })
            {
                await Context.ExecuteBatchAsync(async (ctx, ct) =>
                {
                    await ctx.ScheduleWantedRhythmAsync(new WantedPeriodicData(target.WantedItemId, plan.NextPeriodic), ct);
                    return true;
                }, CancellationToken);
                return;
            }

            if (target.Definition is null)
            {
                await RecordAsync(target.WantedItemId, plan, "profile_missing", false, plan.Now.AddDays(1));
                return;
            }

            // Series and Manga with volumes are searched by their missing units.
            if (target.MediaTypeId == MediaType.Series || target.MediaSubtypeId == MediaSubtype.Manga)
            {
                var units = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadUnitStatesAsync(target.WantedItemId, ct), CancellationToken);
                if (target.MediaTypeId == MediaType.Series || units.Count > 0)
                {
                    await SearchUnitsAsync(target, plan, units, clients);
                    return;
                }
            }

            var result = await _acquisition.SearchAsync(Context, target, connections, SearchDepth.Normal, automatic: true, CancellationToken, only: plan.Only);
            var languages = new SearchLanguages(RequestStateLogic.SearchedLanguages(target), RequestStateLogic.FoundLanguages(result.Selection.Ranked));
            if (result.Selection.Winner is not { } winner)
            {
                await RecordAsync(target.WantedItemId, plan, result.OutcomeKey, result.IndexersUnavailable, languages: languages);
                return;
            }

            try
            {
                await _acquisition.GrabAsync(Context, target, result.Offers[winner.Candidate.Id], winner.Score?.QualityKey, clients, CancellationToken, automatic: true, languages: winner.Candidate.Languages);
            }
            catch (ServiceUnavailableException exception)
            {
                await RecordAsync(target.WantedItemId, plan, exception.Code, true);
                return;
            }
            catch (DataValidationException exception) when (exception.Code == InUseKey)
            {
                // A running download holds the target; what it does not bring comes from the feed or the next event.
                await RecordAsync(target.WantedItemId, plan, InUseKey, false, languages: languages);
                return;
            }

            await RecordAsync(target.WantedItemId, plan, "grabbed", false, languages: languages);
        }

        // As Sonarr's season search: a season with nothing yet is searched as a pack first, then episode by episode; every season with something missing in one pass,
        // each until a search finds nothing to take. A Manga's volumes are one group.
        private async Task SearchUnitsAsync(WantedTargetData target, SearchPlan plan, IReadOnlyList<UnitStateData> units, IReadOnlyList<AcquisitionConnectionData> clients)
        {
            var grabbed = 0;
            var unavailable = false;
            string? outcome = null;
            var found = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var parentNumber in units.Where(unit => unit.NeedsSearch).Select(unit => unit.ParentNumber).Distinct().ToArray())
            {
                var size = units.Count(unit => unit.ParentNumber == parentNumber);
                for (var attempt = 0; attempt <= size && !unavailable; attempt++)
                {
                    if (AcquisitionSelectionLogic.ReadNextUnitScope(units, parentNumber, attempt == 0) is not { } scope)
                    {
                        break;
                    }

                    var indexers = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadEnabledConnectionsAsync(AcquisitionConnectionRole.Search, ct), CancellationToken);
                    var result = await _acquisition.SearchAsync(Context, target, indexers, SearchDepth.Normal, automatic: true, CancellationToken, scope, only: plan.Only);
                    unavailable = result.IndexersUnavailable;
                    found.UnionWith(RequestStateLogic.FoundLanguages(result.Selection.Ranked));
                    if (result.Selection.Winner is not { } winner)
                    {
                        outcome ??= result.OutcomeKey;
                        break;
                    }

                    try
                    {
                        await _acquisition.GrabAsync(Context, target, result.Offers[winner.Candidate.Id], winner.Score?.QualityKey, clients, CancellationToken, automatic: true, languages: winner.Candidate.Languages);
                    }
                    catch (ServiceUnavailableException exception)
                    {
                        await RecordAsync(target.WantedItemId, plan, exception.Code, true);
                        return;
                    }
                    catch (DataValidationException exception) when (exception.Code == InUseKey)
                    {
                        // A running download already holds part of the release; the group waits for it.
                        outcome ??= InUseKey;
                        break;
                    }

                    grabbed++;
                    units = AcquisitionSelectionLogic.Claim(units, scope, AcquisitionSelectionLogic.GetKind(target.MediaTypeId, target.MediaSubtypeId, target.IsAudiobook), winner.Candidate.Parsed);
                }

                if (unavailable)
                {
                    break;
                }
            }

            await RecordAsync(target.WantedItemId, plan, grabbed > 0 ? "grabbed" : outcome ?? "no_candidates", unavailable && grabbed == 0,
                languages: new SearchLanguages(RequestStateLogic.SearchedLanguages(target), [.. found]));
        }

        // A search no source could answer is tried again after a while; any other waits for the next event, and the sources without a feed for their rhythm.
        private Task RecordAsync(long wantedItemId, SearchPlan plan, string outcomeKey, bool unavailable, DateTime? retryAt = null, SearchLanguages? languages = null)
        {
            var retry = retryAt ?? (unavailable ? plan.Now + Retry : null);
            var periodic = !plan.SearchesAll && retry is not null ? retry : plan.NextPeriodic;
            return Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await ctx.RecordWantedSearchAsync(new WantedSearchOutcomeData(wantedItemId, outcomeKey, retry, periodic, plan.SearchesAll, !unavailable)
                    { SearchedLanguages = languages?.Searched, FoundLanguages = languages?.Found }, ct);
                return true;
            }, CancellationToken);
        }

        private sealed record SearchLanguages(string[] Searched, string[] Found);

        // Only: the sources asked (null: every automatic one); NextPeriodic: the next moment of the rhythm of the sources without a feed (null: there are none).
        internal sealed record SearchPlan(bool SearchesAll, IReadOnlySet<long>? Only, DateTime? NextPeriodic, DateTime Now);
    }

    public sealed class RefreshWantedMetadataV1 : SystemService<AcquisitionCycleParametersV1, NoData>
    {
        private readonly WorkMetadata _metadata;
        private readonly AniListMetadata _aniList;
        private readonly ILogger<RefreshWantedMetadataV1> _logger;

        internal RefreshWantedMetadataV1(WorkMetadata metadata, AniListMetadata aniList, ILogger<RefreshWantedMetadataV1> logger)
        {
            _metadata = metadata;
            _aniList = aniList;
            _logger = logger;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(AcquisitionCycleParametersV1 parameters) => ModuleRequirement.All("Acquisition");
        protected override ServicePermission GetPermission(AcquisitionCycleParametersV1 parameters, Type resultType) => new("system.acquisition");

        protected override async Task<IServiceOutput> OnExecute()
        {
            // Wanted series and Manga learn about new episodes and volumes once a day; a series by its TheTVDB id, by its TMDB id only while it has none.
            var stale = await Context.ExecuteBatchAsync((ctx, ct) =>
            {
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        identity."Namespace",
                        identity."Value",
                        identity."WorkId"
                    FROM
                        "WantedItems" AS wanted
                        JOIN "Works" AS work ON work."Id" = wanted."WorkId"
                        JOIN LATERAL (
                            SELECT
                                known."Namespace",
                                known."Value",
                                known."WorkId",
                                known."UpdatedAt"
                            FROM
                                "WorkExternalIdentities" AS known
                            WHERE
                                known."WorkId" = work."Id"
                                AND (known."Namespace" IN ('tvdb', 'tmdb_tv') AND work."MediaTypeId" = 2 OR known."Namespace" = 'anilist' AND work."MediaTypeId" = 3 AND NOT EXISTS (
                                    SELECT
                                        1
                                    FROM
                                        "WorkExternalIdentities" AS book
                                    WHERE
                                        book."WorkId" = work."Id"
                                        AND book."Namespace" = 'openlibrary'
                                ))
                            ORDER BY
                                known."Namespace" <> 'tvdb'
                            LIMIT 1
                        ) AS identity ON TRUE
                    WHERE
                        NOT wanted."IsPaused"
                        -- A book's two wishes ask about one Work.
                        AND NOT wanted."IsAudiobook"
                        AND identity."UpdatedAt" < now() - interval '1 day'
                    ORDER BY
                        identity."UpdatedAt"
                    LIMIT 5;
                    """;
                return ctx.ReadSql.ReadListAsync<WorkIdentityData>(sql, ct);
            }, CancellationToken);
            if (stale.Count == 0)
            {
                return new UpdateResult(true);
            }

            // Without a reachable provider the Works keep their known units.
            try
            {
                foreach (var identity in stale.Where(identity => identity.Namespace == AniListMetadata.Namespace))
                {
                    try
                    {
                        await _aniList.ImportAsync(Context, identity.Value, CancellationToken);
                    }
                    catch (KeyNotFoundException)
                    {
                        await Context.ExecuteBatchAsync(async (ctx, ct) =>
                        {
                            await ctx.TouchWorkIdentityAsync(identity, ct);
                            return true;
                        }, CancellationToken);
                    }
                }

                foreach (var identity in stale.Where(identity => identity.Namespace != AniListMetadata.Namespace))
                {
                    try
                    {
                        await _metadata.ImportSeriesAsync(Context, null, identity.Namespace, identity.Value, CancellationToken);
                    }
                    catch (Exception exception) when (exception is KeyNotFoundException or DataValidationException)
                    {
                        // An identity that belongs to another Work must not hold back the others; it is asked again after a day.
                        if (exception is DataValidationException)
                        {
                            _logger.LogWarning(exception, "Metadata of Work {WorkId} ({Namespace} {Value}) conflicts with another Work and is skipped until its next daily refresh.", identity.WorkId, identity.Namespace, identity.Value);
                        }

                        await Context.ExecuteBatchAsync(async (ctx, ct) =>
                        {
                            await ctx.TouchWorkIdentityAsync(identity, ct);
                            return true;
                        }, CancellationToken);
                    }
                }
            }
            catch (ServiceUnavailableException)
            {
                return new UpdateResult(false);
            }

            return new UpdateResult(true);
        }
    }

    // Parallel jobs use independent service invocations and SQL contexts.
    public sealed class DownloadUsenetV1 : SystemService<AcquisitionCycleParametersV1, NoData>
    {
        private static readonly TimeSpan ReservationGrace = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan InterruptedRetry = TimeSpan.FromMinutes(30);
        private readonly RunUsenetJobV1 _runner;
        private readonly DownloadImport _import;
        private readonly WantedAcquisition _acquisition;
        private readonly TimeProvider _time;

        internal DownloadUsenetV1(RunUsenetJobV1 runner, DownloadImport import, WantedAcquisition acquisition, TimeProvider time)
        {
            _runner = runner;
            _import = import;
            _acquisition = acquisition;
            _time = time;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(AcquisitionCycleParametersV1 parameters) => ModuleRequirement.All("Acquisition");
        protected override ServicePermission GetPermission(AcquisitionCycleParametersV1 parameters, Type resultType) => new("system.acquisition");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var (downloads, settings) = await Context.ExecuteBatchAsync(async (ctx, ct) =>
                (await ctx.ReadActiveDownloadsAsync(ct), await ctx.ReadDownloadStorageSettingsAsync(DownloadStorageArea.Usenet, ct)), CancellationToken);
            var jobs = new List<DownloadData>();
            var now = _time.GetUtcNow().UtcDateTime;
            foreach (var group in downloads.GroupBy(download => download.AcquisitionConnectionId))
            {
                var connection = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadAcquisitionConnectionAsync(group.Key, ct), CancellationToken);
                if (connection.AcquisitionConnectionTypeId != AcquisitionConnectionType.Usenet) continue;
                // A grab its indexer limited is fetched again once the pause is over; any other reservation without its NZB was interrupted.
                foreach (var stuck in group.Where(download => download.ExternalId is null && now - download.StartedAt > ReservationGrace))
                {
                    if (stuck.ProtectedDownloadUrl is not null)
                    {
                        await _acquisition.ResumeLimitedGrabAsync(Context, stuck, AcquisitionConnectionType.Usenet, CancellationToken);
                        continue;
                    }

                    await _import.FailAsync(Context, stuck.OperationId, DownloadLogic.InterruptedReasonKey, now + InterruptedRetry, CancellationToken);
                }

                jobs.AddRange(group.Where(download => download.ExternalId == UsenetJob.ExternalId && !download.IsPaused));
            }

            // Across its news servers the downloader keeps the queue's order: priority first, then the order a person gave.
            var order = downloads.Select((download, index) => (download.OperationId, index)).ToDictionary(item => item.OperationId, item => item.index);
            jobs.Sort((left, right) => order[left.OperationId].CompareTo(order[right.OperationId]));
            var progressed = 0;
            await Parallel.ForEachAsync(jobs, new ParallelOptions { MaxDegreeOfParallelism = settings.MaxParallelJobs, CancellationToken = CancellationToken }, async (download, ct) =>
            {
                if ((await _runner.ExecuteAsync<UpdateResult>(new DownloadJobParametersV1(download.OperationId), default, ct)).Success) Interlocked.Exchange(ref progressed, 1);
            });
            return new UpdateResult(progressed != 0);
        }
    }

    public sealed class RunUsenetJobV1 : SystemService<DownloadJobParametersV1, NoData>
    {
        private static readonly TimeSpan PassLength = TimeSpan.FromSeconds(45);
        private static readonly TimeSpan InterruptedRetry = TimeSpan.FromMinutes(30);
        private static readonly TimeSpan WaitingRest = TimeSpan.FromMinutes(15);
        private const string WaitingName = "job.waiting";
        private readonly UsenetJob _jobs;
        private readonly DownloadImport _import;
        private readonly TimeProvider _time;
        private readonly DownloadStorage _downloads;

        internal RunUsenetJobV1(UsenetJob jobs, DownloadImport import, TimeProvider time, DownloadStorage downloads)
        {
            _downloads = downloads;
            _jobs = jobs;
            _import = import;
            _time = time;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(DownloadJobParametersV1 parameters) => ModuleRequirement.All("Acquisition");
        protected override ServicePermission GetPermission(DownloadJobParametersV1 parameters, Type resultType) => new("system.acquisition");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var active = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadActiveDownloadsAsync(ct, Parameters.OperationId), CancellationToken);
            if (active.SingleOrDefault() is not { } download || download.ExternalId != UsenetJob.ExternalId || download.IsPaused) return new UpdateResult(false);
            var connection = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadAcquisitionConnectionAsync(download.AcquisitionConnectionId, ct), CancellationToken);
            if (connection.AcquisitionConnectionTypeId != AcquisitionConnectionType.Usenet) return new UpdateResult(false);
            DownloadStoragePaths paths;
            try
            {
                paths = await _downloads.OpenAsync(Context, DownloadStorageArea.Usenet, CancellationToken);
            }
            catch (ServiceUnavailableException exception)
            {
                await _import.AttentionAsync(Context, download.OperationId, exception.Code, null, CancellationToken);
                return new UpdateResult(false);
            }

            using var lease = paths.TryStartJob(download.OperationId);
            if (lease is null) return new UpdateResult(false);
            var waiting = Path.Combine(paths.Incomplete(download.OperationId, download.MediaTypeId, download.MediaSubtypeId), WaitingName);
            if (File.Exists(waiting) && _time.GetUtcNow().UtcDateTime - File.GetLastWriteTimeUtc(waiting) < WaitingRest) return new UpdateResult(false);
            return new UpdateResult(await RunAsync(download, connection, paths));
        }

        private async Task<bool> RunAsync(DownloadData download, AcquisitionConnectionData connection, DownloadStoragePaths paths)
        {
            var staging = paths.Incomplete(download.OperationId, download.MediaTypeId, download.MediaSubtypeId);
            UsenetPassResult pass;
            using var reporter = new PassProgress(Context, download.OperationId, CancellationToken);
            try
            {
                pass = paths.IsComplete(download.OperationId, download.MediaTypeId, download.MediaSubtypeId)
                    ? new UsenetPassResult(UsenetPassState.Completed, 100, 0, 0, outputPath: paths.Complete(download.OperationId, download.MediaTypeId, download.MediaSubtypeId))
                    : await _jobs.RunAsync(Context, connection, staging, _time.GetUtcNow() + PassLength, CancellationToken, paths, download.OperationId, reporter.ReportAsync, reporter.Finish);
            }
            catch (UsenetException exception) when (exception.Failure is UsenetFailure.Unauthorized or UsenetFailure.ConnectionLimit)
            {
                await WaitAsync(download, staging, exception.Failure == UsenetFailure.Unauthorized ? "usenet_credentials_rejected" : "usenet_connection_limit");
                return false;
            }
            catch (ServiceUnavailableException exception)
            {
                await _import.AttentionAsync(Context, download.OperationId, exception.Code, null, CancellationToken);
                return false;
            }
            catch (Exception exception) when (exception is NasMountException or IOException or UnauthorizedAccessException)
            {
                await _import.AttentionAsync(Context, download.OperationId, "download_storage_unavailable", null, CancellationToken);
                return false;
            }
            catch (UsenetException)
            {
                // A lost NZB or an unreachable server retries the release later.
                await _import.FailAsync(Context, download.OperationId, DownloadLogic.InterruptedReasonKey, _time.GetUtcNow().UtcDateTime + InterruptedRetry, CancellationToken);
                return false;
            }

            switch (pass.State)
            {
                case UsenetPassState.Downloading:
                    var progress = new[]
                    {
                        new
                        {
                            download.OperationId, pass.ProgressPercent, pass.SizeBytes, pass.RemainingBytes, EtaSeconds = (int?)null, DownloadStateTypeId = (byte)DownloadStateType.Downloading,
                            KeepsPause = true
                        }
                    };
                    await Context.ExecuteBatchAsync(async (ctx, ct) =>
                    {
                        await ctx.UpdateDownloadProgressAsync(new DownloadProgressData(JsonSerializer.Serialize(progress)), ct);
                        return true;
                    }, CancellationToken);
                    return pass.Progressed;
                case UsenetPassState.Waiting:
                    await WaitAsync(download, staging, pass.ReasonKey!);
                    return false;
                case UsenetPassState.Failed:
                    // The cleanup pass clears the job's folders of a release fault; nothing is marked as waiting in them.
                    await _import.FailAsync(Context, download.OperationId, pass.ReasonKey ?? DownloadLogic.FailedReasonKey, _time.GetUtcNow().UtcDateTime, CancellationToken);
                    return false;
                default:
                    try
                    {
                        await Context.ExecuteBatchAsync(async (ctx, ct) =>
                        {
                            await ctx.SetDownloadStageAsync(new DownloadOperationParameters(download.OperationId), DownloadStateType.Moving, ct);
                            return true;
                        }, CancellationToken);
                        var extensions = LibraryFileTypes.GetImportExtensions(download.MediaTypeId, download.MediaSubtypeId);
                        var complete = await paths.CompleteAsync(download.OperationId, pass.OutputPath!, extensions, CancellationToken, download.MediaTypeId, download.MediaSubtypeId);
                        var state = new StorageScanState();
                        var files = StorageFileSystem.EnumerateFiles(complete, extensions, state, CancellationToken).ToArray();
                        await _import.PlaceAsync(Context, download, new LocalStorageFiles(complete), new ImportSourceRef(null, complete, ""), files, state.IsComplete, CancellationToken);
                    }
                    catch (ServiceUnavailableException exception)
                    {
                        await WaitAsync(download, staging, exception.Code);
                        return false;
                    }
                    catch (Exception exception) when (exception is NasMountException or IOException or UnauthorizedAccessException)
                    {
                        await WaitAsync(download, staging, "download_storage_unavailable");
                        return false;
                    }
                    break;
            }

            // Staging is kept only while the import waits for the Owner; that wait rests like any other.
            if (await Context.ExecuteBatchAsync((ctx, ct) => ctx.IsDownloadImportedAsync(new DownloadOperationParameters(download.OperationId), ct), CancellationToken))
            {
                paths.RemoveCompleted(download.OperationId);
                return true;
            }

            await MarkWaitingAsync(download, staging);
            return false;
        }

        private async Task WaitAsync(DownloadData download, string staging, string reasonKey)
        {
            await _import.AttentionAsync(Context, download.OperationId, reasonKey, null, CancellationToken);
            await MarkWaitingAsync(download, staging);
        }

        private async Task MarkWaitingAsync(DownloadData download, string staging)
        {
            try
            {
                await File.WriteAllTextAsync(Path.Combine(staging, WaitingName), "", CancellationToken);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                await _import.AttentionAsync(Context, download.OperationId, "download_storage_unavailable", null, CancellationToken);
            }
        }
    }

    public sealed class MonitorDownloadsV1 : SystemService<AcquisitionCycleParametersV1, NoData>
    {
        private static readonly TimeSpan LostAfter = TimeSpan.FromMinutes(15);
        private static readonly TimeSpan ReservationGrace = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan InterruptedRetry = TimeSpan.FromMinutes(30);
        private const int DirectPerCycle = 5;
        private readonly SabnzbdClient _sabnzbd;
        private readonly QbittorrentClient _qbittorrent;
        private readonly IDataProtector _protector;
        private readonly TimeProvider _time;
        private readonly DownloadImport _import;
        private readonly StorageAccess _storage;
        private readonly RunDirectDownloadJobV1 _runner;
        private readonly SourceGateRelease _gates;
        private readonly ILogger<MonitorDownloadsV1> _logger;

        internal MonitorDownloadsV1(SabnzbdClient sabnzbd, QbittorrentClient qbittorrent, DownloadImport import, IDataProtectionProvider protection, TimeProvider time, StorageAccess storage, RunDirectDownloadJobV1 runner,
            SourceGateRelease gates, ILogger<MonitorDownloadsV1> logger)
        {
            _logger = logger;
            _runner = runner;
            _gates = gates;
            _storage = storage;
            _sabnzbd = sabnzbd;
            _qbittorrent = qbittorrent;
            _import = import;
            _protector = protection.CreateProtector(AcquisitionConnectionInput.ProtectorPurpose);
            _time = time;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(AcquisitionCycleParametersV1 parameters) => ModuleRequirement.All("Acquisition");
        protected override ServicePermission GetPermission(AcquisitionCycleParametersV1 parameters, Type resultType) => new("system.acquisition");

        protected override async Task<IServiceOutput> OnExecute()
        {
            // The source's wait is over or the browser is through its check: what waited for it asks once more. Until then it says when.
            if (_gates.IsDue())
            {
                if (await Context.ExecuteBatchAsync((ctx, ct) => ctx.ResumeSourceDownloadsAsync(new SourceResumeData(null), ct), CancellationToken) > 0) _gates.Released();
            }
            else
            {
                var at = _gates.NextAt().UtcDateTime;
                var next = new DateTime(at.Ticks - at.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
                await Context.ExecuteBatchAsync((ctx, ct) => ctx.ShowSourceRetryAsync(new SourceRetryData(next), ct), CancellationToken);
            }

            var downloads = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadActiveDownloadsAsync(ct), CancellationToken);
            foreach (var group in downloads.GroupBy(download => download.AcquisitionConnectionId))
            {
                // An unreachable client keeps its downloads running.
                var connection = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadAcquisitionConnectionAsync(group.Key, ct), CancellationToken);
                if (DirectSources.IsDirect(connection.AcquisitionConnectionTypeId))
                {
                    var settings = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadDownloadStorageSettingsAsync(DownloadStorageArea.Direct, ct), CancellationToken);
                    await Parallel.ForEachAsync(group.Take(DirectPerCycle),
                        new ParallelOptions { MaxDegreeOfParallelism = settings.MaxParallelJobs, CancellationToken = CancellationToken },
                        async (download, ct) =>
                        {
                            // One broken direct download never stops the others or the rest of the cycle.
                            try
                            {
                                await _runner.ExecuteAsync<UpdateResult>(new DownloadJobParametersV1(download.OperationId), default, ct);
                            }
                            catch (Exception exception) when (!ct.IsCancellationRequested)
                            {
                                _logger.LogWarning(exception, "Direct download {OperationId} failed in this cycle.", download.OperationId);
                            }
                        });

                    continue;
                }

                // Jularr's own Usenet and torrent downloads run in DownloadUsenetV1 and DownloadTorrentsV1.
                if (connection.AcquisitionConnectionTypeId is AcquisitionConnectionType.Usenet or AcquisitionConnectionType.Torrent)
                {
                    continue;
                }

                // A torrent client reports the state of its torrents; the finished file is read from its folder.
                if (connection.AcquisitionConnectionTypeId == AcquisitionConnectionType.Qbittorrent)
                {
                    var torrentClient = new QbittorrentConnection(connection.HttpAddress, connection.Username,
                        AcquisitionConnectionInput.Unprotect(_protector, connection.ProtectedPassword));
                    QbittorrentSnapshot snapshot;
                    try
                    {
                        var hashes = group.Select(download => download.ExternalId).OfType<string>().ToArray();
                        snapshot = await _qbittorrent.GetSnapshotAsync(torrentClient, hashes, CancellationToken);
                    }
                    catch (Exception exception) when (exception is HttpRequestException or QbittorrentException or JsonException
                        || exception is TaskCanceledException && !CancellationToken.IsCancellationRequested)
                    {
                        continue;
                    }

                    var torrents = snapshot.Torrents.ToDictionary(torrent => torrent.Hash, StringComparer.Ordinal);
                    var torrentProgress = group.Where(download => download.ExternalId is not null && torrents.ContainsKey(download.ExternalId!))
                        .Select(download =>
                        {
                            var torrent = torrents[download.ExternalId!];
                            return new
                            {
                                download.OperationId,
                                ProgressPercent = (int?)Math.Clamp((int)Math.Round(torrent.Progress * 100), 0, 99),
                                SizeBytes = (long?)torrent.SizeBytes,
                                RemainingBytes = (long?)Math.Max(0, torrent.SizeBytes - torrent.DownloadedBytes),
                                EtaSeconds = torrent.DownloadSpeed > 0
                                    ? (int?)Math.Min(int.MaxValue, Math.Ceiling((double)Math.Max(0, torrent.SizeBytes - torrent.DownloadedBytes) / torrent.DownloadSpeed))
                                    : null,
                                DownloadStateTypeId = (byte)DownloadLogic.ReadDownloadState(torrent.IsPaused ? "Paused" : torrent.IsFailed ? "Failed" : "Downloading")
                            };
                        })
                        .ToArray();
                    if (torrentProgress.Length > 0)
                    {
                        await Context.ExecuteBatchAsync(async (ctx, ct) =>
                        {
                            await ctx.UpdateDownloadProgressAsync(new DownloadProgressData(JsonSerializer.Serialize(torrentProgress)), ct);
                            return true;
                        }, CancellationToken);
                    }

                    foreach (var download in group)
                    {
                        if (download.ExternalId is not { } hash || !torrents.TryGetValue(hash, out var torrent))
                        {
                            if (_time.GetUtcNow().UtcDateTime - download.StartedAt > LostAfter)
                                await _import.FailAsync(Context, download.OperationId, DownloadLogic.InterruptedReasonKey,
                                    _time.GetUtcNow().UtcDateTime + InterruptedRetry, CancellationToken);
                            continue;
                        }

                        if (torrent.IsFailed)
                        {
                            await _import.FailAsync(Context, download.OperationId, DownloadLogic.InterruptedReasonKey,
                                _time.GetUtcNow().UtcDateTime + InterruptedRetry, CancellationToken);
                        }
                        else if (torrent.IsCompleted)
                        {
                            // Import only the exact hash registered by the grab, never an adjacent torrent.
                            await ImportAsync(download, connection, torrent.ContentPath);
                        }
                    }

                    continue;
                }
                var client = new SabnzbdConnection(connection.HttpAddress, AcquisitionConnectionInput.Unprotect(_protector, connection.ProtectedApiKey));
                SabnzbdQueueSnapshot queue;
                SabnzbdHistorySnapshot history;
                try
                {
                    var ids = group.Select(download => download.ExternalId).OfType<string>().ToArray();
                    queue = await _sabnzbd.GetQueueAsync(client, ids, CancellationToken);
                    history = await _sabnzbd.GetHistoryAsync(client, ids, CancellationToken);
                }
                catch (Exception exception) when (exception is HttpRequestException or SabnzbdException or JsonException
                    || exception is TaskCanceledException && !CancellationToken.IsCancellationRequested)
                {
                    continue;
                }

                // Queue progress is written in one batch.
                var jobs = queue.Jobs.GroupBy(job => job.NzoId, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
                var progress = group.Where(download => download.ExternalId is not null && jobs.ContainsKey(download.ExternalId))
                    .Select(download =>
                    {
                        var job = jobs[download.ExternalId!];
                        return new
                        {
                            download.OperationId,
                            ProgressPercent = job.Percentage is { } value ? (int?)Math.Clamp((int)Math.Round(value), 0, 99) : null,
                            job.SizeBytes,
                            job.RemainingBytes,
                            EtaSeconds = job.TimeLeftSeconds,
                            DownloadStateTypeId = (byte)DownloadLogic.ReadDownloadState(job.Status),

                            // SABnzbd's own order and priority, as its queue shows them.
                            DownloadPriorityTypeId = job.Priority is { } priority ? (byte?)(priority + 2) : null,
                            QueuePosition = job.Index
                        };
                    })
                    .ToArray();
                if (progress.Length > 0)
                {
                    await Context.ExecuteBatchAsync(async (ctx, ct) =>
                    {
                        await ctx.UpdateDownloadProgressAsync(new DownloadProgressData(JsonSerializer.Serialize(progress)), ct);
                        return true;
                    }, CancellationToken);
                }

                foreach (var download in group.Where(download => download.ExternalId is null || !jobs.ContainsKey(download.ExternalId)))
                {
                    if (download.ExternalId is null)
                    {
                        await RecoverAsync(download, client);
                    }
                    else
                    {
                        await TrackAsync(download, connection, history);
                    }
                }
            }

            // Whether downloads are still running tells the worker how soon to look again.
            var cleanups = await _import.ProcessCleanupAsync(Context, CancellationToken);
            return new UpdateResult(downloads.Count > 0 || cleanups > 0);
        }

        private async Task RecoverAsync(DownloadData download, SabnzbdConnection client)
        {
            // A grab interrupted between client and database is adopted or retried.
            var age = _time.GetUtcNow().UtcDateTime - download.StartedAt;
            if (age < ReservationGrace)
            {
                return;
            }

            string? nzoId;
            try
            {
                nzoId = await _sabnzbd.FindJobAsync(client, download.Title, CancellationToken);
            }
            catch (Exception exception) when (exception is HttpRequestException or SabnzbdException or JsonException
                || exception is TaskCanceledException && !CancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (nzoId is not null)
            {
                await Context.ExecuteBatchAsync(async (ctx, ct) =>
                {
                    await ctx.StartDownloadAsync(new DownloadStartData(download.OperationId, nzoId), ct);
                    return true;
                }, CancellationToken);
            }
            else if (age > LostAfter)
            {
                await _import.FailAsync(Context, download.OperationId, DownloadLogic.InterruptedReasonKey, _time.GetUtcNow().UtcDateTime + InterruptedRetry, CancellationToken);
            }
        }

        private async Task TrackAsync(DownloadData download, AcquisitionConnectionData connection, SabnzbdHistorySnapshot history)
        {
            var now = _time.GetUtcNow().UtcDateTime;
            var finished = history.Jobs.FirstOrDefault(job => job.NzoId == download.ExternalId);
            if (finished is null)
            {
                // A job the client no longer knows is retried later.
                if (now - download.StartedAt > LostAfter)
                {
                    await _import.FailAsync(Context, download.OperationId, DownloadLogic.InterruptedReasonKey, now + InterruptedRetry, CancellationToken);
                }

                return;
            }

            if (finished.IsFailed)
            {
                var releaseFault = SabnzbdFailureKinds.IsReleaseFault(finished.FailureKind);
                await _import.FailAsync(Context, download.OperationId, releaseFault ? DownloadLogic.FailedReasonKey : DownloadLogic.InterruptedReasonKey, releaseFault ? now : now + InterruptedRetry, CancellationToken);
                return;
            }

            // Post-processing continues until the client reports completion.
            if (finished.IsCompleted)
            {
                await ImportAsync(download, connection, finished.StoragePath);
                return;
            }

            var state = new[] { new { download.OperationId, ProgressPercent = (int?)null, SizeBytes = (long?)null, RemainingBytes = (long?)0, EtaSeconds = (int?)null,
                DownloadStateTypeId = (byte)(finished.Status is "QuickCheck" or "Verifying" or "Repairing" or "Extracting" or "Moving"
                    ? DownloadLogic.ReadDownloadState(finished.Status) : DownloadStateType.PostProcessing) } };
            await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await ctx.UpdateDownloadProgressAsync(new DownloadProgressData(JsonSerializer.Serialize(state)), ct);
                return true;
            }, CancellationToken);
        }

        private async Task ImportAsync(DownloadData download, AcquisitionConnectionData connection, string? storagePath)
        {
            await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await ctx.SetDownloadStageAsync(new DownloadOperationParameters(download.OperationId), DownloadStateType.Completed, ct);
                return true;
            }, CancellationToken);
            // Only mapped client folders are read; otherwise the download waits for the Owner.
            if (storagePath is null || connection.RemotePath is null || connection.LocalPath is null && connection.DownloadStorageMountId is null
                || ImportPlacementLogic.MapRemotePath(storagePath, connection.RemotePath) is not { } relative)
            {
                await _import.AttentionAsync(Context, download.OperationId, "import_path_unmapped", null, CancellationToken);
                return;
            }

            // Read the job below the mapped folder without following links.
            IReadOnlyList<StorageFile> files;
            IReadOnlyList<StorageFile>? allSourceFiles = null;
            StorageFiles source;
            string sourceDirectory;
            long? sourceMountId = null;
            string? sourceRoot = null;
            var state = new StorageScanState();
            try
            {
                var prefix = "";
                if (connection.DownloadStorageMountId is { } storageMountId)
                {
                    var mount = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadStorageMountAsync(storageMountId, ct), CancellationToken);
                    source = _storage.Open(mount);
                    sourceMountId = storageMountId;
                    prefix = connection.LocalPath ?? "";
                }
                else
                {
                    sourceRoot = StorageFileSystem.ResolveDirectory(connection.LocalPath!, "");
                    source = new LocalStorageFiles(sourceRoot);
                }

                var path = StoragePath.Combine(prefix, relative);
                var entry = await source.GetAsync(path, CancellationToken) ?? throw new NasMountException("storage_unavailable");
                if (!entry.IsDirectory)
                {
                    sourceDirectory = StoragePath.Parent(path);
                    files = [new StorageFile(entry.Name, entry.Length, entry.ModifiedAt)];
                }
                else
                {
                    sourceDirectory = path;
                    var found = new List<StorageFile>();
                    await foreach (var file in source.EnumerateFilesAsync(path, null, state, CancellationToken))
                    {
                        found.Add(file);
                    }

                    allSourceFiles = found;
                    var extensions = LibraryFileTypes.GetImportExtensions(download.MediaTypeId, download.MediaSubtypeId);
                    files = extensions is null ? found : found.Where(file => StoragePath.HasExtension(file.RelativePath, extensions)).ToArray();
                }
            }
            catch (Exception exception) when (exception is NasMountException or IOException or UnauthorizedAccessException)
            {
                await _import.AttentionAsync(Context, download.OperationId, "import_source_unavailable", null, CancellationToken);
                return;
            }

            await _import.PlaceAsync(Context, download, source, new ImportSourceRef(sourceMountId, sourceRoot, sourceDirectory), files, state.IsComplete, CancellationToken, allSourceFiles);
        }


    }

    public sealed class RunDirectDownloadJobV1 : SystemService<DownloadJobParametersV1, NoData>
    {
        private static readonly TimeSpan InterruptedRetry = TimeSpan.FromMinutes(30);

        // A download that brings no new byte for this long ends as interrupted instead of holding its slot and the cycle.
        internal static TimeSpan StallLimit { get; set; } = TimeSpan.FromMinutes(15);
        private readonly DirectSources _direct;
        private readonly DownloadImport _import;
        private readonly DownloadStorage _downloads;
        private readonly TimeProvider _time;

        internal RunDirectDownloadJobV1(DirectSources direct, DownloadImport import, DownloadStorage downloads, TimeProvider time)
        {
            _direct = direct;
            _import = import;
            _downloads = downloads;
            _time = time;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(DownloadJobParametersV1 parameters) => ModuleRequirement.All("Acquisition");
        protected override ServicePermission GetPermission(DownloadJobParametersV1 parameters, Type resultType) => new("system.acquisition");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var active = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadActiveDownloadsAsync(ct, Parameters.OperationId), CancellationToken);
            if (active.SingleOrDefault() is not { } download || download.IsPaused) return new UpdateResult(false);
            var connection = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadAcquisitionConnectionAsync(download.AcquisitionConnectionId, ct), CancellationToken);
            if (!DirectSources.IsDirect(connection.AcquisitionConnectionTypeId)) return new UpdateResult(false);
            DownloadStoragePaths paths;
            try
            {
                paths = await _downloads.OpenAsync(Context, DownloadStorageArea.Direct, CancellationToken);
            }
            catch (ServiceUnavailableException exception)
            {
                await _import.AttentionAsync(Context, download.OperationId, exception.Code, null, CancellationToken);
                return new UpdateResult(false);
            }

            using var lease = paths.TryStartJob(download.OperationId);
            if (lease is null) return new UpdateResult(false);
            await DownloadDirectAsync(download, connection, paths);
            return new UpdateResult(true);
        }

        // Jularr downloads direct-source books itself into staging, then imports them like any other job.
        private async Task DownloadDirectAsync(DownloadData download, AcquisitionConnectionData connection, DownloadStoragePaths paths)
        {
            var staging = paths.Incomplete(download.OperationId, download.MediaTypeId, download.MediaSubtypeId);
            var name = "book." + DirectSources.Format(download.ExternalId ?? "");
            var path = Path.Combine(staging, name);
            if (!paths.IsComplete(download.OperationId, download.MediaTypeId, download.MediaSubtypeId) && !File.Exists(path))
            {
                // Narō downloads in passes that report no bytes; every other source is watched for a stall.
                using var stall = new CancellationTokenSource(Timeout.InfiniteTimeSpan, _time);
                using var downloading = connection.AcquisitionConnectionTypeId == AcquisitionConnectionType.Narou
                    ? CancellationTokenSource.CreateLinkedTokenSource(CancellationToken)
                    : CancellationTokenSource.CreateLinkedTokenSource(CancellationToken, stall.Token);
                try
                {
                    await paths.PrepareIncompleteAsync(download.OperationId, CancellationToken, download.MediaTypeId, download.MediaSubtypeId);
                    await Context.ExecuteBatchAsync(async (ctx, ct) =>
                    {
                        await ctx.SetDownloadStageAsync(new DownloadOperationParameters(download.OperationId), DownloadStateType.Resolving, ct);
                        return true;
                    }, CancellationToken);
                    File.Delete(path + ".part");
                    var elapsed = global::System.Diagnostics.Stopwatch.StartNew();
                    var lastDone = 0L;
                    stall.CancelAfter(StallLimit);
                    async Task ReportAsync(long done, long? size)
                    {
                        if (done != lastDone)
                        {
                            lastDone = done;
                            stall.CancelAfter(StallLimit);
                        }

                        var remaining = size is { } total ? (long?)Math.Max(0, total - done) : null;
                        var speed = done / Math.Max(0.001, elapsed.Elapsed.TotalSeconds);
                        var progress = new[] { new { download.OperationId, SizeBytes = size, RemainingBytes = remaining,
                            ProgressPercent = size > 0 ? (int?)Math.Clamp(done * 100 / size.Value, 0, 99) : null,
                            EtaSeconds = speed > 0 && remaining > 0 ? (int?)Math.Min(int.MaxValue, Math.Ceiling(remaining.Value / speed)) : null,
                            DownloadStateTypeId = (byte)DownloadStateType.Downloading } };
                        await Context.ExecuteBatchAsync(async (ctx, ct) =>
                        {
                            await ctx.UpdateDownloadProgressAsync(new DownloadProgressData(JsonSerializer.Serialize(progress)), ct);
                            return true;
                        }, CancellationToken);
                    }
                    if (await _direct.DownloadAsync(Context, connection, download, path + ".part", paths, downloading.Token, ReportAsync) is { } pass)
                    {
                        // A pass kept its part; the next job continues where it ended.
                        var progress = new[]
                        {
                            new
                            {
                                download.OperationId, ProgressPercent = pass.Total > 0 ? (short?)Math.Min(99, pass.Done * 100 / pass.Total) : null, SizeBytes = (long?)null,
                                RemainingBytes = (long?)null, EtaSeconds = (int?)null, DownloadStateTypeId = (byte)DownloadStateType.Downloading
                            }
                        };
                        await Context.ExecuteBatchAsync(async (ctx, ct) =>
                        {
                            await ctx.UpdateDownloadProgressAsync(new DownloadProgressData(JsonSerializer.Serialize(progress)), ct);
                            return true;
                        }, CancellationToken);
                        return;
                    }

                    // A file of an earlier attempt is replaced; it never stays beside the new one.
                    await Context.ExecuteBatchAsync(async (ctx, ct) =>
                    {
                        await ctx.SetDownloadHintAsync(new DownloadHintData(download.OperationId, null), ct);
                        return true;
                    }, CancellationToken);
                    File.Delete(path);
                    File.Move(path + ".part", path);
                }
                catch (DirectSourceWaitException wait)
                {
                    // The source's own countdown runs between jobs, so waiting never holds a download slot.
                    var eta = Math.Max(1, (int)Math.Ceiling(wait.Wait.TotalSeconds));
                    await Context.ExecuteBatchAsync(async (ctx, ct) =>
                    {
                        await ctx.SetDownloadWaitAsync(new DownloadWaitData(download.OperationId, _time.GetUtcNow().UtcDateTime + wait.Wait, eta), ct);
                        // Every wait names its own reason, or clears the last one.
                        await ctx.SetDownloadHintAsync(new DownloadHintData(download.OperationId, wait.ReasonKey), ct);
                        return true;
                    }, CancellationToken);
                    return;
                }
                catch (DirectSourceException exception) when (exception.ErrorKey is "source_gate" or DirectSources.ManualLinkKey)
                {
                    // A login or challenge waits for a person; nothing is bypassed.
                    await _import.AttentionAsync(Context, download.OperationId, exception.ErrorKey, exception.ManualUrl?.ToString(), CancellationToken);
                    return;
                }
                catch (ServiceUnavailableException exception)
                {
                    await _import.AttentionAsync(Context, download.OperationId, exception.Code, null, CancellationToken);
                    return;
                }
                catch (Exception exception) when (exception is NasMountException or IOException or UnauthorizedAccessException)
                {
                    await _import.AttentionAsync(Context, download.OperationId, "download_storage_unavailable", null, CancellationToken);
                    return;
                }
                catch (Exception exception) when (exception is DirectSourceException
                    || exception is OperationCanceledException && stall.IsCancellationRequested && !CancellationToken.IsCancellationRequested)
                {
                    File.Delete(path + ".part");
                    // What the failed attempt left behind goes; the next one starts clean. A web page in place of the file is the release's fault,
                    // so the search takes another one; a stall or an unavailable source may be retried.
                    paths.RemoveCompleted(download.OperationId);
                    var releaseFault = exception is DirectSourceException { ErrorKey: DirectSources.NotAFileKey };
                    var now = _time.GetUtcNow().UtcDateTime;
                    await _import.FailAsync(Context, download.OperationId, releaseFault ? DownloadLogic.NotAFileReasonKey : DownloadLogic.InterruptedReasonKey,
                        releaseFault ? now : now + InterruptedRetry, CancellationToken);
                    return;
                }
            }

            try
            {
                await Context.ExecuteBatchAsync(async (ctx, ct) =>
                {
                    await ctx.SetDownloadStageAsync(new DownloadOperationParameters(download.OperationId), DownloadStateType.Moving, ct);
                    return true;
                }, CancellationToken);
                var complete = await paths.CompleteAsync(download.OperationId, staging, LibraryFileTypes.GetImportExtensions(download.MediaTypeId, download.MediaSubtypeId), CancellationToken, download.MediaTypeId, download.MediaSubtypeId);
                var file = new FileInfo(Path.Combine(complete, name));
                await _import.PlaceAsync(Context, download, new LocalStorageFiles(complete), new ImportSourceRef(null, complete, ""), [new StorageFile(name, file.Length, file.LastWriteTimeUtc)], true, CancellationToken);
            }
            catch (ServiceUnavailableException exception)
            {
                await _import.AttentionAsync(Context, download.OperationId, exception.Code, null, CancellationToken);
                return;
            }
            catch (Exception exception) when (exception is NasMountException or IOException or UnauthorizedAccessException)
            {
                await _import.AttentionAsync(Context, download.OperationId, "download_storage_unavailable", null, CancellationToken);
                return;
            }

            // Preserve files awaiting review; terminal success and failure no longer need staging.
            var terminal = await Context.ExecuteBatchAsync((ctx, ct) => ctx.IsDownloadTerminalAsync(new DownloadOperationParameters(download.OperationId), ct), CancellationToken);
            if (terminal)
            {
                paths.RemoveCompleted(download.OperationId);
            }
        }
    }
}
