using System.Collections.Concurrent;
using System.Globalization;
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
    internal sealed record SubtitleMedia(string FileKey, IReadOnlyList<SubtitleOutput> Outputs, bool HasVideo);

    // The subtitle conversions and font extractions into the playback cache. They belong to the server, not to a request: a player that gives up leaves them running
    // and finds their files the next time; only the server's own shutdown stops them.
    internal sealed class SubtitleExtractions(MediaTranscoder transcoder, StorageAccess storage, IOptions<MediaOptions> options, IHostApplicationLifetime lifetime)
    {
        // A window answers a waiting player: after this long it ends where it is, as long as the next half minute is in it.
        private static readonly TimeSpan WindowBudget = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan WindowKept = TimeSpan.FromMinutes(5);

        // Windows never wait behind the conversions of whole files.
        private readonly SemaphoreSlim _windows = new(4, 4);
        private readonly ConcurrentDictionary<string, TimeSpan> _kept = new(StringComparer.Ordinal);
        // Nor do the fonts, which sit in the header of a file.
        private readonly SemaphoreSlim _fonts = new(2, 2);
        // Embedded subtitles read the whole media file; few conversions run at once, others wait in line.
        private readonly SemaphoreSlim _conversions = new(2, 2);
        private readonly ConcurrentDictionary<string, Lazy<Task>> _running = new(StringComparer.Ordinal);

        private readonly ConcurrentDictionary<string, bool> _broken = new(StringComparer.Ordinal);

        // Whether a player's window or a whole-file conversion is under way or waiting.
        public bool IsConverting => _running.Keys.Any(x => !x.StartsWith("fonts:", StringComparison.Ordinal));

        public string Cached(string name) => Path.Combine(options.Value.TranscodeCachePath, "subtitles", name);

        // Taking the fonts of one file out: a job of the server like the conversions, one per file.
        public Task FontsAsync(string fileKey, Func<CancellationToken, Task> work) => Share("fonts:" + fileKey, _fonts, work);

        // Every track of the file in one read of it. A file that failed as a whole is not read this way again: each track is then asked for alone.
        public Task ExtractAsync(StorageFiles files, string path, SubtitleMedia media, bool yields = false) =>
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
                    if (!await transcoder.ExtractSubtitlesAsync(input.Location, pending, stop, yields))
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

        // The part of one embedded track around a position: from 30 s before to 5 min after, the same for every position of one minute.
        // The job is done when the window lies in the cache, at once if it already does; how far it reaches then tells Reach.
        public (string Path, Task Job) StartWindow(StorageFiles files, string path, SubtitleOutput whole, bool copy, bool hasVideo, long positionMs)
        {
            var position = TimeSpan.FromMilliseconds(positionMs);
            var minute = TimeSpan.FromMinutes(Math.Floor(position.TotalMinutes));
            var from = minute > TimeSpan.Zero ? minute - TimeSpan.FromSeconds(30) : TimeSpan.Zero;
            var end = minute + TimeSpan.FromMinutes(6);
            var needed = position + TimeSpan.FromSeconds(30);
            var window = Path.GetFullPath(Cached(Path.Combine("windows", ((long)from.TotalSeconds).ToString(CultureInfo.InvariantCulture) + "-" + Path.GetFileName(whole.Path))));
            Forget();
            if (_kept.TryGetValue(window, out var kept) && kept >= needed && File.Exists(window))
            {
                return (window, Task.CompletedTask);
            }

            return (window, Share("window:" + window, _windows, async stop =>
            {
                var pending = Pending(window);
                try
                {
                    using var input = storage.Input(files, path);
                    var until = await transcoder.ExtractSubtitleWindowAsync(input.Location, whole with { Path = pending }, copy, hasVideo, from, end - from, needed, WindowBudget, stop)
                        ?? throw new ServiceUnavailableException("playback_subtitle_unavailable");
                    File.Move(pending, window, true);
                    File.SetLastWriteTimeUtc(window, DateTime.UtcNow);
                    _kept[window] = until;
                }
                finally
                {
                    File.Delete(pending);
                }
            }));
        }

        public TimeSpan Reach(string window) => _kept[window];

        // Windows are only kept a few minutes, those left by an earlier run of the server included.
        private void Forget()
        {
            var folder = new DirectoryInfo(Cached("windows"));
            foreach (var file in folder.Exists ? folder.GetFiles() : [])
            {
                if (DateTime.UtcNow - file.LastWriteTimeUtc <= WindowKept)
                {
                    continue;
                }

                _kept.TryRemove(file.FullName, out _);
                try
                {
                    file.Delete();
                }
                catch (IOException)
                {
                    // Still being sent; a later window removes it.
                }
            }
        }

        private static string Pending(string cached)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cached)!);
            return cached + "." + Guid.NewGuid().ToString("N") + ".tmp";
        }

        // One run per key at a time; everyone who asks meanwhile gets the same task.
        private Task Share(string key, SemaphoreSlim slots, Func<CancellationToken, Task> work) =>
            _running.GetOrAdd(key, name => new Lazy<Task>(() =>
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
                        _running.TryRemove(name, out var _);
                    }
                });

                // A failure nobody waits for any more is not an unhandled one.
                _ = task.ContinueWith(failed => _ = failed.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return task;
            })).Value;
    }
}
