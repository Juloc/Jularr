using System.IO.Compression;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.Logic.Reading;
using Jularr.Backend.Data.System.Media.V1;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Reading;
using Jularr.Backend.Logic.Storage;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Nas;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Storage;
using Microsoft.Extensions.Caching.Memory;

namespace Jularr.Backend.Service.System.Media.V1
{
    // Fetches the covers still named by a provider (titles that existed before covers were kept, a provider that was down) and the season and episode images.
    // A round walks a bounded window of the provider addresses from where the last round stopped and fetches up to twenty of them; true until the walk has
    // been through all of them, so no statement grows with the addresses that failed today and the pass still sees every one.
    public sealed class StoreCoversV1 : SystemService<CoverParametersV1, NoData>
    {
        private const int PassSize = 20;
        internal const int Window = 1000;
        private readonly CoverStore _covers;
        private readonly CoverSweep _sweep;

        internal StoreCoversV1(CoverStore covers, CoverSweep sweep)
        {
            _covers = covers;
            _sweep = sweep;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(CoverParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(CoverParametersV1 parameters, Type resultType) => new("system.media");

        protected override async Task<IServiceOutput> OnExecute()
        {
            if (!_covers.IsEnabled)
            {
                return new UpdateResult(false);
            }

            var targets = new List<WorkCoverTargetData>();
            var (isUnits, after) = _sweep.Position;
            var scanned = 0;
            var isThrough = false;
            while (targets.Count < PassSize && scanned < Window)
            {
                var window = new WorkCoverWindowData(after, Window - scanned);
                var units = isUnits;
                var candidates = await Context.ExecuteBatchAsync((ctx, ct) => units ? ctx.ReadCoverUnitWindowAsync(window, ct) : ctx.ReadCoverFactWindowAsync(window, ct), CancellationToken);
                var taken = 0;
                foreach (var candidate in candidates)
                {
                    taken++;
                    after = candidate.CandidateId;
                    if (candidate.PendingUrl is { } url)
                    {
                        targets.Add(new WorkCoverTargetData(candidate.WorkId, candidate.CoverKindId, candidate.WorkUnitId, url));
                        if (targets.Count == PassSize) break;
                    }
                }

                scanned += taken;
                if (taken < candidates.Count || candidates.Count == window.Window)
                {
                    continue;
                }

                // This kind is walked through: the images of the units follow, after them the walk is done and begins again with the next pass.
                after = 0;
                if (!isUnits)
                {
                    isUnits = true;
                    continue;
                }

                isUnits = false;
                isThrough = true;
                break;
            }

            // Kept before the fetches, so a round that fails goes on after its window and the address is tried again on the next walk.
            _sweep.Position = (isUnits, after);
            if (targets.Count > 0)
            {
                await _covers.StoreAsync(Context, targets, CancellationToken);
            }

            return new UpdateResult(!isThrough);
        }
    }

    // Makes the images Discover shows first ready before anybody opens it: fetched, in the Owner's format and as WebP for browsers that do not take that. A few per pass; true while more are
    // waiting. An image that cannot be made ready rests a day. With a small cache, or without the tools, images are made when they are asked for, as before.
    public sealed class PrepareDiscoverCoversV1 : SystemService<CoverParametersV1, NoData>
    {
        private const int PassSize = 10;
        internal const int MinimumMegabytes = 200;
        private readonly CoverStore _covers;
        private readonly IMemoryCache _failed;

        internal PrepareDiscoverCoversV1(CoverStore covers, IMemoryCache failed)
        {
            _covers = covers;
            _failed = failed;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(CoverParametersV1 parameters) => ModuleRequirement.All("Library", "DiscoverCache");
        protected override ServicePermission GetPermission(CoverParametersV1 parameters, Type resultType) => new("system.media");

        protected override async Task<IServiceOutput> OnExecute()
        {
            if (!_covers.IsEnabled || !_covers.CanScale)
            {
                return new UpdateResult(false);
            }

            var (settings, images) = await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                var chosen = await ctx.ReadCoverCacheSettingsAsync(ct);
                return (chosen, chosen.MaximumMegabytes < MinimumMegabytes ? [] : await ctx.ReadDiscoverImagesAsync(ct));
            }, CancellationToken, SqlAccessMode.ReadOnly);
            var made = 0;
            foreach (var image in images)
            {
                var key = "covers.unprepared." + image.Width + "." + image.Url;
                if (_failed.TryGetValue(key, out _))
                {
                    continue;
                }

                try
                {
                    if (await _covers.PrepareExternalAsync(image.Url, image.Width, settings.FormatId, CancellationToken) && ++made == PassSize)
                    {
                        return new UpdateResult(true);
                    }
                }
                catch (Exception exception) when (exception is KeyNotFoundException or IOException or UnauthorizedAccessException)
                {
                    _failed.Set(key, true, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(1), Size = 1 });
                }
            }

            return new UpdateResult(false);
        }
    }

