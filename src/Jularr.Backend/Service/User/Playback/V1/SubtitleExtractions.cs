using System.Collections.Concurrent;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Jularr.Backend.Service.User.Playback.V1
{
    // What one media file holds for the player: every subtitle output it can give, each with its place in the cache.
    internal sealed record SubtitleMedia(string FileKey, IReadOnlyList<SubtitleOutput> Outputs);

    // The subtitle conversions into the playback cache. They belong to the server, not to a request: a player that gives up leaves them running
    // and finds their files the next time; only the server's own shutdown stops them.
    internal sealed class SubtitleExtractions(MediaTranscoder transcoder, StorageAccess storage, IOptions<MediaOptions> options, IHostApplicationLifetime lifetime)
    {
        // Embedded subtitles read the whole media file; few conversions run at once, others wait in line.
        private readonly SemaphoreSlim _conversions = new(2, 2);
        private readonly ConcurrentDictionary<string, Lazy<Task>> _running = new(StringComparer.Ordinal);

        private readonly ConcurrentDictionary<string, bool> _broken = new(StringComparer.Ordinal);

        public string Cached(string name) => Path.Combine(options.Value.TranscodeCachePath, "subtitles", name);

        // Every track of the file in one read of it. A file that failed as a whole is not read this way again: each track is then asked for alone.
        public Task ExtractAsync(StorageFiles files, string path, SubtitleMedia media) =>
            _broken.ContainsKey(media.FileKey) ? Task.CompletedTask : Share("all:" + media.FileKey, _conversions, async stop =>
            {
                var missing = media.Outputs.Where(x => !File.Exists(x.Path)).ToList();
                if (missing.Count == 0)
                {
                    return;
                }

                var pending = missing.Select(x => x with { Path = Pending(x.Path) }).ToList();
                try
                {
                    using var input = storage.Input(files, path);
                    if (!await transcoder.ExtractSubtitlesAsync(input.Location, pending, stop))
                    {
                        _broken[media.FileKey] = true;
                        return;
                    }

                    for (var i = 0; i < missing.Count; i++)
                    {
                        File.Move(pending[i].Path, missing[i].Path, true);
                    }
                }
                finally
                {
                    foreach (var output in pending)
                    {
                        File.Delete(output.Path);
                    }
                }
            });

        // One subtitle stream, or a subtitle file, into the cached file.
        public Task ConvertAsync(StorageFiles files, string path, int? streamIndex, string cached, string format) =>
            Share(cached, _conversions, async stop =>
            {
                if (File.Exists(cached))
                {
                    return;
                }

                var pending = Pending(cached);
                try
                {
                    using var input = storage.Input(files, path);
                    if (!await transcoder.ConvertSubtitleAsync(input.Location, streamIndex is null ? "ass" : null, streamIndex, pending, stop, format))
                    {
                        throw new ServiceUnavailableException("playback_subtitle_unavailable");
                    }

                    File.Move(pending, cached, true);
                }
                finally
                {
                    File.Delete(pending);
                }
            });

        private static string Pending(string cached)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cached)!);
            return cached + "." + Guid.NewGuid().ToString("N") + ".tmp";
        }

        // One run per key at a time; everyone who asks meanwhile gets the same task.
        private Task Share(string key, SemaphoreSlim slots, Func<CancellationToken, Task> work) =>
            _running.GetOrAdd(key, _ => new Lazy<Task>(() =>
            {
                var stop = lifetime.ApplicationStopping;

                // Nothing of the asking request travels into the job.
                using var flow = ExecutionContext.SuppressFlow();
                var task = Task.Run(async () =>
                {
                    try
                    {
                        await slots.WaitAsync(stop);
                        try
                        {
                            await work(stop);
                        }
                        finally
                        {
                            slots.Release();
                        }
                    }
                    finally
                    {
                        _running.TryRemove(key, out var _);
                    }
                });

                // A failure nobody waits for any more is not an unhandled one.
                _ = task.ContinueWith(failed => _ = failed.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return task;
            })).Value;
    }
}
