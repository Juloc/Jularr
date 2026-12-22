using Jularr.Backend.Data.Common;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Storage;
using Microsoft.Extensions.Options;

namespace Jularr.Backend.Service.User.Playback.V1
{
    // Subtitles as WebVTT: SubRip and WebVTT files directly, everything else once through FFmpeg into the playback cache. Styled (ASS) subtitles keep their ASS text.
    internal sealed class PlaybackSubtitles(MediaTranscoder transcoder, StorageAccess storage, IOptions<MediaOptions> options)
    {
        private const string PicturesExtension = ".mks";

        // Embedded subtitles read the whole media file; few conversions run at once.
        private static readonly SemaphoreSlim Conversions = new(2, 2);

        public bool CanConvert => transcoder.IsAvailable;

        public async Task<string> ReadAsync(StorageFiles files, string path, int? streamIndex, string cacheKey, bool styled, CancellationToken ct)
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (streamIndex is null && (await files.GetAsync(path, ct))?.Length > PlaybackTracks.MaximumSubtitleBytes)
            {
                throw new ServiceUnavailableException("playback_subtitle_unavailable");
            }

            if (styled && streamIndex is null)
            {
                await using var stream = await files.OpenReadAsync(path, ct);
                using var bytes = new MemoryStream();
                await stream.CopyToAsync(bytes, ct);
                return PlaybackTracks.Decode(bytes.ToArray());
            }

            if (streamIndex is null && extension is ".srt" or ".vtt")
            {
                await using var stream = await files.OpenReadAsync(path, ct);
                using var bytes = new MemoryStream();
                await stream.CopyToAsync(bytes, ct);
                var text = PlaybackTracks.Decode(bytes.ToArray());
                return extension == ".vtt" ? text : PlaybackTracks.SrtToVtt(text);
            }

            if (!transcoder.IsAvailable)
            {
                throw new ServiceUnavailableException("playback_conversion_unavailable");
            }

            var cached = await CacheAsync(files, path, streamIndex, cacheKey, styled ? ".ass" : ".vtt", styled ? "ass" : "webvtt", ct);
            return await File.ReadAllTextAsync(cached, ct);
        }

        // One picture subtitle stream of the media file alone in Matroska, copied as it is.
        public async Task<string> CachePicturesAsync(StorageFiles files, string path, int streamIndex, string cacheKey, CancellationToken ct) =>
            transcoder.IsAvailable
                ? await CacheAsync(files, path, streamIndex, cacheKey, PicturesExtension, "matroska", ct)
                : throw new ServiceUnavailableException("playback_conversion_unavailable");

        // The conversion's file in the playback cache, made once.
        private async Task<string> CacheAsync(StorageFiles files, string path, int? streamIndex, string cacheKey, string extension, string format, CancellationToken ct)
        {
            var folder = Path.Combine(options.Value.TranscodeCachePath, "subtitles");
            var cached = Path.Combine(folder, cacheKey + extension);
            if (File.Exists(cached))
            {
                return cached;
            }

            Directory.CreateDirectory(folder);
            var pending = Path.Combine(folder, cacheKey + "." + Guid.NewGuid().ToString("N") + ".tmp");
            await Conversions.WaitAsync(ct);
            try
            {
                if (File.Exists(cached))
                {
                    return cached;
                }

                using var input = storage.Input(files, path);
                if (!await transcoder.ConvertSubtitleAsync(input.Location, streamIndex is null ? "ass" : null, streamIndex, pending, ct, format))
                {
                    throw new ServiceUnavailableException("playback_subtitle_unavailable");
                }

                File.Move(pending, cached, true);
                return cached;
            }
            finally
            {
                Conversions.Release();
                File.Delete(pending);
            }
        }
    }
}
