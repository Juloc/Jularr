using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.User.Playback.V1;
using Jularr.Integrations.Data.Media;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Storage;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class HlsFragmentTests
    {
        [TestMethod]
        [DataRow("hevc", 10, "HDR10", true)]
        [DataRow("hevc", null, null, true)]
        [DataRow("hevc", 10, "DV HDR10", true)]
        [DataRow("hevc", 10, "DV", false)]
        [DataRow("hevc", 12, null, false)]
        [DataRow("h264", 8, null, true)]
        [DataRow("h264", null, null, true)]
        [DataRow("h264", 10, null, false)]
        [DataRow("av1", 8, null, false)]
        public void Decision_ByVideo(string codec, int? bitDepth, string? dynamicRange, bool expected)
        {
            var tracks = new[] { new PlaybackTrackData(0, MediaTrackType.Video, codec, true, height: 2160, bitDepth: bitDepth, dynamicRange: dynamicRange) };

            Assert.AreEqual(expected, PlaybackLogic.CanCopyIntoFragments("mkv", tracks, Set("hls", "hls-fmp4"), Set("h264", "hevc", "av1"), PlaybackQualityTarget.Uncapped, null));
        }

        [TestMethod]
        public void Decision_NeedsTheOptInAnMkvTheCodecAndTheTarget()
        {
            var tracks = new[] { new PlaybackTrackData(0, MediaTrackType.Video, "hevc", true, height: 2160) };
            bool Decide(string container, string[] containers, string[] codecs, PlaybackQualityTarget target) =>
                PlaybackLogic.CanCopyIntoFragments(container, tracks, Set(containers), Set(codecs), target, null);

            Assert.IsTrue(Decide("mkv", ["hls", "hls-fmp4"], ["hevc"], PlaybackQualityTarget.Uncapped));
            Assert.IsFalse(Decide("mkv", ["hls"], ["hevc"], PlaybackQualityTarget.Uncapped), "not named");
            Assert.IsFalse(Decide("mkv", ["hls-fmp4"], ["hevc"], PlaybackQualityTarget.Uncapped), "without hls");
            Assert.IsFalse(Decide("mp4", ["hls", "hls-fmp4"], ["hevc"], PlaybackQualityTarget.Uncapped), "not an MKV");
            Assert.IsFalse(Decide("mkv", ["hls", "hls-fmp4"], ["h264"], PlaybackQualityTarget.Uncapped), "codec not named");
            Assert.IsFalse(Decide("mkv", ["hls", "hls-fmp4"], ["hevc"], PlaybackLogic.QualityTarget(PlaybackQuality.High)), "above the target");
        }

        [TestMethod]
        [DataRow("aac", true)]
        [DataRow("mp3", false)]
        [DataRow("flac", false)]
        public void Decision_Plan_CopiesTheVideoAndConvertsMp3(string audio, bool copiesAudio)
        {
            var tracks = new[] { new PlaybackTrackData(0, MediaTrackType.Video, "hevc", true), new PlaybackTrackData(1, MediaTrackType.Audio, audio, true) };
            var containers = Set("hls", "hls-fmp4");
            var videoCodecs = Set("h264", "hevc");
            var audioCodecs = Set("aac", "mp3");

            var today = PlaybackLogic.PlanConversion(tracks, containers, videoCodecs, audioCodecs)!;
            var copied = PlaybackLogic.PlanConversion(tracks, containers, videoCodecs, audioCodecs, fragmented: true)!;

            Assert.IsFalse(today.CopyVideo, "without the new way HEVC is converted as before");
            Assert.IsTrue(copied.CopyVideo);
            Assert.AreEqual(copiesAudio, copied.CopyAudio);
        }

        [TestMethod]
        public void Arguments_WithoutFragments_StayTheGridsOwn()
        {
            var arguments = MediaTranscoder.BuildArguments(new TranscodeRequest("/media/film.mkv", "/cache/s", 3, 6, 0, 1, true, false, [], []));

            CollectionAssert.AreEqual(new[] { "-hide_banner", "-loglevel", "error", "-nostdin", "-readrate", "1.5", "-readrate_initial_burst", "30", "-ss", "18", "-i", "/media/film.mkv",
                "-map", "0:0", "-map", "0:1", "-sn", "-dn", "-c:v", "copy", "-c:a", "aac", "-ac", "2", "-b:a", "192k", "-output_ts_offset", "18", "-f", "hls", "-hls_time", "6",
                "-hls_segment_type", "mpegts", "-hls_list_size", "0", "-hls_flags", "temp_file", "-start_number", "3", "-hls_segment_filename", Path.Combine("/cache/s", "segment%d.ts"),
                Path.Combine("/cache/s", "ffmpeg.m3u8") }, arguments.ToArray());
        }

        [TestMethod]
        public void Arguments_Fragments_CopyFromTheKeyframeIntoOnePiecePerKeyframe()
        {
            var request = new TranscodeRequest("/media/film.mkv", "/cache/s", 2, 6, 0, 1, true, false, [], []) { Fragmented = new FragmentedOutput(20.8m, true), AudioOffsetMs = 250 };

            var arguments = MediaTranscoder.BuildArguments(request).ToList();

            Assert.AreEqual("20.95", arguments[arguments.IndexOf("-ss") + 1]);
            Assert.AreEqual("20.95", arguments[arguments.IndexOf("-output_ts_offset") + 1]);
            Assert.AreEqual("hvc1", arguments[arguments.IndexOf("-tag:v") + 1]);
            Assert.AreEqual("fmp4", arguments[arguments.IndexOf("-hls_segment_type") + 1]);
            Assert.AreEqual("0.1", arguments[arguments.IndexOf("-hls_time") + 1]);
            Assert.AreEqual("0", arguments[arguments.IndexOf("-start_number") + 1]);
            Assert.AreEqual("/cache/s/piece%d.m4s", arguments[arguments.IndexOf("-hls_segment_filename") + 1]);
            CollectionAssert.Contains(arguments, "-noaccurate_seek");

            var first = MediaTranscoder.BuildArguments(new TranscodeRequest("/media/film.mkv", "/cache/s", 0, 6, 0, 1, true, true, [], []) { Fragmented = new FragmentedOutput(0m, false) }).ToList();
            Assert.AreEqual("0", first[first.IndexOf("-ss") + 1]);
            CollectionAssert.DoesNotContain(first, "-noaccurate_seek");
            CollectionAssert.DoesNotContain(first, "-tag:v");
        }

        [TestMethod]
        public async Task Joining_PutsEachPieceIntoTheSegmentOfItsTime_AndPublishesTheFirstInitOnce()
        {
            var plan = KeyframeSegments.Build(Times(0, 10_400, 20_800), TimeSpan.FromSeconds(30))!;
            using var cache = new LibraryTests.TemporaryDirectory();

            // Entered at the second segment: FFmpeg landed one keyframe early, and the index lacks the keyframe at 14 s. Times in units of 1/12800 s.
            var fragments = new PlaybackFragments(cache.Path, 1, 1, plan);
            Directory.CreateDirectory(fragments.RunDirectory);
            File.WriteAllBytes(Path.Combine(fragments.RunDirectory, "init.mp4"), Init(0));
            uint[] times = [0, 132_096, 179_200, 265_216];
            for (var number = 0; number < times.Length; number++)
            {
                File.WriteAllBytes(Path.Combine(fragments.RunDirectory, "piece" + number + ".m4s"), Piece(0, times[number]));
            }

            Assert.IsTrue(await fragments.JoinAsync(false));

            CollectionAssert.AreEqual(Init(0), File.ReadAllBytes(PlaybackFragments.InitPath(cache.Path)));
            Assert.IsFalse(File.Exists(PlaybackFragments.SegmentPath(cache.Path, 0)));
            var joined = File.ReadAllBytes(PlaybackFragments.SegmentPath(cache.Path, 1));
            Assert.AreEqual("styp", Encoding.ASCII.GetString(joined, 4, 4));
            byte[] expected = [.. Fragment(0, times[1]), .. Box("mdat", new byte[32]), .. Fragment(0, times[2]), .. Box("mdat", new byte[32])];
            CollectionAssert.AreEqual(expected, joined[24..]);
            Assert.IsFalse(File.Exists(PlaybackFragments.SegmentPath(cache.Path, 2)), "the next one is not whole yet");

            Assert.IsTrue(await fragments.JoinAsync(true));
            Assert.IsTrue(File.Exists(PlaybackFragments.SegmentPath(cache.Path, 2)));
            Assert.IsEmpty(Directory.GetFiles(fragments.RunDirectory, "piece*"));

            // A later run keeps the published init segment.
            PlaybackFragments.RemoveRuns(cache.Path);
            var later = new PlaybackFragments(cache.Path, 2, 0, plan);
            Directory.CreateDirectory(later.RunDirectory);
            File.WriteAllBytes(Path.Combine(later.RunDirectory, "init.mp4"), Init(1));
            File.WriteAllBytes(Path.Combine(later.RunDirectory, "piece0.m4s"), Piece(1, 0));
            Assert.IsTrue(await later.JoinAsync(true));
            CollectionAssert.AreEqual(Init(0), File.ReadAllBytes(PlaybackFragments.InitPath(cache.Path)));
            Assert.IsTrue(File.Exists(PlaybackFragments.SegmentPath(cache.Path, 0)));
            Assert.IsFalse(Directory.Exists(fragments.RunDirectory));
        }

        [TestMethod]
        public void Playlist_NamesTheInitAndTheRealDurations()
        {
            var plan = KeyframeSegments.Build(Times(0, 10_400, 20_800), TimeSpan.FromSeconds(30))!;

            Assert.AreEqual("#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-TARGETDURATION:11\n#EXT-X-MEDIA-SEQUENCE:0\n#EXT-X-PLAYLIST-TYPE:VOD\n#EXT-X-MAP:URI=\"init.mp4\"\n"
                + "#EXTINF:10.400000,\nsegments/0.m4s\n#EXTINF:10.400000,\nsegments/1.m4s\n#EXTINF:9.200000,\nsegments/2.m4s\n#EXT-X-ENDLIST\n", PlaybackFragments.BuildPlaylist(plan));
        }

        private static HashSet<string> Set(params string[] values) => new(values, StringComparer.OrdinalIgnoreCase);

        [TestMethod]
        public void Segments_KeyframeEverySecond_EndAfterSixSeconds()
        {
            var plan = KeyframeSegments.Build(Times(Enumerable.Range(0, 20).Select(second => second * 1000).ToArray()), TimeSpan.FromSeconds(20));

            Assert.IsNotNull(plan);
            CollectionAssert.AreEqual(Times(0, 6_000, 12_000, 18_000), plan.Segments.Select(segment => segment.Start).ToArray());
            CollectionAssert.AreEqual(Times(6_000, 6_000, 6_000, 2_000), plan.Segments.Select(segment => segment.Duration).ToArray());
            Assert.AreEqual(TimeSpan.FromSeconds(6), plan.Longest);
        }

        [TestMethod]
        public void Segments_LongGaps_FollowTheKeyframesAndKeyframesPastTheEndAreIgnored()
        {
            var plan = KeyframeSegments.Build(Times(80, 10_400, 20_800, 30_000, 45_000), TimeSpan.FromSeconds(25));

            Assert.IsNotNull(plan);
            CollectionAssert.AreEqual(Times(0, 10_400, 20_800), plan.Segments.Select(segment => segment.Start).ToArray());
            CollectionAssert.AreEqual(Times(10_400, 10_400, 4_200), plan.Segments.Select(segment => segment.Duration).ToArray());
            Assert.AreEqual(TimeSpan.FromMilliseconds(10_400), plan.Longest);
        }

        [TestMethod]
        public void Segments_UnusableKeyframes_GiveNull()
        {
            var duration = TimeSpan.FromSeconds(60);

            Assert.IsNull(KeyframeSegments.Build([], duration), "no keyframes");
            Assert.IsNull(KeyframeSegments.Build(Times(600, 10_000), TimeSpan.FromSeconds(15)), "first keyframe too late");
            Assert.IsNull(KeyframeSegments.Build(Times(0, 25_000, 35_000, 45_000, 55_000), duration), "gap of 25 seconds");
            Assert.IsNull(KeyframeSegments.Build(Times(0, 10_000), duration), "last segment too long");
        }

        [TestMethod]
        [DataRow(0)]
        [DataRow(1)]
        public async Task Fragments_BothBoxVersions_GiveTheVideoTrackAndItsDecodeTime(int version)
        {
            var track = await Fmp4Fragments.ReadVideoTrackAsync(new OneByteStream(Init((byte)version)), CancellationToken.None);

            Assert.IsNotNull(track);
            Assert.AreEqual(new Fmp4VideoTrack(2, 12_800), track);
            var time = await Fmp4Fragments.ReadDecodeTimeAsync(new OneByteStream(Piece((byte)version, 133_120)), track, CancellationToken.None);
            Assert.AreEqual(10.4, time);
        }

        [TestMethod]
        public async Task Fragments_Copy_KeepsOnlyMoofAndMdatAndSizesAnOpenMdat()
        {
            var moof = Fragment(0, 0);
            var mdat = Box("mdat", [1, 2, 3, 4, 5]);
            var open = mdat.ToArray();
            BinaryPrimitives.WriteUInt32BigEndian(open, 0);
            byte[] large = [0, 0, 0, 1, .. "mdat"u8, 0, 0, 0, 0, 0, 0, 0, 18, 8, 9];

            var output = new MemoryStream();
            Assert.IsTrue(await Fmp4Fragments.CopyFragmentsAsync(new OneByteStream([.. Box("styp", new byte[8]), .. Box("sidx", new byte[24]), .. moof, .. large]), output, CancellationToken.None));
            Assert.IsTrue(await Fmp4Fragments.CopyFragmentsAsync(new MemoryStream([.. moof, .. open]), output, CancellationToken.None));

            byte[] expected = [.. moof, .. large, .. moof, .. mdat];
            CollectionAssert.AreEqual(expected, output.ToArray());
        }

        [TestMethod]
        public async Task Fragments_CutOffOrLyingSizes_GiveNullOrFalse()
        {
            var init = Init(0);
            var track = new Fmp4VideoTrack(2, 12_800);
            var piece = Piece(0, 0);
            for (var length = 0; length < init.Length; length++)
            {
                Assert.IsNull(await Fmp4Fragments.ReadVideoTrackAsync(new MemoryStream(init[..length]), CancellationToken.None), "init cut at " + length);
            }

            for (var length = 0; length < piece.Length; length++)
            {
                var output = new MemoryStream();
                Assert.IsFalse(await Fmp4Fragments.CopyFragmentsAsync(new MemoryStream(piece[..length]), output, CancellationToken.None), "piece cut at " + length);
                Assert.AreEqual(0, output.Length);
            }

            byte[] huge = [0, 0, 0, 1, .. "moof"u8, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xF0];
            byte[] tiny = [0, 0, 0, 4, .. "moof"u8];
            foreach (var damaged in new[] { huge, tiny })
            {
                Assert.IsNull(await Fmp4Fragments.ReadDecodeTimeAsync(new MemoryStream(damaged), track, CancellationToken.None));
                Assert.IsFalse(await Fmp4Fragments.CopyFragmentsAsync(new MemoryStream(damaged), new MemoryStream(), CancellationToken.None));
            }

            // Any single damaged byte may still read, but never throws.
            for (var index = 0; index < init.Length; index++)
            {
                var damaged = init.ToArray();
                damaged[index] = 0xFF;
                await Fmp4Fragments.ReadVideoTrackAsync(new MemoryStream(damaged), CancellationToken.None);
            }

            for (var index = 0; index < piece.Length; index++)
            {
                var damaged = piece.ToArray();
                damaged[index] = 0xFF;
                await Fmp4Fragments.ReadDecodeTimeAsync(new MemoryStream(damaged), track, CancellationToken.None);
                await Fmp4Fragments.CopyFragmentsAsync(new MemoryStream(damaged), new MemoryStream(), CancellationToken.None);
            }
        }

        [TestMethod]
        public async Task HlsPieces_RealFfmpeg_KeyframeTimesAndDecodeTimesAgree()
        {
            // Opt-in: JULARR_TEST_FFMPEG names an ffmpeg executable; ffprobe stands beside it.
            if (Environment.GetEnvironmentVariable("JULARR_TEST_FFMPEG") is not { Length: > 0 } ffmpeg)
            {
                Assert.Inconclusive("JULARR_TEST_FFMPEG is not configured.");
                return;
            }

            var ffprobe = Path.Combine(Path.GetDirectoryName(ffmpeg)!, OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe");
            using var media = new LibraryTests.TemporaryDirectory();
            var input = Path.Combine(media.Path, "clip.mkv");
            await RunAsync(ffmpeg, "-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "testsrc=size=320x180:rate=25", "-f", "lavfi", "-i", "sine=frequency=440",
                "-t", "40", "-c:v", "libx264", "-g", "250", "-r", "25", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest", input);

            // The index names the keyframes ffprobe finds by reading the whole file.
            IReadOnlyList<TimeSpan>? keyframes;
            await using (var stream = File.OpenRead(input))
            {
                keyframes = await MkvKeyframes.ReadAsync(stream, CancellationToken.None);
            }

            Assert.IsNotNull(keyframes);
            var probed = (await RunAsync(ffprobe, "-v", "error", "-select_streams", "v:0", "-show_entries", "packet=pts_time,flags", "-of", "csv=p=0", input))
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(line => line.Split(','))
                .Where(fields => fields.Length > 1 && fields[1].StartsWith('K'))
                .Select(fields => double.Parse(fields[0], CultureInfo.InvariantCulture))
                .ToList();
            Assert.HasCount(probed.Count, keyframes);
            for (var index = 0; index < probed.Count; index++)
            {
                Assert.AreEqual(probed[index], keyframes[index].TotalSeconds, 0.005);
            }

            // Pieces from the start, and again entered at the second keyframe as after a seek.
            foreach (var from in new[] { TimeSpan.Zero, keyframes[1] })
            {
                using var output = new LibraryTests.TemporaryDirectory();
                var seconds = from.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
                await RunAsync(ffmpeg, "-hide_banner", "-loglevel", "error", "-nostdin", "-ss", seconds, "-i", input, "-map", "0:v:0", "-map", "0:a:0", "-c:v", "copy", "-c:a", "copy",
                    "-output_ts_offset", seconds, "-f", "hls", "-hls_time", "0.001", "-hls_segment_type", "fmp4", "-hls_fmp4_init_filename", "init.mp4",
                    "-hls_segment_options", "movflags=+frag_discont", "-hls_list_size", "0", "-hls_flags", "temp_file",
                    "-hls_segment_filename", Path.Combine(output.Path, "piece%d.m4s"), Path.Combine(output.Path, "ffmpeg.m3u8"));

                Fmp4VideoTrack? track;
                await using (var init = File.OpenRead(Path.Combine(output.Path, "init.mp4")))
                {
                    track = await Fmp4Fragments.ReadVideoTrackAsync(init, CancellationToken.None);
                }

                Assert.IsNotNull(track);
                var pieces = Directory.GetFiles(output.Path, "piece*.m4s");
                Assert.IsTrue(pieces.Length >= keyframes.Count(time => time >= from), "a piece per keyframe");
                foreach (var path in pieces)
                {
                    await using var piece = File.OpenRead(path);
                    var time = await Fmp4Fragments.ReadDecodeTimeAsync(piece, track, CancellationToken.None);
                    Assert.IsNotNull(time, path);
                    Assert.IsTrue(keyframes.Any(keyframe => Math.Abs(keyframe.TotalSeconds - time.Value) <= 0.3), $"{Path.GetFileName(path)} begins at {time} after seeking to {seconds}");
                    Assert.IsTrue(await Fmp4Fragments.CopyFragmentsAsync(piece, Stream.Null, CancellationToken.None), path);
                }
            }
        }

        [TestMethod]
        public async Task HlsFragmented_RealFfmpeg_PlayedThroughAndAfterASeek_GiveTheSameSegments()
        {
            // Opt-in: JULARR_TEST_FFMPEG names an ffmpeg executable with libx265; ffprobe stands beside it.
            if (Environment.GetEnvironmentVariable("JULARR_TEST_FFMPEG") is not { Length: > 0 } ffmpeg)
            {
                Assert.Inconclusive("JULARR_TEST_FFMPEG is not configured.");
                return;
            }

            var ffprobe = Path.Combine(Path.GetDirectoryName(ffmpeg)!, OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe");
            using var media = new LibraryTests.TemporaryDirectory();
            using var cache = new LibraryTests.TemporaryDirectory();
            var input = Path.Combine(media.Path, "clip.mkv");
            await RunAsync(ffmpeg, "-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "testsrc=size=320x180:rate=25", "-f", "lavfi", "-i", "sine=frequency=440",
                "-t", "40", "-c:v", "libx265", "-x265-params", "keyint=250:min-keyint=250:scenecut=0:log-level=error", "-r", "25", "-pix_fmt", "yuv420p", "-c:a", "flac", "-shortest", input);

            KeyframeSegments? plan;
            await using (var stream = File.OpenRead(input))
            {
                plan = KeyframeSegments.Build((await MkvKeyframes.ReadAsync(stream, CancellationToken.None))!, TimeSpan.FromSeconds(40));
            }

            Assert.IsNotNull(plan);
            Assert.HasCount(4, plan.Segments);

            // Video copied, sound converted to AC-3, whose init segment needs sound in the first piece.
            using var transcodes = new PlaybackTranscodes(new MediaTranscoder { ExecutablePath = ffmpeg },
                Microsoft.Extensions.Options.Options.Create(new Jularr.Backend.Service.Core.MediaOptions { TranscodeCachePath = cache.Path, MaxTranscodes = 1 }));
            PlaybackTranscodeSource Source(Guid id, long resumeMs) => new(id, 7, new StorageInput(input, null), 0, 1, true, false, 40_000)
            {
                Segments = plan,
                IsHevc = true,
                ResumeMs = resumeMs,
                AudioEncoder = "ac3"
            };

            var through = Guid.NewGuid();
            transcodes.Register(Source(through, 0));
            var init = await transcodes.GetInitAsync(through, 7, CancellationToken.None);
            var played = new List<string>();
            var times = new List<double>();
            for (var index = 0; index < plan.Segments.Count; index++)
            {
                played.Add(await transcodes.GetFragmentAsync(through, 7, index, CancellationToken.None));
                times.Add(await DecodeTimeAsync(init, played[index]));
                Assert.AreEqual(plan.Segments[index].Start.TotalSeconds, times[index], 0.3, "segment " + index);
            }

            Assert.IsTrue(File.ReadAllBytes(init).AsSpan().IndexOf("hvc1"u8) >= 0, "Apple needs the hvc1 tag");

            // Every picture of the source once, unchanged: copied, not encoded again.
            var whole = Path.Combine(media.Path, "whole.mp4");
            File.WriteAllBytes(whole, [.. File.ReadAllBytes(init), .. played.SelectMany(path => File.ReadAllBytes(path))]);
            CollectionAssert.AreEqual(await PacketsAsync(ffprobe, input, "v:0", "size"), await PacketsAsync(ffprobe, whole, "v:0", "size"));

            // Entered at the third segment, as a resume does: the same place, the sound with it.
            var seek = Guid.NewGuid();
            transcodes.Register(Source(seek, 22_000));
            var seekInit = await transcodes.GetInitAsync(seek, 7, CancellationToken.None);
            var entered = await transcodes.GetFragmentAsync(seek, 7, 2, CancellationToken.None);

            // The first run's init segment serves the whole session, wherever that run began: both must place the tracks alike and delay none.
            var fromStart = EditLists(File.ReadAllBytes(init));
            var fromSeek = EditLists(File.ReadAllBytes(seekInit));
            Assert.HasCount(2, fromStart);
            Assert.HasCount(2, fromSeek);
            for (var track = 0; track < fromStart.Count; track++)
            {
                CollectionAssert.AreEqual(fromStart[track], fromSeek[track], "edit list of track " + track);
                AssertNoEmptyEdit(fromStart[track]);
            }

            Assert.AreEqual(times[2], await DecodeTimeAsync(seekInit, entered), 0.1);
            var part = Path.Combine(media.Path, "part.mp4");
            File.WriteAllBytes(part, [.. File.ReadAllBytes(seekInit), .. File.ReadAllBytes(entered)]);
            var sound = await PacketsAsync(ffprobe, part, "a:0", "pts_time");
            Assert.AreEqual(times[2], double.Parse(sound[0], CultureInfo.InvariantCulture), 0.5);
            var last = await transcodes.GetFragmentAsync(seek, 7, 3, CancellationToken.None);
            Assert.AreEqual(times[3], await DecodeTimeAsync(seekInit, last), 0.1);
        }

        // The elst box of every track of an init segment, empty for a track without one.
        private static List<byte[]> EditLists(byte[] init) => Children(Children(init, "moov").Single(), "trak")
            .Select(trak => Children(trak, "edts").SelectMany(edts => Children(edts, "elst")).SingleOrDefault() ?? []).ToList();

        private static IEnumerable<byte[]> Children(byte[] data, string type)
        {
            for (var offset = 0; offset + 8 <= data.Length;)
            {
                var size = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset));
                Assert.IsTrue(size >= 8 && size <= data.Length - offset, "box size");
                if (Encoding.ASCII.GetString(data, offset + 4, 4) == type)
                {
                    yield return data[(offset + 8)..(offset + size)];
                }

                offset += size;
            }
        }

        // An entry with media time -1 is an empty edit: it shifts its track.
        private static void AssertNoEmptyEdit(byte[] editList)
        {
            if (editList.Length == 0)
            {
                return;
            }

            var isWide = editList[0] == 1;
            var count = BinaryPrimitives.ReadUInt32BigEndian(editList.AsSpan(4));
            for (var entry = 0; entry < count; entry++)
            {
                var at = 8 + entry * (isWide ? 20 : 12);
                var mediaTime = isWide ? BinaryPrimitives.ReadInt64BigEndian(editList.AsSpan(at + 8)) : BinaryPrimitives.ReadInt32BigEndian(editList.AsSpan(at + 4));
                Assert.AreNotEqual(-1L, mediaTime);
            }
        }

        private static async Task<double> DecodeTimeAsync(string initPath, string segmentPath)
        {
            await using var init = File.OpenRead(initPath);
            var track = await Fmp4Fragments.ReadVideoTrackAsync(init, CancellationToken.None);
            Assert.IsNotNull(track);
            await using var segment = File.OpenRead(segmentPath);
            var time = await Fmp4Fragments.ReadDecodeTimeAsync(segment, track, CancellationToken.None);
            Assert.IsNotNull(time, segmentPath);
            return time.Value;
        }

        private static async Task<List<string>> PacketsAsync(string ffprobe, string path, string stream, string entry) =>
            [.. (await RunAsync(ffprobe, "-v", "error", "-select_streams", stream, "-show_entries", "packet=" + entry, "-of", "csv=p=0", path))
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(line => line.TrimEnd(','))];

        private static async Task<string> RunAsync(string executable, params string[] arguments)
        {
            var start = new ProcessStartInfo(executable) { RedirectStandardOutput = true, UseShellExecute = false };
            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }

            using var process = Process.Start(start)!;
            var output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.AreEqual(0, process.ExitCode, executable);
            return output;
        }

        private static byte[] Box(string type, params byte[][] parts)
        {
            var content = parts.SelectMany(part => part).ToArray();
            var header = new byte[8];
            BinaryPrimitives.WriteUInt32BigEndian(header, (uint)(content.Length + 8));
            Encoding.ASCII.GetBytes(type, header.AsSpan(4));
            return [.. header, .. content];
        }

        private static byte[] Word(uint value)
        {
            var bytes = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
            return bytes;
        }

        // Version and flags, the two times (32 or 64 bits each), then the number.
        private static byte[] Timed(string type, byte version, uint number) => Box(type, [version, 0, 0, 0], new byte[version == 1 ? 16 : 8], Word(number), new byte[8]);

        // An audio track in front of the video track.
        private static byte[] Init(byte version)
        {
            byte[] Track(uint id, uint timescale, string handler) => Box("trak", Timed("tkhd", version, id),
                Box("mdia", Timed("mdhd", version, timescale), Box("hdlr", new byte[8], Encoding.ASCII.GetBytes(handler), new byte[13])));

            return [.. Box("ftyp", new byte[12]), .. Box("moov", Box("mvhd", new byte[100]), Track(1, 48_000, "soun"), Track(2, 12_800, "vide"))];
        }

        private static byte[] Fragment(byte version, uint time)
        {
            byte[] Run(uint track, uint start) => Box("traf", Box("tfhd", new byte[4], Word(track)),
                Box("tfdt", [version, 0, 0, 0], new byte[version == 1 ? 4 : 0], Word(start)));

            return Box("moof", Box("mfhd", new byte[8]), Run(1, 7), Run(2, time));
        }

        private static byte[] Piece(byte version, uint time) => [.. Box("styp", new byte[8]), .. Fragment(version, time), .. Box("mdat", new byte[32])];

        [TestMethod]
        public async Task Keyframes_CuesBehindTheClusters_AreFoundThroughTheSeekHead()
        {
            var file = Mkv(Cues((0, 2), (10_400, 2), (20_800, 2)));

            var times = await MkvKeyframes.ReadAsync(new MemoryStream(file), CancellationToken.None);

            Assert.IsNotNull(times);
            CollectionAssert.AreEqual(Times(0, 10_400, 20_800), times.ToArray());
        }

        [TestMethod]
        public async Task Keyframes_CuesBeforeTheClustersInAnOpenSegment_AreFoundWithoutASeekHead()
        {
            var file = Mkv(Cues((0, 2), (4_000, 2)), cuesFirst: true, openSegment: true, scale: 2_000_000);

            var times = await MkvKeyframes.ReadAsync(new MemoryStream(file), CancellationToken.None);

            Assert.IsNotNull(times);
            CollectionAssert.AreEqual(Times(0, 8_000), times.ToArray());
        }

        [TestMethod]
        public async Task Keyframes_OtherTracks_AreLeftOutAndTheRestIsSortedOnce()
        {
            // Track 1 is audio, 2 the first video, 3 a second video.
            var file = Mkv(Cues((6_000, 2), (1_000, 1), (0, 2), (2_000, 3), (6_000, 2)));

            var times = await MkvKeyframes.ReadAsync(new MemoryStream(file), CancellationToken.None);

            Assert.IsNotNull(times);
            CollectionAssert.AreEqual(Times(0, 6_000), times.ToArray());
        }

        [TestMethod]
        public async Task Keyframes_ShortReads_GiveTheSameTimes()
        {
            var file = Mkv(Cues((0, 2), (10_400, 2)));

            var times = await MkvKeyframes.ReadAsync(new OneByteStream(file), CancellationToken.None);

            Assert.IsNotNull(times);
            CollectionAssert.AreEqual(Times(0, 10_400), times.ToArray());
        }

        [TestMethod]
        public async Task Keyframes_CutOffOrDamaged_GiveNullAndNeverThrow()
        {
            var file = Mkv(Cues((0, 2), (10_400, 2)));
            for (var length = 0; length < file.Length; length++)
            {
                Assert.IsNull(await MkvKeyframes.ReadAsync(new MemoryStream(file[..length]), CancellationToken.None), "cut at " + length);
            }

            // Any single damaged byte may still read, but never throws.
            for (var index = 0; index < file.Length; index++)
            {
                foreach (var value in (byte[])[0x00, 0x01, 0x7F, 0xFF])
                {
                    var damaged = file.ToArray();
                    damaged[index] = value;
                    await MkvKeyframes.ReadAsync(new MemoryStream(damaged), CancellationToken.None);
                }
            }
        }

        [TestMethod]
        public async Task Keyframes_NoIndexHugeSizesAndHugeCounts_GiveNull()
        {
            byte[] huge = [0x1C, 0x53, 0xBB, 0x6B, 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xF0];
            var tooMany = Element(0x1C53BB6B, Enumerable.Range(0, 100_001).Select(index => CuePoint((ulong)index, 2)).ToArray());
            var files = new (string Name, byte[] File)[]
            {
                ("not matroska", Encoding.ASCII.GetBytes("....ftypisom and then some more")),
                ("no cues", Mkv([])),
                ("no video cue", Mkv(Cues((0, 1)))),
                ("cues size past the end", Mkv(huge, cuesFirst: true)),
                ("time overflow", Mkv(Cues((0, 2), (ulong.MaxValue, 2)))),
                ("too many cue points", Mkv(tooMany))
            };

            foreach (var (name, file) in files)
            {
                Assert.IsNull(await MkvKeyframes.ReadAsync(new MemoryStream(file), CancellationToken.None), name);
            }
        }

        private static TimeSpan[] Times(params int[] milliseconds) => milliseconds.Select(value => TimeSpan.FromMilliseconds(value)).ToArray();

        // A tiny Matroska file: seek head, info, tracks, one cluster, cues (or the cues in front of the cluster, without a seek head).
        internal static byte[] Mkv(byte[] cues, bool cuesFirst = false, bool openSegment = false, ulong? scale = null)
        {
            var info = Element(0x1549A966, scale is { } value ? Number(0x2AD7B1, value) : []);
            var tracks = Element(0x1654AE6B, Track(1, 2), Track(2, 1), Track(3, 1));
            var cluster = Element(0x1F43B675, new byte[64]);

            // Fixed-width positions, so the seek head has the same length whatever it points to.
            byte[] SeekHead(ulong infoAt, ulong tracksAt, ulong cuesAt) => Element(0x114D9B74,
                Seek(0x1549A966, infoAt), Seek(0x1654AE6B, tracksAt), Seek(0x1C53BB6B, cuesAt));

            byte[] content;
            if (cuesFirst)
            {
                content = [.. info, .. tracks, .. cues, .. cluster];
            }
            else
            {
                var infoAt = (ulong)SeekHead(0, 0, 0).Length;
                var tracksAt = infoAt + (ulong)info.Length;
                var cuesAt = tracksAt + (ulong)tracks.Length + (ulong)cluster.Length;
                content = cues.Length == 0
                    ? [.. info, .. tracks, .. cluster]
                    : [.. SeekHead(infoAt, tracksAt, cuesAt), .. info, .. tracks, .. cluster, .. cues];
            }

            var header = Element(0x1A45DFA3, Element(0x4282, Encoding.ASCII.GetBytes("matroska")));
            var segment = openSegment ? [0x18, 0x53, 0x80, 0x67, 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, .. content] : Element(0x18538067, content);
            return [.. header, .. segment];
        }

        private static byte[] Track(ulong number, ulong type) => Element(0xAE, Number(0xD7, number), Number(0x83, type));

        private static byte[] Seek(uint id, ulong position)
        {
            var fixedPosition = new byte[8];
            BinaryPrimitives.WriteUInt64BigEndian(fixedPosition, position);
            return Element(0x4DBB, Number(0x53AB, id), Element(0x53AC, fixedPosition));
        }

        internal static byte[] Cues(params (ulong Time, ulong Track)[] points) =>
            Element(0x1C53BB6B, points.Select(point => CuePoint(point.Time, point.Track)).ToArray());

        private static byte[] CuePoint(ulong time, ulong track) => Element(0xBB, Number(0xB3, time), Element(0xB7, Number(0xF7, track)));

        private static byte[] Number(uint id, ulong value)
        {
            var bytes = new byte[8];
            BinaryPrimitives.WriteUInt64BigEndian(bytes, value);
            var skip = 0;
            while (skip < 7 && bytes[skip] == 0)
            {
                skip++;
            }

            return Element(id, bytes[skip..]);
        }

        // Short sizes in one byte, longer ones in eight.
        private static byte[] Element(uint id, params byte[][] parts)
        {
            var content = parts.SelectMany(part => part).ToArray();
            var idBytes = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(idBytes, id);
            var size = new byte[8];
            BinaryPrimitives.WriteUInt64BigEndian(size, (ulong)content.Length);
            size[0] = 1;
            byte[] sizeBytes = content.Length < 127 ? [(byte)(0x80 | content.Length)] : size;
            return [.. idBytes.SkipWhile(value => value == 0), .. sizeBytes, .. content];
        }

        // Like a network stream: every read returns one byte.
        private sealed class OneByteStream(byte[] content) : MemoryStream(content)
        {
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
                base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], cancellationToken);
        }
    }
}
