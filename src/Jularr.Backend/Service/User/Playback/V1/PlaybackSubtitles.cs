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

        public async Task<(string Text, long? UntilMs)> ReadAsync(StorageFiles files, string path, SubtitleMedia? media, int? streamIndex, string cacheKey, bool styled, long? positionMs,
            CancellationToken ct)
        {
            var (text, untilMs) = await ReadTextAsync(files, path, media, streamIndex, cacheKey, styled, positionMs, ct);
            return (styled ? text : PlaybackTracks.WithoutDrawings(text), untilMs);
        }

        private async Task<(string Text, long? UntilMs)> ReadTextAsync(StorageFiles files, string path, SubtitleMedia? media, int? streamIndex, string cacheKey, bool styled, long? positionMs,
            CancellationToken ct)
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
                return (PlaybackTracks.Decode(bytes.ToArray()), null);
            }

            if (streamIndex is null && extension is ".srt" or ".vtt")
            {
                await using var stream = await files.OpenReadAsync(path, ct);
                using var bytes = new MemoryStream();
                await stream.CopyToAsync(bytes, ct);
                var text = PlaybackTracks.Decode(bytes.ToArray());
                return (extension == ".vtt" ? text : PlaybackTracks.SrtToVtt(text), null);
            }

            if (!transcoder.IsAvailable)
            {
                throw new ServiceUnavailableException("playback_conversion_unavailable");
            }

            var (answer, untilMs) = await CacheAsync(files, path, media, streamIndex, cacheKey, styled ? ".ass" : ".vtt", styled ? "ass" : "webvtt", positionMs, ct);
            return (await File.ReadAllTextAsync(answer, ct), untilMs);
        }

        // What the cache keeps of one embedded track: ASS and SSA both as they are and as WebVTT, other text as WebVTT, pictures as their own Matroska.
        public IEnumerable<SubtitleOutput> Outputs(int streamIndex, string? codec, string cacheKey)
        {
            SubtitleOutput Output(string extension, string format) => new(streamIndex, format, extractions.Cached(cacheKey + extension));
            if (PlaybackTracks.IsStyled(codec))
            {
                yield return Output(".ass", "ass");
            }

            if (PlaybackTracks.IsText(codec))
            {
                yield return Output(".vtt", "webvtt");
            }

            if (PlaybackTracks.IsPicture(codec))
            {
                yield return Output(PicturesExtension, "matroska");
            }
        }

        // One picture subtitle stream of the media file alone in Matroska, copied as it is.
        public async Task<(string Path, long? UntilMs)> CachePicturesAsync(StorageFiles files, string path, SubtitleMedia media, int streamIndex, string cacheKey, long? positionMs,
            CancellationToken ct) =>
            transcoder.IsAvailable
                ? await CacheAsync(files, path, media, streamIndex, cacheKey, PicturesExtension, "matroska", positionMs, ct)
                : throw new ServiceUnavailableException("playback_conversion_unavailable");

        // The conversion's file in the playback cache, made once by a job that outlives the request. A player that names its position does not wait for it:
        // it gets a window around that position, and how far the window reaches.
        private async Task<(string Path, long? UntilMs)> CacheAsync(StorageFiles files, string path, SubtitleMedia? media, int? streamIndex, string cacheKey, string extension,
            string format, long? positionMs, CancellationToken ct)
        {
            var cached = extractions.Cached(cacheKey + extension);
            if (File.Exists(cached))
            {
                SubtitleCache.Used(cached);
                return (cached, null);
            }

            Task whole;
            if (positionMs is { } position && media?.Outputs.FirstOrDefault(x => x.Path == cached) is { } output)
            {
                // Copied where the track already has the wanted format, so no cue waits for an encoder.
                var (window, job) = extractions.StartWindow(files, path, output, format != "webvtt", media.HasVideo, position);

                // The whole file is read only after the window, so both do not share the bandwidth; also when the window failed or this player left.
                whole = job.ContinueWith(_ => WholeAsync(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
                _ = whole.ContinueWith(failed => _ = failed.Exception, TaskContinuationOptions.OnlyOnFaulted);
                try
                {
                    await job.WaitAsync(ct);
                    return (window, (long)extractions.Reach(window).TotalMilliseconds);
                }
                catch (ServiceUnavailableException)
                {
                    // Without a window the player waits for the whole track.
                }
            }
            else
            {
                whole = WholeAsync();
            }

            await whole.WaitAsync(ct);
            return (cached, null);

            // Embedded tracks come all at once; the asked one alone if that did not work out.
            async Task WholeAsync()
            {
                if (media is not null)
                {
                    await extractions.ExtractAsync(files, path, media);
                }

                if (!File.Exists(cached))
                {
                    await extractions.ConvertAsync(files, path, streamIndex, cached, format);
                }
            }
        }
    }
}
