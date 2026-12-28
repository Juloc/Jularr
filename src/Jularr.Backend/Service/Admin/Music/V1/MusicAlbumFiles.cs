using Jularr.Backend.Data.Admin.Music.V1;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Storage;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Media;
using Jularr.Integrations.Data.Nas;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Storage;

namespace Jularr.Backend.Service.Admin.Music.V1
{
    // What an album's files say about themselves and how good they are.
    internal static class MusicAlbumFiles
    {
        public static async Task<MusicAlbumHeadData> ReadHeadAsync(LogicContext context, long workId, CancellationToken ct)
        {
            var head = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadMusicAlbumHeadAsync(new WorkIdData(workId), token), ct, mode: SqlAccessMode.ReadOnly);
            return head?.ReleaseGroupId is null ? throw new KeyNotFoundException("MusicBrainz does not know this album.") : head;
        }

        // A claim per file id from the tags of the album's files that are asked for, read outside any transaction. A library that cannot be reached leaves the path to say
        // what it can. The path starts with the library's id.
        public static async Task<IReadOnlyDictionary<long, MusicFileClaim>> ReadClaimsAsync(LogicContext context, StorageAccess storage, long workId, Func<MusicAlbumFileData, bool> isAsked,
            CancellationToken ct)
        {
            var files = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadMusicAlbumFilesAsync(new WorkIdData(workId), token), ct, mode: SqlAccessMode.ReadOnly);
            var claims = new Dictionary<long, MusicFileClaim>();
            foreach (var group in files.Where(isAsked).GroupBy(file => file.LibraryRootId))
            {
                var (root, connection) = await OpenAsync(context, storage, group.Key, ct);
                foreach (var file in group)
                {
                    var tags = connection is null ? null : await ReadTagsAsync(connection, StoragePath.Combine(root!, file.RelativePath), ct);
                    claims[file.Id] = Claim(file, tags);
                }
            }

