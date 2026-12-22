using Jularr.Backend.Data.Common;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Storage;

namespace Jularr.Backend.Service.User.Playback.V1
{
    // Subtitles as WebVTT: SubRip and WebVTT files directly, everything else once through FFmpeg into the playback cache. Styled (ASS) subtitles keep their ASS text.
    internal sealed class PlaybackSubtitles(MediaTranscoder transcoder, SubtitleExtractions extractions)
    {
        private const string PicturesExtension = ".mks";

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

        // The conversion's file in the playback cache, made once by a job that outlives the request.
        private async Task<string> CacheAsync(StorageFiles files, string path, int? streamIndex, string cacheKey, string extension, string format, CancellationToken ct)
        {
            var cached = extractions.Cached(cacheKey + extension);
            if (!File.Exists(cached))
            {
                await extractions.ConvertAsync(files, path, streamIndex, cached, format).WaitAsync(ct);
            }

            return cached;
        }
    }
}
