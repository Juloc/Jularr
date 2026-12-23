using System.Globalization;
using System.Text;
using Jularr.Backend.Logic.Playback;
using Jularr.Integrations.Logic.Media;

namespace Jularr.Backend.Service.User.Playback.V1
{
    // Copied video, one FFmpeg run: it writes a piece per keyframe into a folder of its own, and the pieces are joined here to the segments the playlist promises.
    // Every piece goes to the segment whose time it has, so a keyframe the index lacks or a seek that lands early does not matter.
    internal sealed class PlaybackFragments(string directory, int run, int startIndex, KeyframeSegments segments)
    {
        private const string RunPrefix = "run";
        private const string PartExtension = ".part";

        // Reordered pictures begin a little before their keyframe's time.
        private static readonly TimeSpan ReorderTolerance = TimeSpan.FromSeconds(0.3);

        // The segment type box in front of every joined segment.
        private static readonly byte[] SegmentType = [0, 0, 0, 24, .. "styp"u8, .. "msdh"u8, 0, 0, 0, 0, .. "msdh"u8, .. "msix"u8];

        private readonly string _directory = directory;
        private readonly int _run = run;

        // The pieces of the segment that is being collected.
        private readonly List<string> _pieces = [];
        private Fmp4VideoTrack? _track;
        private int _collected = -1;
        private int _next;
        private int _joining;

        public string RunDirectory { get; } = Path.Combine(directory, RunPrefix + run.ToString(CultureInfo.InvariantCulture));

        public static string InitPath(string directory) => Path.Combine(directory, "init.mp4");

        public static string SegmentPath(string directory, int index) => Path.Combine(directory, "segment" + index.ToString(CultureInfo.InvariantCulture) + ".m4s");

        // Version 7 for the init segment's map; the durations are the real ones between keyframes.
        public static string BuildPlaylist(KeyframeSegments segments)
        {
            var playlist = new StringBuilder("#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-TARGETDURATION:");
            playlist.Append((int)Math.Ceiling(segments.Longest.TotalSeconds)).Append("\n#EXT-X-MEDIA-SEQUENCE:0\n#EXT-X-PLAYLIST-TYPE:VOD\n#EXT-X-MAP:URI=\"init.mp4\"\n");
            for (var index = 0; index < segments.Segments.Count; index++)
            {
                playlist.Append("#EXTINF:").Append(segments.Segments[index].Duration.TotalSeconds.ToString("0.000000", CultureInfo.InvariantCulture)).Append(",\nsegments/").Append(index).Append(".m4s\n");
            }

            return playlist.Append("#EXT-X-ENDLIST\n").ToString();
        }

        // Before a new run: the pieces of earlier ones and half written files go, published files stay.
        public static void RemoveRuns(string directory)
        {
            if (!Directory.Exists(directory))
            {
                return;
            }

            foreach (var folder in Directory.GetDirectories(directory, RunPrefix + "*"))
            {
                try
                {
                    Directory.Delete(folder, true);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }

            foreach (var file in Directory.GetFiles(directory, "*" + PartExtension))
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        // Joins every finished piece; FFmpeg renames a piece into place once it is whole. A segment is ready when a piece of the next one is there, the last one when
        // FFmpeg ended well. False when another caller is joining right now: it is not waited for.
        public async Task<bool> JoinAsync(bool ended)
        {
            if (Interlocked.CompareExchange(ref _joining, 1, 0) != 0)
            {
                return false;
            }

            try
            {
                while (File.Exists(PiecePath(_next)))
                {
                    // The track's number and time scale are those of this run's own init segment.
                    if (_track is null)
                    {
                        var init = InitPath(RunDirectory);
                        Fmp4VideoTrack? track;
                        await using (var stream = File.OpenRead(init))
                        {
                            track = await Fmp4Fragments.ReadVideoTrackAsync(stream, CancellationToken.None);
                        }

                        if (track is null)
                        {
                            return true;
                        }

                        // Kept only once published, so that a failed publish is tried again.
                        Publish(init);
                        _track = track;
                    }

                    var piece = PiecePath(_next);
                    double? time;
                    await using (var stream = File.OpenRead(piece))
                    {
                        time = await Fmp4Fragments.ReadDecodeTimeAsync(stream, _track, CancellationToken.None);
                    }

                    // A piece without video, such as the sound's tail, stays with the one in front of it.
                    var index = time is { } at ? segments.IndexAt(TimeSpan.FromSeconds(at) + ReorderTolerance + segments.FirstKeyframe) : _collected;
                    if (index < startIndex)
                    {
                        File.Delete(piece);
                    }
                    else
                    {
                        if (index > _collected)
                        {
                            await CompleteAsync();
                            _collected = index;
                        }

                        _pieces.Add(piece);
                    }

                    _next++;
                }

                if (ended)
                {
                    await CompleteAsync();
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A new run or the end of the session removed the files; otherwise the next call tries again.
            }
            finally
            {
                Volatile.Write(ref _joining, 0);
            }

            return true;
        }

        private string PiecePath(int number) => Path.Combine(RunDirectory, "piece" + number.ToString(CultureInfo.InvariantCulture) + ".m4s");

        // The first run's init segment serves the whole session; it is written aside so that a reader never sees half of it.
        private void Publish(string init)
        {
            var target = InitPath(_directory);
            if (!File.Exists(target))
            {
                var part = target + "." + _run.ToString(CultureInfo.InvariantCulture) + PartExtension;
                File.Copy(init, part, true);
                File.Move(part, target);
            }
        }

        private async Task CompleteAsync()
        {
            if (_pieces.Count == 0)
            {
                return;
            }

            var target = SegmentPath(_directory, _collected);
            if (!File.Exists(target))
            {
                var part = target + "." + _run.ToString(CultureInfo.InvariantCulture) + PartExtension;
                await using (var output = File.Create(part))
                {
                    await output.WriteAsync(SegmentType);
                    foreach (var path in _pieces)
                    {
                        await using var piece = File.OpenRead(path);
                        if (!await Fmp4Fragments.CopyFragmentsAsync(piece, output, CancellationToken.None))
                        {
                            throw new IOException("A piece of the conversion is damaged.");
                        }
                    }
                }

                File.Move(part, target);
            }

            foreach (var path in _pieces)
            {
                File.Delete(path);
            }

            _pieces.Clear();
        }
    }
}