            return claims;
        }

        // The album as the administrator sees it, read in the caller's transaction.
        public static async Task<MusicAlbumAdminV1> ReadAlbumAsync(LogicContext context, long workId, IReadOnlyDictionary<long, MusicFileClaim> claims, CancellationToken ct)
        {
            var work = new WorkIdData(workId);
            var head = await context.ReadMusicAlbumHeadAsync(work, ct) ?? throw new KeyNotFoundException("This album does not exist.");
            var units = await context.ReadMusicUnitsAsync(work, ct);
            var files = await context.ReadMusicAlbumFilesAsync(work, ct);
            var songs = units.Select(Song).ToArray();
            var positions = MusicTrackMatching.Positions(songs);
            var unitIds = units.Select(unit => unit.Id).ToHashSet();

            // A song shows its best file.
            var current = files.Where(file => file.WorkUnitId is not null).GroupBy(file => file.WorkUnitId!.Value)
                .ToDictionary(group => group.Key, group => group.Aggregate((best, file) => IsBetter(file, best) ? file : best));
            var looseFiles = files.Where(file => file.WorkUnitId is not { } unit || !unitIds.Contains(unit)).Select(file =>
            {
                var claim = claims.GetValueOrDefault(file.Id) ?? Claim(file, null);
                var match = MusicTrackMatching.Match(songs, [claim], sharesSongs: false);
                var unit = match.TryGetValue(claim.Path, out var number) ? units.First(entry => entry.Number == number) : null;
                var isBetter = unit is not null && current.TryGetValue(unit.Id, out var there) && IsBetter(file, there);
                return new MusicLooseFileV1(Describe(file, claim.DurationMs), unit?.Id, isBetter);
            }).ToArray();

            var list = units.OrderBy(unit => positions[unit.Number].Disc).ThenBy(unit => unit.Number).Select(unit => new MusicAlbumSongV1(unit.Id, positions[unit.Number].Disc,
                positions[unit.Number].Track, unit.Title, unit.DurationMs, unit.Number <= MusicEditionLogic.LeftOverNumber,
                current.TryGetValue(unit.Id, out var file) ? Describe(file) : null)).ToArray();
            var edition = list.Where(song => song.IsInEdition).ToArray();
            return new MusicAlbumAdminV1(workId, head.Title, head.Artists, head.Year, head.ReleaseGroupId, head.ReleaseId, edition.Length, edition.Count(song => song.File is not null),
                files.Sum(file => file.SizeBytes), list, looseFiles);
        }

        // Loose files Jularr placed itself go to the songs without a file that they name; what a person assigned stays. Returns how many moved.
        public static async Task<int> BindLooseFilesAsync(this LogicContext context, WorkIdData work, IReadOnlyDictionary<long, MusicFileClaim> claims, CancellationToken ct)
        {
            var units = (await context.ReadMusicUnitsAsync(work, ct)).Where(unit => unit.Number <= MusicEditionLogic.LeftOverNumber).ToArray();
            var files = await context.ReadMusicAlbumFilesAsync(work, ct);
            var loose = files.Where(file => file.WorkUnitId is null && file.IsFree).ToDictionary(file => file.Id, file => claims.GetValueOrDefault(file.Id) ?? Claim(file, null));
            var match = MusicTrackMatching.Match([.. units.Select(Song)], [.. loose.Values], sharesSongs: true);
            var taken = files.Where(file => file.WorkUnitId is not null).Select(file => file.WorkUnitId!.Value).ToHashSet();
            var open = units.Where(unit => !taken.Contains(unit.Id)).Select(unit => unit.Number).ToHashSet();
            var bound = 0;
            foreach (var (id, claim) in loose)
            {
                if (match.TryGetValue(claim.Path, out var number) && open.Contains(number))
                {
                    await context.UnassignStoredFileAsync(new StoredFileParameters(id), ct);
                    await context.AssignStoredFileAsync(new StoredFileAssignmentData(id, work.Id, null, WorkUnitType.Track, number, null, null, false), ct);
                    bound++;
                }
            }

            return bound;
        }

        private static MusicFileClaim Claim(MusicAlbumFileData file, AudioTags? tags) =>
            new(file.LibraryRootId + "/" + file.RelativePath, tags?.Disc, tags?.Track, tags?.Title, tags?.RecordingId, tags?.DurationMs);

        public static MusicSongData Song(MusicUnitData unit) => new(unit.Number, unit.Disc, unit.Title, unit.RecordingId, unit.DurationMs);

        public static MusicAlbumFileV1 Describe(MusicAlbumFileData file, long? durationMs = null) =>
            new(file.Id, file.RelativePath[(file.RelativePath.LastIndexOf('/') + 1)..], file.SizeBytes, file.DurationMs ?? durationMs, Quality(file), file.BitRate);

        // Lossless beats lossy, 24 bit beats 16; between two lossy files the clearly higher bit rate wins.
        public static bool IsBetter(MusicAlbumFileData file, MusicAlbumFileData current)
        {
            var (mine, theirs) = (Rank(Quality(file)), Rank(Quality(current)));
            return mine != theirs ? mine > theirs : mine == 1 && Rate(file) > Rate(current) * 1.05;
        }

        private static int Rank(string quality) => quality switch
        {
            "FLAC-24" => 3,
            "FLAC" or "ALAC" or "WAV" => 2,
            "AUDIO" => 0,
            _ => 1
        };

        private static double Rate(MusicAlbumFileData file) => file.BitRate ?? (file.DurationMs is > 0 ? file.SizeBytes * 8000d / file.DurationMs.Value : 0);

        private static string Quality(MusicAlbumFileData file) =>
            file.QualityKey ?? (Path.GetExtension(file.RelativePath).TrimStart('.').ToUpperInvariant() is { Length: > 0 } extension ? extension == "M4A" ? "AAC" : extension : "AUDIO");

        private static async Task<(string? Root, StorageFiles? Files)> OpenAsync(LogicContext context, StorageAccess storage, long libraryRootId, CancellationToken ct)
        {
            var root = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadLibraryRootLocationAsync(new LibraryRootParameters(libraryRootId), token), ct, mode: SqlAccessMode.ReadOnly);
            if (root is null)
            {
                return default;
            }

            try
            {
                var mount = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadStorageMountAsync(root.StorageMountId, token), ct, mode: SqlAccessMode.ReadOnly);
                return (root.RelativePath, storage.Open(mount));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NasMountException)
            {
                return default;
            }
        }

        private static async Task<AudioTags?> ReadTagsAsync(StorageFiles storage, string path, CancellationToken ct)
        {
            try
            {
                await using var stream = await storage.OpenReadAsync(path, ct);
                return await Task.Run(() => AudioTagReader.Read(StoragePath.Name(path), stream), ct);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NasMountException)
            {
                return null;
            }
        }
    }
}