    // Gives the books of the library that no provider knows a cover from their own file: the cover of an EPUB, the first page of a comic archive. A few books per pass; true while more are
    // waiting. A book without one, or whose storage is offline, rests a week; a provider that names a poster for it later replaces this one.
    public sealed class StoreBookFileCoversV1 : SystemService<CoverParametersV1, NoData>
    {
        private const int PassSize = 5;
        private readonly CoverStore _covers;
        private readonly StorageAccess _storage;

        internal StoreBookFileCoversV1(CoverStore covers, StorageAccess storage)
        {
            _covers = covers;
            _storage = storage;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(CoverParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(CoverParametersV1 parameters, Type resultType) => new("system.media");

        protected override async Task<IServiceOutput> OnExecute()
        {
            if (!_covers.IsEnabled)
            {
                return new UpdateResult(false);
            }

            var books = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadFileCoverTargetsAsync(new WorkCoverQueryData(null, PassSize), ct), CancellationToken);
            foreach (var book in books)
            {
                (byte[] Bytes, string ContentType)? cover = null;
                try
                {
                    cover = await ReadCoverAsync(book);
                }
                catch (Exception exception) when (exception is NasMountException or IOException or UnauthorizedAccessException or InvalidDataException or ServiceUnavailableException)
                {
                    // A file that cannot be read now is tried again in a week.
                }

                if (cover is { } found)
                {
                    await _covers.StoreFileAsync(Context, book.WorkId, found.Bytes, found.ContentType, CancellationToken);
                }
                else
                {
                    await Context.ExecuteBatchAsync(async (ctx, ct) =>
                    {
                        await ctx.SaveWorkCoverFailureAsync(new WorkCoverTargetData(book.WorkId, CoverKind.Poster, null, CoverStore.FileSource), ct);
                        return true;
                    }, CancellationToken);
                }
            }

            return new UpdateResult(books.Count == PassSize);
        }

        private async Task<(byte[] Bytes, string ContentType)?> ReadCoverAsync(ReadingSourceData book)
        {
            var mount = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadStorageMountAsync(book.StorageMountId, ct), CancellationToken);
            await using var file = await _storage.Open(mount).OpenReadAsync(StoragePath.Combine(book.RootRelativePath, book.RelativePath), CancellationToken);
            using var archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
            return book.RelativePath.EndsWith(".epub", StringComparison.OrdinalIgnoreCase) ? BookCoverLogic.FromEpub(archive) : BookCoverLogic.FromComic(archive);
        }
    }

    // Gives the albums of the library that no provider has a cover for (the Cover Art Archive has none for many release groups) the picture their own audio files carry (ID3 APIC, a FLAC picture,
    // MP4 covr), else a picture beside them. A few albums per pass; true while more are waiting. The picture is kept like a downloaded one and becomes the album's poster, so the bar, the now-playing screen and the lock
    // screen show it; an album without one, or whose storage is offline, rests a week. A provider that names a poster later replaces it.
    public sealed class StoreAlbumFileCoversV1 : SystemService<CoverParametersV1, NoData>
    {
        private const int PassSize = 5;
        private readonly CoverStore _covers;
        private readonly StorageAccess _storage;

