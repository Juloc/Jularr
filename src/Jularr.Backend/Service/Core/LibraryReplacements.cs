using System.Text.Json;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Storage;
using Jularr.Integrations.Data.Nas;
using Jularr.Integrations.Logic.Storage;
using Microsoft.Extensions.Logging;

namespace Jularr.Backend.Service.Core
{
    // Earlier files of the same film, episode, track or volume leave the library: after an import when the new release is better,
    // or when an administrator keeps only one version. Several kept releases stay.
    internal sealed class LibraryReplacements
    {
        private readonly StorageAccess _storage;
        private readonly ILogger<LibraryReplacements> _logger;

        public LibraryReplacements(StorageAccess storage, ILogger<LibraryReplacements> logger)
        {
            _storage = storage;
            _logger = logger;
        }

        // After an import; without a profile nothing is known to be better. A new video's tracks are not read yet: it waits for ReplaceProbedAsync.
        public async Task ReplaceAsync(LogicContext context, IReadOnlyList<long> newMediaAssetIds, QualityProfile? profile, bool isFromCollection, CancellationToken ct)
        {
            if (newMediaAssetIds.Count == 0 || profile is null)
            {
                return;
            }

            if (profile.IsVideo)
            {
                await context.ExecuteBatchAsync(async (ctx, token) =>
                {
                    if (!(await ctx.ReadReplacementSettingsAsync(token)).KeepsReleases)
                    {
                        await ctx.AddPendingReplacementsAsync(new ReplacingAssetsData([.. newMediaAssetIds], false, isFromCollection), token);
                    }

                    return true;
                }, ct);
                return;
            }

            var (settings, files) = await context.ExecuteBatchAsync(async (ctx, token) =>
                (await ctx.ReadReplacementSettingsAsync(token), await ctx.ReadReplacedFilesAsync(new ReplacingAssetsData([.. newMediaAssetIds], false), token)), ct);
            if (!settings.KeepsReleases)
            {
                await RetireAsync(context, settings, files.Where(file => ReplacementLogic.IsBetter(profile, file)).ToArray(), ActivityEventType.Upgraded, null, ct);
            }
        }

        // After a scan has analysed a library: its waiting imports are compared once, by the profile and language chains of their wish and the household's languages. Only they are looked at.
        public async Task ReplaceProbedAsync(LogicContext context, long libraryRootId, CancellationToken ct)
        {
            var waiting = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadProbedReplacementsAsync(new LibraryRootIdData(libraryRootId), token), ct);
            if (waiting.Count == 0)
            {
                return;
            }

            var household = (await context.ExecuteBatchAsync((ctx, token) => ctx.ReadHouseholdLanguagesAsync(token), ct))
                .Select(person => (person.FirstLanguage!, person.SecondLanguage)).ToArray();
            foreach (var item in waiting)
            {
                var (settings, target, files) = await context.ExecuteBatchAsync(async (ctx, token) =>
                    (await ctx.ReadReplacementSettingsAsync(token), item.WantedItemId is { } wish ? await ctx.ReadWantedTargetAsync(wish, token) : null,
                        await ctx.ReadReplacedFilesAsync(new ReplacingAssetsData([item.MediaAssetId], false), token)), ct);
                if (!settings.KeepsReleases && target?.Definition is not null)
                {
                    var profile = AcquisitionSelectionLogic.ReadProfile(target);
                    var chains = AcquisitionSelectionLogic.Chains(target);
                    // With a pack, a present file only goes when everything about the one that came is known.
                    var replaced = files.Where(file => (!item.IsFromCollection || ReplacementLogic.IsFullyRead(file.NewTracks))
                        && ReplacementLogic.Replaces(profile, chains, household, file) && ReplacementLogic.MayTakeItsPlace(file));
                    await RetireAsync(context, settings, await InStorageAsync(context, replaced.ToArray(), ct), ActivityEventType.Upgraded, null, ct);
                    if (item.IsFromCollection)
                    {
                        await RetireNeedlessAsync(context, settings, item.MediaAssetId, file => ReplacementLogic.MakesNeedless(profile, chains, household, file), ct);
                    }
                }

                await context.ExecuteBatchAsync((ctx, token) => ctx.ForgetPendingReplacementAsync(new MediaAssetIdData(item.MediaAssetId), token), ct);
            }
        }

