using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Media;
using Jularr.Integrations.Logic.Storage;
using Microsoft.Extensions.Logging;

namespace Jularr.Backend.Service.Core
{
    // The pictures beside an audiobook's parts as they were last seen, kept in memory beside the cover cache: its folder is listed once a day at most, so a sleeping
    // storage is left alone in between. After a restart it is looked at once more. No candidate is remembered like a candidate.
    internal sealed class BesideCoverLooks(CoverStore covers, ILogger<BesideCoverLooks> logger)
    {
        private readonly ConcurrentDictionary<string, Look> _looks = new(StringComparer.Ordinal);

        // Tests shorten it.
        internal TimeSpan LookTime { get; set; } = TimeSpan.FromDays(1);

        // The picture for the audiobook named by key; none when there is none beside its parts. The storage is opened only for a first look, or for a picture the
        // cache no longer holds. A look that is a day old is answered as it is and renewed behind the answer, for nothing tells a sleeping storage from an awake one.
        public async Task<ExternalCoverFile?> ReadAsync(string key, Func<StorageFiles> open, string rootPath, string relativePath, int? width, CoverFormats accepts, CoverFormat format,
            bool keeps, CancellationToken ct)
        {
            if (!_looks.TryGetValue(key, out var look))
            {
                var first = new Look(DateTime.UtcNow, await BesidePictures.FindAsync(open(), rootPath, relativePath, ct));
                var found = await ReadAsync(key, first.Pictures, open, width, accepts, format, keeps, ct);
                _looks[key] = first;
                return found;
            }

            // Marked as looked at before the look, so one request starts it.
            if (DateTime.UtcNow - look.At >= LookTime && _looks.TryUpdate(key, look with { At = DateTime.UtcNow }, look))
            {
                _ = Task.Run(() => RenewAsync(key, look.Pictures, open, rootPath, relativePath, format, keeps), CancellationToken.None);
            }

            return await ReadAsync(key, look.Pictures, open, width, accepts, format, keeps, ct);
        }

        private async Task<ExternalCoverFile?> ReadAsync(string key, IReadOnlyList<BesidePicture> pictures, Func<StorageFiles> open, int? width, CoverFormats accepts, CoverFormat format,
            bool keeps, CancellationToken ct)
        {
            if (pictures.Count == 0)
            {
                return null;
            }

            // Named by the pictures, so a changed one is another entry and another ETag.
            var entry = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key + BesidePictures.Identity(pictures))))[..32];
            return await covers.ReadCachedAsync(entry, token => BesidePictures.ReadAsync(open(), pictures, token), width, accepts, format, keeps, ct);
        }

        // The new picture is in the cache before it is answered; a storage that cannot be read keeps the last look for another day.
        private async Task RenewAsync(string key, IReadOnlyList<BesidePicture> seen, Func<StorageFiles> open, string rootPath, string relativePath, CoverFormat format, bool keeps)
        {
            try
            {
                var pictures = await BesidePictures.FindAsync(open(), rootPath, relativePath, CancellationToken.None);
                if (BesidePictures.Identity(pictures) == BesidePictures.Identity(seen))
                {
                    return;
                }

                await ReadAsync(key, pictures, open, null, CoverFormats.None, format, keeps, CancellationToken.None);
                _looks[key] = new Look(DateTime.UtcNow, pictures);
            }
            catch (Exception exception)
            {
                // Nobody awaits this look, so nothing else would say it failed.
                logger.LogInformation("The pictures beside an audiobook could not be looked at: {Reason}", exception.Message);
            }
        }

        private sealed record Look(DateTime At, IReadOnlyList<BesidePicture> Pictures);
    }
}
