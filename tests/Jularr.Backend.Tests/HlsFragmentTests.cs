using System.Buffers.Binary;
using System.Text;
using Jularr.Backend.Logic.Playback;
using Jularr.Integrations.Logic.Media;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class HlsFragmentTests
    {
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
        private static byte[] Mkv(byte[] cues, bool cuesFirst = false, bool openSegment = false, ulong? scale = null)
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

        private static byte[] Cues(params (ulong Time, ulong Track)[] points) =>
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