        // Of each episode only the best version stays: a video a pack brought goes when present versions that make it needless hold every episode of it. Never another file.
        private async Task RetireNeedlessAsync(LogicContext context, ReplacementSettingsData settings, long broughtAssetId, Func<ReplacedFileData, bool> makesNeedless, CancellationToken ct)
        {
            var beside = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadPresentBesideAsync(new MediaAssetIdData(broughtAssetId), token), ct);
            var needless = await InStorageAsync(context, [.. beside.Where(file => makesNeedless(file) && ReplacementLogic.MayTakeItsPlace(file))], ct);
            var units = await context.ExecuteBatchAsync((ctx, token) =>
                ctx.ReadAssetUnitsAsync(new ReplacingAssetsData([broughtAssetId, .. needless.Select(file => file.NewMediaAssetId).Distinct()], false), token), ct);
            var held = units.Where(unit => unit.MediaAssetId != broughtAssetId).Select(unit => unit.WorkUnitId).ToHashSet();
            if (needless.Count > 0 && units.Where(unit => unit.MediaAssetId == broughtAssetId).All(unit => held.Contains(unit.WorkUnitId)))
            {
                await RetireAsync(context, settings, needless, ActivityEventType.Upgraded, null, ct);
            }
        }

        // The files of which the one that takes their place is in the storage with its recorded size: one on a dead disk, deleted by hand or removed before the database
        // knew keeps the other. One look per version that would stay.
        private async Task<IReadOnlyList<ReplacedFileData>> InStorageAsync(LogicContext context, IReadOnlyList<ReplacedFileData> files, CancellationToken ct)
        {
            var open = Connections(context, ct);
            var there = new Dictionary<long, bool>();
            var verified = new List<ReplacedFileData>();
            foreach (var file in files)
            {
                if (!there.TryGetValue(file.NewMediaAssetId, out var isThere))
                {
                    there[file.NewMediaAssetId] = isThere = await IsInStorageAsync(open, file, ct);
                }

                if (isThere) verified.Add(file);
            }

            return verified;
        }

        private async Task<bool> IsInStorageAsync(Func<long, Task<StorageFiles>> open, ReplacedFileData file, CancellationToken ct)
        {
            var videos = ReplacementLogic.StayingVideos(file);
            try
            {
                foreach (var (storageMountId, path, sizeBytes) in videos)
                {
                    if (await (await open(storageMountId)).GetAsync(path, ct) is not { IsDirectory: false } entry || entry.Length != sizeBytes)
                    {
                        return false;
                    }
                }
            }
            catch (Exception exception) when (exception is NasMountException or IOException or UnauthorizedAccessException)
            {
                _logger.LogInformation(exception, "A file stays because the one that would take its place cannot be read.");
                return false;
            }

            return videos.Count > 0;
        }

        // The storage connections opened so far, by id.
        private Func<long, Task<StorageFiles>> Connections(LogicContext context, CancellationToken ct)
        {
            var connections = new Dictionary<long, StorageFiles>();
            return async storageMountId =>
            {
                if (!connections.TryGetValue(storageMountId, out var files))
                {
                    var mount = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadStorageMountAsync(storageMountId, token), ct);
                    connections[storageMountId] = files = _storage.Open(mount);
                }

                return files;
            };
        }

        // An administrator's choice: every other version of the same kind, edition and format goes, whatever its quality. False when the one to keep is not in the storage: nothing goes.
        public async Task<bool> KeepOnlyAsync(LogicContext context, long mediaAssetId, long accountId, CancellationToken ct)
        {
            var (settings, files) = await context.ExecuteBatchAsync(async (ctx, token) =>
                (await ctx.ReadReplacementSettingsAsync(token), await ctx.ReadReplacedFilesAsync(new ReplacingAssetsData([mediaAssetId], true), token)), ct);
            var there = await InStorageAsync(context, files, ct);
            await RetireAsync(context, settings, there, ActivityEventType.FileDeleted, accountId, ct);
            return files.Count == there.Count;
        }

        // An administrator deletes files: each goes as a replaced file does (deleted or recycled); the unit is missing again and its target is searched at once.
        // A file that cannot be removed stays and is counted as kept, with the most frequent reason. Subtitles beside a chosen media file go with it.
        // unmonitorsEmptied switches off every unit left without a file, whatever the setting says.
        public async Task<FilesDeleted> DeleteAsync(LogicContext context, IReadOnlyList<long> storedFileIds, long accountId, CancellationToken ct, bool unmonitorsEmptied = false)
        {
            var (settings, files) = await context.ExecuteBatchAsync(async (ctx, token) =>
                (await ctx.ReadReplacementSettingsAsync(token), await ctx.ReadDeletableFilesAsync(new DeletableFilesQueryData([.. storedFileIds]), token)), ct);
            var chosen = files.Where(file => file.IsMedia || storedFileIds.Contains(file.StoredFileId)).Select(file => file.StoredFileId).ToHashSet();
            var (gone, kept) = await MoveOutAsync(context, settings, files.Select(file => new FileToRetire(file.StoredFileId, null, file.StorageMountId, file.RootPath, file.RelativePath, file.IsMissing, file.SetAssetId)),
                (retired, token) => context.ExecuteBatchAsync(async (ctx, batch) =>
                {
                    if (chosen.Contains(retired.StoredFileId))
                    {
                        await ctx.RecordActivityAsync(new ActivityEventData(ActivityEventType.FileDeleted, storedFileId: retired.StoredFileId, accountId: accountId), batch);
                    }

                    await ctx.ForgetDeletedFilesAsync(new DeletedFilesData(JsonSerializer.Serialize(new[] { retired }), settings.UnmonitorsDeletedUnits || unmonitorsEmptied), batch);
                    return true;
                }, token), ct);

            return new FilesDeleted(gone.Count, kept.Count, FilesDeleted.MostFrequent(kept));
        }

        // A file that cannot be moved, on an unreachable library or with an unusable recycle folder, stays as a further version. The history names each file that went.
        private async Task RetireAsync(LogicContext context, ReplacementSettingsData settings, IReadOnlyList<ReplacedFileData> files, ActivityEventType eventType, long? accountId,
            CancellationToken ct)
        {
            await MoveOutAsync(context, settings, files.DistinctBy(file => file.StoredFileId)
                .Select(file => new FileToRetire(file.StoredFileId, file.NewMediaAssetId, file.StorageMountId, file.RootPath, file.RelativePath, false)),
                (retired, token) => context.ExecuteBatchAsync(async (ctx, batch) =>
                {
                    await ctx.RecordActivityAsync(new ActivityEventData(eventType, storedFileId: retired.StoredFileId, accountId: accountId), batch);
                    await ctx.RetireReplacedFilesAsync(new RetiredFilesData(JsonSerializer.Serialize(new[] { retired })), batch);
                    return true;
                }, token), ct);
        }

        // Deletes or recycles each file as configured; the files that went are returned, the others stay where they are and give their reason.
        // Each file that went is recorded at once and without the caller's cancellation: a cancelled call stops between two files.
        private async Task<(List<RetiredFile> Retired, List<FileKeptReason> Kept)> MoveOutAsync(LogicContext context, ReplacementSettingsData settings, IEnumerable<FileToRetire> files,
            Func<RetiredFile, CancellationToken, Task> record, CancellationToken ct)
        {
            var retired = new List<RetiredFile>();
            var kept = new List<FileKeptReason>();
            var open = Connections(context, ct);

            // Once a file of a game's set stays, its other files are left alone too.
            var keptSets = new Dictionary<long, FileKeptReason>();
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                if (file.SetAssetId is { } set && keptSets.TryGetValue(set, out var reason))
                {
                    kept.Add(reason);
                    continue;
                }

                RetiredFile? went = file.IsMissing ? new RetiredFile(file.StoredFileId, file.NewMediaAssetId, null, null, null) : null;
                var source = StoragePath.Combine(file.RootPath, file.RelativePath);
                try
                {
                    if (went is null)
                    {
                        var library = await open(file.StorageMountId);
                        if (await LibraryRecycleBin.IsGoneAsync(library, file.RootPath, source, ct))
                        {
                            went = new RetiredFile(file.StoredFileId, file.NewMediaAssetId, null, null, null);
                        }
                        else
                        {
                            var folder = await LibraryRecycleBin.FolderAsync(open, settings, file.StorageMountId, file.RootPath, ct);
                            var target = settings.RecycleModeId == RecycleMode.OwnFolder ? source : file.RelativePath;
                            var recycled = await LibraryRecycleBin.RecycleAsync(library, file.StorageMountId, source, folder, target, _logger, ct);
                            if (recycled.RelativePath is { } path)
                            {
                                went = new RetiredFile(file.StoredFileId, file.NewMediaAssetId, folder?.StorageMountId, folder?.FolderPath, path.Length == 0 ? null : path);
                            }
                            else
                            {
                                kept.Add(recycled.KeptReason ?? FileKeptReason.Other);
                                if (file.SetAssetId is { } stays) keptSets[stays] = kept[^1];
                            }
                        }
                    }
                }
                catch (Exception exception) when (exception is NasMountException or IOException or UnauthorizedAccessException)
                {
                    // The library or the recycle folder cannot be opened.
                    kept.Add(LibraryRecycleBin.Kept(_logger, source, exception));
                    if (file.SetAssetId is { } stays) keptSets[stays] = kept[^1];
                }

                if (went is not null)
                {
                    retired.Add(went);
                    await record(went, CancellationToken.None);
                }
            }

            return (retired, kept);
        }

        internal sealed record FilesDeleted(int Deleted, int Kept, FileKeptReason? KeptReason)
        {
            public static FileKeptReason? MostFrequent(IReadOnlyList<FileKeptReason> reasons) =>
                reasons.Count == 0 ? null : reasons.GroupBy(reason => reason).OrderByDescending(group => group.Count()).ThenBy(group => group.Key).First().Key;
        }

        private sealed record FileToRetire(long StoredFileId, long? NewMediaAssetId, long StorageMountId, string RootPath, string RelativePath, bool IsMissing, long? SetAssetId = null);

        private sealed record RetiredFile(long StoredFileId, long? NewMediaAssetId, long? StorageMountId, string? FolderPath, string? RecycledPath);
    }
}
