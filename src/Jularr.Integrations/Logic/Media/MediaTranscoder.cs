using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Jularr.Integrations.Data.Common;
using Jularr.Integrations.Data.Media;

namespace Jularr.Integrations.Logic.Media
{
    // One subtitle stream of a file into one output file.
    internal sealed record SubtitleOutput(int StreamIndex, string Format, string Path);

    internal sealed class MediaTranscoder
    {
        // Fast start and seek, then paced near real time.
        private const string ReadRate = "1.5";
        private const string InitialBurstSeconds = "30";

        // With B-frames FFmpeg seeks 3/23 s before the asked time and would start a whole keyframe early; asking this much past the keyframe lands on it.
        private const decimal KeyframeSeekMargin = 0.15m;

        // A read from the loopback stream server (a file on a direct share) that stalls this long, such as on a NAS that stopped answering, ends the run.
        internal static readonly TimeSpan DefaultInputTimeout = TimeSpan.FromSeconds(30);

        // Attachments sit in the header of the container, so hardly any of the streams is analysed: in front of "-i".
        internal static readonly string[] HeaderOnly = ["-probesize", "32768", "-analyzeduration", "100000"];

        // A large file on a slow share is read whole for its embedded subtitles.
        private static readonly TimeSpan SubtitleTimeout = TimeSpan.FromMinutes(30);

        // Waveforms answer a person who is waiting: two at a time, each with its limit.
        private static readonly TimeSpan PeakTimeout = TimeSpan.FromSeconds(30);
        private readonly SemaphoreSlim _peaks = new(2, 2);

        // One peak of the sound every this many milliseconds, from a mono track of this rate.
        public const int PeakMilliseconds = 50;
        private const int PeakRate = 4000;

        public string? ExecutablePath { get; set; }
        public bool IsAvailable => !string.IsNullOrWhiteSpace(ExecutablePath);
        public TimeSpan InputTimeout { get; set; } = DefaultInputTimeout;

        public Process Start(TranscodeRequest request)
        {
            if (!IsAvailable)
            {
                throw new ProviderUnavailableException();
            }

            Directory.CreateDirectory(request.OutputDirectory);
            var start = new ProcessStartInfo(ExecutablePath!)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var argument in BuildArguments(request, InputTimeout))
            {
                start.ArgumentList.Add(argument);
            }

            try
            {
                var process = Process.Start(start) ?? throw new ProviderUnavailableException();

                // Drain diagnostics so a full pipe never blocks encoding.
                process.OutputDataReceived += (_, _) => { };
                process.ErrorDataReceived += (_, _) => { };
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                return process;
            }
            catch (Win32Exception)
            {
                throw new ProviderUnavailableException();
            }
        }

        // One thumbnail every interval from keyframes only, 10 by 10 per JPEG sheet named 001.jpg onwards.
        public async Task<bool> CreateTrickplayAsync(string inputPath, string folder, int intervalSeconds, int width, int height, int columns, int rows, CancellationToken ct)
        {
            if (!IsAvailable)
            {
                throw new ProviderUnavailableException();
            }

            var start = new ProcessStartInfo(ExecutablePath!)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var argument in (string[])["-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-protocol_whitelist", InputProtocols(inputPath), .. ReadTimeout(inputPath, InputTimeout),
                "-skip_frame", "nokey", "-i", inputPath,
                "-an", "-sn", "-dn", "-vf", string.Create(CultureInfo.InvariantCulture, $"fps=1/{intervalSeconds},scale={width}:{height},tile={columns}x{rows}"),
                "-q:v", "5", Path.Combine(folder, "%03d.jpg")])
            {
                start.ArgumentList.Add(argument);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(30));
            try
            {
                using var process = Process.Start(start) ?? throw new ProviderUnavailableException();
                YieldToPlayback(process);
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var errors = process.StandardError.ReadToEndAsync(timeout.Token);
                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                    await Task.WhenAll(output, errors);
                }
                catch (OperationCanceledException)
                {
                    process.Kill(true);
                    ct.ThrowIfCancellationRequested();
                    return false;
                }