        internal StoreAlbumFileCoversV1(CoverStore covers, StorageAccess storage)
        {
            _covers = covers;
            _storage = storage;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(CoverParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(CoverParametersV1 parameters, Type resultType) => new("system.media");

        protected override async Task<IServiceOutput> OnExecute()
        {
            if (!_covers.IsEnabled)
            {
                return new UpdateResult(false);
            }

            var albums = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadAlbumFileCoverTargetsAsync(new WorkCoverQueryData(null, PassSize), ct), CancellationToken);
            foreach (var album in albums)
            {
                (byte[] Bytes, string ContentType)? cover = null;
                try
                {
                    cover = await ReadCoverAsync(album);
                }
                catch (Exception exception) when (exception is NasMountException or IOException or UnauthorizedAccessException or ServiceUnavailableException)
                {
                    // A file that cannot be read now is tried again in a week.
                }

                if (cover is { } found)
                {
                    await _covers.StoreFileAsync(Context, album.WorkId, found.Bytes, found.ContentType, CancellationToken);
                }
                else
                {
                    await Context.ExecuteBatchAsync(async (ctx, ct) =>
                    {
                        await ctx.SaveAlbumFileCoverTriedAsync(new WorkCoverTargetData(album.WorkId, CoverKind.Poster, null, CoverStore.FileSource), ct);
                        return true;
                    }, CancellationToken);
                }
            }

            return new UpdateResult(albums.Count == PassSize);
        }

        // The picture of the album's first track (the tracks of one album carry the same one), else the picture beside the tracks.
        private async Task<(byte[] Bytes, string ContentType)?> ReadCoverAsync(ReadingSourceData album)
        {
            var mount = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadStorageMountAsync(album.StorageMountId, ct), CancellationToken);
            var path = StoragePath.Combine(album.RootRelativePath, album.RelativePath);
            var files = _storage.Open(mount);
            await using (var file = await files.OpenReadAsync(path, CancellationToken))
            {
                if (await Task.Run(() => AudioTagReader.ReadCover(StoragePath.Name(path), file), CancellationToken) is { } embedded)
                {
                    return embedded;
                }
            }

            return await BesidePictures.ReadAsync(files, await BesidePictures.FindAsync(files, album.RootRelativePath, album.RelativePath, CancellationToken), CancellationToken);
        }
    }

    // Brings the widths of stored covers, then of the cached images of other titles, into the one format the Owner chose; true while more are waiting. A pass is a few images, paced by its worker.
    public sealed class ConvertCoversV1 : SystemService<CoverParametersV1, NoData>
    {
        private const int PassSize = 5;
        private readonly CoverStore _covers;

        internal ConvertCoversV1(CoverStore covers)
        {
            _covers = covers;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(CoverParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(CoverParametersV1 parameters, Type resultType) => new("system.media");

        protected override async Task<IServiceOutput> OnExecute()
        {
            // Without a folder or ffmpeg there is nothing to make widths with.
            if (!_covers.IsEnabled || !_covers.CanScale)
            {
                return new UpdateResult(false);
            }

            var format = _covers.EffectiveFormat((await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadCoverCacheSettingsAsync(ct), CancellationToken)).FormatId);
            var covers = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadCoversToConvertAsync(new WorkCoverConvertQueryData(format, PassSize), ct), CancellationToken);
            foreach (var cover in covers)
            {
                // A cover that cannot be converted keeps the files it has; it is not tried again until the format changes.
                await _covers.ConvertAsync(cover, format, CancellationToken);
                await Context.ExecuteBatchAsync(async (ctx, ct) =>
                {
                    await ctx.SaveWorkCoverFormatAsync(new WorkCoverFormatData(cover, format), ct);
                    return true;
                }, CancellationToken);
            }

            if (covers.Count == PassSize)
            {
                return new UpdateResult(true);
            }

            return new UpdateResult(await _covers.ConvertExternalAsync(format, PassSize - covers.Count, CancellationToken) > 0);
        }
    }

    // Removes cover files no stored cover refers to, such as those of deleted Works, and the cached images of titles that are not Works nobody uses any more.
    public sealed class CleanCoversV1 : SystemService<CoverParametersV1, NoData>
    {
        private readonly CoverStore _covers;

        internal CleanCoversV1(CoverStore covers)
        {
            _covers = covers;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(CoverParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(CoverParametersV1 parameters, Type resultType) => new("system.media");

        protected override async Task<IServiceOutput> OnExecute()
        {
            // The cache of titles that are not Works keeps to the Owner's days and size.
            var settings = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadCoverCacheSettingsAsync(ct), CancellationToken);
            var trimmed = _covers.TrimExternal(settings.KeepDays, settings.MaximumMegabytes * 1024L * 1024L);
            return new UpdateResult(await _covers.SweepAsync(Context, CancellationToken) + trimmed > 0);
        }
    }
}
