using Jularr.Backend.Data.Admin.Music.V1;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;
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
        // A claim per file id from its tags; a library that cannot be reached leaves the path to say what it can. The path starts with the library's id.
        public static async Task<IReadOnlyDictionary<long, MusicFileClaim>> ReadClaimsAsync(LogicContext context, StorageAccess storage, IReadOnlyList<MusicAlbumFileData> files,
            CancellationToken ct)
        {
            var claims = new Dictionary<long, MusicFileClaim>();
            foreach (var group in files.GroupBy(file => file.LibraryRootId))
            {
                var (root, connection) = await OpenAsync(context, storage, group.Key, ct);
                foreach (var file in group)
                {
                    var tags = connection is null ? null : await ReadTagsAsync(connection, StoragePath.Combine(root!, file.RelativePath), ct);
                    claims[file.Id] = new MusicFileClaim(group.Key + "/" + file.RelativePath, tags?.Disc, tags?.Track, tags?.Title, tags?.RecordingId, tags?.DurationMs);
                }
            }

            return claims;
        }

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
            var root = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadLibraryRootLocationAsync(new LibraryRootParameters(libraryRootId), token), ct);
            if (root is null)
            {
                return default;
            }

            try
            {
                var mount = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadStorageMountAsync(root.StorageMountId, token), ct);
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