                return process.ExitCode == 0;
            }
            catch (Win32Exception)
            {
                throw new ProviderUnavailableException();
            }
        }

        // One image as a JPEG, WebP or lossless PNG (by the output's extension) at most this wide, never enlarged; a single frame, so an animation becomes its first picture.
        public async Task<bool> ScaleImageAsync(string inputPath, string outputPath, int width, CancellationToken ct)
        {
            if (!IsAvailable)
            {
                return false;
            }

            var start = new ProcessStartInfo(ExecutablePath!)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var argument in (string[])["-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-protocol_whitelist", "file", "-i", inputPath, "-an", "-sn", "-dn", "-frames:v", "1",
                "-vf", string.Create(CultureInfo.InvariantCulture, $"scale='min({width},iw)':-2:flags=lanczos"),
                .. outputPath.EndsWith(".webp", StringComparison.Ordinal) ? (string[])["-c:v", "libwebp", "-quality", "80"] : outputPath.EndsWith(".png", StringComparison.Ordinal) ? [] : ["-q:v", "3"], outputPath])
            {
                start.ArgumentList.Add(argument);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            try
            {
                using var process = Process.Start(start) ?? throw new ProviderUnavailableException();
                YieldToPlayback(process);
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var errors = process.StandardError.ReadToEndAsync(timeout.Token);
                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                    await Task.WhenAll(output, errors);
                }
                catch (OperationCanceledException)
                {
                    process.Kill(true);
                    ct.ThrowIfCancellationRequested();
                    return false;
                }

                return process.ExitCode == 0 && File.Exists(outputPath);
            }
            catch (Win32Exception)
            {
                return false;
            }
        }

        // A text subtitle stream or file as WebVTT (or ASS); a stream alone in Matroska stays as it is, for picture subtitles. Bounded so a stuck read never runs for good.
        public async Task<bool> ConvertSubtitleAsync(string inputPath, string? inputFormat, int? streamIndex, string outputPath, CancellationToken ct, string outputFormat = "webvtt")
        {
            var start = SubtitleStart(inputPath);
            start.ArgumentList.Add("-nostdin");

            if (inputFormat is not null)
            {
                start.ArgumentList.Add("-f");
                start.ArgumentList.Add(inputFormat);
            }

            start.ArgumentList.Add("-i");
            start.ArgumentList.Add(inputPath);

            if (streamIndex is { } stream)
            {
                start.ArgumentList.Add("-map");
                start.ArgumentList.Add("0:" + stream.ToString(CultureInfo.InvariantCulture));
            }

            foreach (var argument in (string[])[.. outputFormat == "matroska" ? (string[])["-c", "copy"] : [], "-f", outputFormat, outputPath])
            {
                start.ArgumentList.Add(argument);
            }

            return await RunSubtitlesAsync(start, ct);
        }

        // Several subtitle streams of one file in a single read of it: text in the format of each output, "matroska" copies the stream as it is.
        public async Task<bool> ExtractSubtitlesAsync(string inputPath, IReadOnlyList<SubtitleOutput> outputs, CancellationToken ct, bool yields = false)
        {
            var start = SubtitleStart(inputPath);
            foreach (var argument in (string[])["-nostdin", "-i", inputPath])
            {
                start.ArgumentList.Add(argument);
            }

            foreach (var output in outputs)
            {
                foreach (var argument in (string[])["-map", "0:" + output.StreamIndex.ToString(CultureInfo.InvariantCulture),
                    .. output.Format == "matroska" ? (string[])["-c", "copy"] : [], "-f", output.Format, output.Path])
                {
                    start.ArgumentList.Add(argument);
                }
            }

            return await RunSubtitlesAsync(start, ct, yields);
        }

        // One subtitle stream from a place in the film, the times staying the film's own (-copyts). FFmpeg would read on to the next cue behind the window,
        // so the video is read along unwritten and its progress says when to stop: past the end, or past what is needed once the budget is spent.
        // Returns how far the window reaches, null when the run failed.
        public async Task<TimeSpan?> ExtractSubtitleWindowAsync(string inputPath, SubtitleOutput output, bool copy, bool hasVideo, TimeSpan from, TimeSpan length, TimeSpan needed,
            TimeSpan budget, CancellationToken ct)
        {
            var start = SubtitleStart(inputPath);
            start.RedirectStandardInput = true;
            foreach (var argument in (string[])["-progress", "pipe:1", "-stats_period", "0.5", "-copyts", "-start_at_zero", "-ss", Seconds(from), "-i", inputPath, "-map", "0:" + output.StreamIndex.ToString(CultureInfo.InvariantCulture),
                .. copy ? (string[])["-c", "copy"] : [], "-to", Seconds(from + length), "-f", output.Format, output.Path,
                .. hasVideo ? (string[])["-map", "0:V:0", "-c", "copy", "-f", "null", "-"] : []])
            {
                start.ArgumentList.Add(argument);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            try
            {
                using var process = Process.Start(start) ?? throw new ProviderUnavailableException();
                var errors = process.StandardError.ReadToEndAsync(timeout.Token);
                var clock = Stopwatch.StartNew();
                TimeSpan? stopped = null;
                try
                {
                    while (await process.StandardOutput.ReadLineAsync(timeout.Token) is { } line)
                    {
                        const string Progress = "out_time_us=";
                        if (stopped is not null || !line.StartsWith(Progress, StringComparison.Ordinal)
                            || !long.TryParse(line.AsSpan(Progress.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var microseconds))
                        {
                            continue;
                        }

                        stopped = WindowStop(from, length, needed, clock.Elapsed > budget, TimeSpan.FromMicroseconds(microseconds));
                        if (stopped is not null)
                        {
                            try
                            {
                                await process.StandardInput.WriteAsync('q');
                                await process.StandardInput.FlushAsync(timeout.Token);
                            }
                            catch (IOException)
                            {
                                // It ended on its own meanwhile.
                            }
                        }
                    }

                    await process.WaitForExitAsync(timeout.Token);
                    await errors;
                }
                catch (OperationCanceledException)
                {
                    process.Kill(true);
                    ct.ThrowIfCancellationRequested();
                    return null;
                }

                return process.ExitCode == 0 && File.Exists(output.Path) ? stopped ?? from + length : null;
            }
            catch (Win32Exception)
            {
                throw new ProviderUnavailableException();
            }
        }

        // How far a window reaches when it can end now, null while it has to read on. With -copyts FFmpeg counts its progress from where it began, not from the film's start.
        internal static TimeSpan? WindowStop(TimeSpan from, TimeSpan length, TimeSpan needed, bool budgetSpent, TimeSpan progress)
        {
            // Cues this close behind the video's progress may not be written yet.
            var complete = from + progress - TimeSpan.FromSeconds(5);
            return complete > from + length ? from + length : budgetSpent && complete > needed ? complete : null;
        }

        private static string Seconds(TimeSpan time) => time.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);

        // Only local files.
        private ProcessStartInfo SubtitleStart(string inputPath)
        {
            if (!IsAvailable)
            {
                throw new ProviderUnavailableException();
            }

            var start = new ProcessStartInfo(ExecutablePath!)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var argument in (string[])["-hide_banner", "-loglevel", "error", "-y", "-protocol_whitelist", InputProtocols(inputPath), .. ReadTimeout(inputPath, InputTimeout)])
            {
                start.ArgumentList.Add(argument);
            }

            return start;
        }

        private static async Task<bool> RunSubtitlesAsync(ProcessStartInfo start, CancellationToken ct, bool yields = false)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(SubtitleTimeout);
            try
            {
                using var process = Process.Start(start) ?? throw new ProviderUnavailableException();
                if (yields)
                {
                    YieldToPlayback(process);
                }

                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var errors = process.StandardError.ReadToEndAsync(timeout.Token);
                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                    await Task.WhenAll(output, errors);
                }
                catch (OperationCanceledException)
                {
                    process.Kill(true);
                    ct.ThrowIfCancellationRequested();
                    return false;
                }

                return process.ExitCode == 0;
            }
            catch (Win32Exception)
            {
                throw new ProviderUnavailableException();
            }
        }

        // The loudest sample of every 50 ms of one audio stream, as one byte (255 is full scale): for the wave a person lines subtitles or sound up with. Read over a pipe, nothing is
        // written; the run ends with the request. Null when FFmpeg cannot read it in time.
        public async Task<byte[]?> ReadPeaksAsync(string inputPath, int streamIndex, TimeSpan from, TimeSpan length, CancellationToken ct)
        {
            if (!IsAvailable)
            {
                throw new ProviderUnavailableException();
            }

            var start = new ProcessStartInfo(ExecutablePath!)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            // Sound that starts after the asked time is padded with silence, so every peak keeps its place.
            foreach (var argument in (string[])["-hide_banner", "-loglevel", "error", "-nostdin", "-protocol_whitelist", InputProtocols(inputPath), .. ReadTimeout(inputPath, InputTimeout),
                "-ss", from.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture), "-t", length.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture), "-i", inputPath,
                "-map", "0:" + streamIndex.ToString(CultureInfo.InvariantCulture), "-vn", "-sn", "-dn", "-af", "aresample=async=1:first_pts=0",
                "-ac", "1", "-ar", PeakRate.ToString(CultureInfo.InvariantCulture), "-f", "s16le", "pipe:1"])
            {
                start.ArgumentList.Add(argument);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(PeakTimeout);
            await _peaks.WaitAsync(timeout.Token);
            try
            {
                using var process = Process.Start(start) ?? throw new ProviderUnavailableException();
                YieldToPlayback(process);
                var errors = process.StandardError.ReadToEndAsync(timeout.Token);
                const int window = PeakRate * PeakMilliseconds / 1000 * sizeof(short);
                var most = (int)Math.Ceiling(length.TotalMilliseconds / PeakMilliseconds);
                var peaks = new List<byte>(most);
                var buffer = new byte[window];
                try
                {
                    while (peaks.Count < most)
                    {
                        var read = await process.StandardOutput.BaseStream.ReadAtLeastAsync(buffer, window, false, timeout.Token);
                        if (read < sizeof(short))
                        {
                            break;
                        }

                        var peak = 0;
                        for (var i = 0; i + 1 < read; i += 2)
                        {
                            peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(buffer, i)));
                        }

                        peaks.Add((byte)Math.Min(255, 255 * Math.Sqrt(peak / (double)short.MaxValue)));     // the root keeps apart what is quiet: speech in a film lies far below the loudest
                    }

                    // What lies past the asked length is not wanted.
                    if (peaks.Count >= most && !process.HasExited)
                    {
                        process.Kill(true);
                        return [.. peaks];
                    }

                    await process.WaitForExitAsync(timeout.Token);
                    await errors;
                }
                catch (OperationCanceledException)
                {
                    process.Kill(true);
                    ct.ThrowIfCancellationRequested();
                    return null;
                }

                return process.ExitCode == 0 ? [.. peaks] : null;
            }
            catch (Win32Exception)
            {
                throw new ProviderUnavailableException();
            }
            finally
            {
                _peaks.Release();
            }
        }

        // Takes attachments of a container (fonts) out in one run, into files of our own naming; the names inside the container are never used as paths.
        // FFmpeg ends this run with a complaint that it has no output, the files are what counts. False when the run was cut off and a file may be half written.
        public async Task<bool> DumpAttachmentsAsync(string inputPath, IReadOnlyList<(int StreamIndex, string Path)> outputs, CancellationToken ct)
        {
            if (!IsAvailable)
            {
                throw new ProviderUnavailableException();
            }

            var start = new ProcessStartInfo(ExecutablePath!)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var argument in (string[])["-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-protocol_whitelist", InputProtocols(inputPath), .. ReadTimeout(inputPath, InputTimeout), .. HeaderOnly,
                .. outputs.SelectMany(x => new[] { "-dump_attachment:" + x.StreamIndex.ToString(CultureInfo.InvariantCulture), x.Path }), "-i", inputPath])
            {
                start.ArgumentList.Add(argument);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            try
            {
                using var process = Process.Start(start) ?? throw new ProviderUnavailableException();
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var errors = process.StandardError.ReadToEndAsync(timeout.Token);
                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                    await Task.WhenAll(output, errors);
                }
                catch (OperationCanceledException)
                {
                    process.Kill(true);
                    ct.ThrowIfCancellationRequested();
                    return false;
                }

                return true;
            }
            catch (Win32Exception)
            {
                throw new ProviderUnavailableException();
            }
        }

        // Direct SMB inputs are exposed only through Jularr's loopback stream server.
        // FFmpeg must permit that HTTP transport, but never arbitrary remote URLs.
        private static string InputProtocols(string inputPath) => IsLoopback(inputPath) ? "file,http,tcp" : "file";

        private static bool IsLoopback(string inputPath) =>
            Uri.TryCreate(inputPath, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp && uri.Host == "127.0.0.1";

        // In front of a loopback input only: how long one read may stall, in the microseconds FFmpeg and ffprobe count. A local file needs no limit.
        internal static IReadOnlyList<string> ReadTimeout(string inputPath, TimeSpan timeout) =>
            IsLoopback(inputPath) ? ["-rw_timeout", ((long)timeout.TotalMicroseconds).ToString(CultureInfo.InvariantCulture)] : [];

        // Background pictures yield to playback; the HLS conversion a viewer waits for keeps its priority.
        private static void YieldToPlayback(Process process)
        {
            try
            {
                process.PriorityClass = ProcessPriorityClass.BelowNormal;
            }
            catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
            {
            }
        }

        private static string Paced(string value, decimal tempo) => (decimal.Parse(value, CultureInfo.InvariantCulture) * tempo).ToString("0.###", CultureInfo.InvariantCulture);

        internal static IReadOnlyList<string> BuildArguments(TranscodeRequest request, TimeSpan? inputTimeout = null)
        {
            // Copied video starts where its keyframe is, everything else on the grid.
            var fragmented = request.Fragmented;
            var startSeconds = fragmented is null ? request.StartSegment * request.SegmentSeconds
                : fragmented.StartSeconds > 0 ? fragmented.StartSeconds + KeyframeSeekMargin : 0m;
            var offset = startSeconds.ToString("0.######", CultureInfo.InvariantCulture);
            var segment = request.SegmentSeconds.ToString(CultureInfo.InvariantCulture);
            var arguments = new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin" };

            // Input seeking and pacing.
            if (request.VideoStreamIndex is not null && !request.CopyVideo) arguments.AddRange(request.HardwareAccelerationArguments);
            // A retimed or later audio does not start where the picture does: at video time v it plays the file's audio time (v - offset) * tempo. With a picture it therefore
            // comes from a second input of the same file with its own seek; audio alone needs just the one. Only before the file's first moment there is silence: a
            // later audio that was delayed with silence instead would be missing after every jump, while the picture already plays.
            var retimed = !request.CopyAudio && (request.AudioTempo != 1m || request.AudioOffsetMs > 0 && startSeconds > 0);
            var audioFrom = retimed ? (startSeconds - request.AudioOffsetMs / 1000m) * request.AudioTempo : 0m;
            var audioSeek = retimed ? Math.Max(audioFrom, 0m).ToString("0.######", CultureInfo.InvariantCulture) : offset;
            var secondInput = retimed && request.VideoStreamIndex is not null;
            var timeout = ReadTimeout(request.InputPath, inputTimeout ?? DefaultInputTimeout);
            // Converted audio then begins with the copied video's keyframe instead of being cut at the seek margin.
            string[] seekMode = fragmented is not null && startSeconds > 0 && !request.CopyAudio && !retimed ? ["-noaccurate_seek"] : [];
            arguments.AddRange(["-readrate", ReadRate, "-readrate_initial_burst", InitialBurstSeconds, .. timeout, .. seekMode, "-ss", secondInput ? offset : audioSeek, "-i", request.InputPath]);
            if (secondInput)
            {
                // Paced by the audio it uses up: that is tempo times the video's time.
                arguments.AddRange(["-readrate", Paced(ReadRate, request.AudioTempo), "-readrate_initial_burst", Paced(InitialBurstSeconds, request.AudioTempo), .. timeout,
                    "-ss", audioSeek, "-i", request.InputPath]);
            }

            var audioInput = secondInput ? "1:" : "0:";
            // No video stream means audio-only: never let FFmpeg automatically pick attached cover art.
            if (request.VideoStreamIndex is { } video) arguments.AddRange(["-map", "0:" + video.ToString(CultureInfo.InvariantCulture)]);
            else arguments.Add("-vn");
            arguments.AddRange(["-map", audioInput + (request.AudioStreamIndex is { } audio ? audio.ToString(CultureInfo.InvariantCulture) : "a:0?"), "-sn", "-dn"]);

            // Copy what the client plays; segment boundaries follow the grid.
            if (request.VideoStreamIndex is null)
            {
                // Audio-only HLS needs no video encoder, keyframes or hardware device.
            }
            else if (request.CopyVideo)
            {
                arguments.AddRange(["-c:v", "copy"]);
                // Apple plays HEVC in HLS only with this tag.
                if (fragmented is { IsHevc: true }) arguments.AddRange(["-tag:v", "hvc1"]);
            }
            else
            {
                arguments.AddRange(request.VideoEncoderArguments);

                // A cap scales the picture down (never up) and limits the rate; pictures in hardware memory need their own scaler.
                var scale = request.ScaleFilter ?? (request.HardwareAccelerationArguments.Count == 0 ? TranscodePipelines.SoftwareScale : null);
                if (request.MaxHeight is { } height && scale is not null)
                {
                    arguments.AddRange(["-vf", scale.Replace("{height}", height.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)]);
                }

                if (request.VideoKilobits is { } kilobits)
                {
                    arguments.AddRange(["-maxrate", kilobits.ToString(CultureInfo.InvariantCulture) + "k", "-bufsize", (kilobits * 2).ToString(CultureInfo.InvariantCulture) + "k"]);
                }

                arguments.AddRange(["-force_key_frames", "expr:gte(t,n_forced*" + segment + ")"]);
            }

            arguments.AddRange(request.CopyAudio ? ["-c:a", "copy"] : ["-c:a", request.AudioEncoder, "-ac", request.AudioChannels.ToString(CultureInfo.InvariantCulture), "-b:a", request.AudioKilobits.ToString(CultureInfo.InvariantCulture) + "k"]);

            // Later audio starts with silence; earlier audio drops its first moments. Both count from the point the conversion starts at, so a seek keeps the same shift.
            if (retimed)
            {
                // Tempo keeps the pitch; silence covers the video time before the file's audio begins, both in the one filter chain.
                var silence = audioFrom < 0 ? (int)Math.Round(-audioFrom / request.AudioTempo * 1000m, MidpointRounding.AwayFromZero) : 0;
                string?[] filters = [request.AudioTempo != 1m ? "atempo=" + request.AudioTempo.ToString("0.######", CultureInfo.InvariantCulture) : null,
                    silence > 0 ? "adelay=" + silence.ToString(CultureInfo.InvariantCulture) + ":all=1" : null];
                var chain = string.Join(',', filters.Where(filter => filter is not null));
                if (chain.Length > 0) arguments.AddRange(["-af", chain]);
            }
            else if (!request.CopyAudio && request.AudioOffsetMs > 0)
            {
                arguments.AddRange(["-af", "adelay=" + request.AudioOffsetMs.ToString(CultureInfo.InvariantCulture) + ":all=1"]);
            }
            else if (!request.CopyAudio && request.AudioOffsetMs < 0)
            {
                arguments.AddRange(["-af", "atrim=start=" + (-request.AudioOffsetMs / 1000d).ToString("0.###", CultureInfo.InvariantCulture) + ",asetpts=PTS-STARTPTS"]);
            }
            if (fragmented is not null)
            {
                // Every keyframe starts a new piece; the fragments keep their real decode times after a seek. FFmpeg finds the init's folder by "/" only.
                var folder = request.OutputDirectory.Replace(Path.DirectorySeparatorChar, '/');
                arguments.AddRange([
                    "-output_ts_offset", offset,
                    "-f", "hls",
                    "-hls_time", "0.1",
                    "-hls_segment_type", "fmp4",
                    "-hls_fmp4_init_filename", "init.mp4",
                    "-hls_segment_options", "movflags=+frag_discont",
                    "-hls_list_size", "0",
                    "-hls_flags", "temp_file",
                    "-start_number", "0",
                    "-hls_segment_filename", folder + "/piece%d.m4s",
                    folder + "/ffmpeg.m3u8"
                ]);
                return arguments;
            }

            arguments.AddRange([
                "-output_ts_offset", offset,
                "-f", "hls",
                "-hls_time", segment,
                "-hls_segment_type", "mpegts",
                "-hls_list_size", "0",
                "-hls_flags", "temp_file",
                "-start_number", request.StartSegment.ToString(CultureInfo.InvariantCulture),
                "-hls_segment_filename", Path.Combine(request.OutputDirectory, "segment%d.ts"),
                Path.Combine(request.OutputDirectory, "ffmpeg.m3u8")
            ]);
            return arguments;
        }
    }
}
