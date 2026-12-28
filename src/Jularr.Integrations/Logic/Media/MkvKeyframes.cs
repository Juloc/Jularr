using System.Numerics;

namespace Jularr.Integrations.Logic.Media
{
    // The keyframe times of a Matroska file's video, read from its index (Cues) without reading the clusters.
    // The file is untrusted: sizes, counts and offsets are checked, and anything odd gives null. Only cancellation and the stream's own I/O errors throw.
    internal static class MkvKeyframes
    {
        private const uint EbmlId = 0x1A45DFA3;
        private const uint SegmentId = 0x18538067;
        private const uint SeekHeadId = 0x114D9B74;
        private const uint SeekId = 0x4DBB;
        private const uint SeekTargetId = 0x53AB;
        private const uint SeekPositionId = 0x53AC;
        private const uint InfoId = 0x1549A966;
        private const uint TimestampScaleId = 0x2AD7B1;
        private const uint TracksId = 0x1654AE6B;
        private const uint TrackEntryId = 0xAE;
        private const uint TrackNumberId = 0xD7;
        private const uint TrackTypeId = 0x83;
        private const uint CuesId = 0x1C53BB6B;
        private const uint CuePointId = 0xBB;
        private const uint CueTimeId = 0xB3;
        private const uint CueTrackPositionsId = 0xB7;
        private const uint CueTrackId = 0xF7;
        private const uint ClusterId = 0x1F43B675;
        private const ulong VideoTrackType = 1;

        // An id of up to four bytes and a size of up to eight.
        private const int HeaderBytes = 12;
        private const int MaximumTopElements = 1000;
        private const int MaximumElements = 1_000_000;
        private const int MaximumMetadataBytes = 4 * 1024 * 1024;
        private const int MaximumCueBytes = 16 * 1024 * 1024;
        private const int MaximumCuePoints = 100_000;
        private const ulong DefaultTimestampScale = 1_000_000;
        private const ulong MaximumTimestampScale = 1_000_000_000;
        private const ulong MaximumNanoseconds = 100UL * 86_400 * 1_000_000_000;

        // A known size never reaches past the end it was read against.
        private readonly record struct Element(uint Id, long DataStart, long? Size);

        public static async Task<IReadOnlyList<TimeSpan>?> ReadAsync(Stream seekable, CancellationToken ct)
        {
            if (!seekable.CanSeek)
            {
                return null;
            }

            var length = seekable.Length;
            if (await HeaderAsync(seekable, 0, length, ct) is not { Id: EbmlId, Size: { } headerSize } header
                || await HeaderAsync(seekable, header.DataStart + headerSize, length, ct) is not { Id: SegmentId } segment)
            {
                return null;
            }

            var segmentStart = segment.DataStart;
            var segmentEnd = segment.Size is { } segmentSize ? segmentStart + segmentSize : length;

            // What stands in front of the first cluster, and where the seek heads say the rest is.
            var found = new Dictionary<uint, Element>();
            var seeks = new Dictionary<uint, ulong>();
            var position = segmentStart;
            for (var walked = 0; position < segmentEnd; walked++)
            {
                if (walked == MaximumTopElements || await HeaderAsync(seekable, position, segmentEnd, ct) is not { } element)
                {
                    return null;
                }

                if (element.Id == ClusterId)
                {
                    break;
                }

                if (element.Size is not { } size)
                {
                    return null;
                }

                if (element.Id == SeekHeadId)
                {
                    if (await ContentAsync(seekable, element, MaximumMetadataBytes, ct) is not { } content || !ReadSeeks(content, seeks))
                    {
                        return null;
                    }
                }
                else if (element.Id is InfoId or TracksId or CuesId)
                {
                    found.TryAdd(element.Id, element);
                }

                position = element.DataStart + size;
            }

            // One further seek head, as some writers put the entry for the index into one at the end.
            foreach (var id in (uint[])[SeekHeadId, InfoId, TracksId, CuesId])
            {
                if (found.ContainsKey(id) || !seeks.TryGetValue(id, out var offset))
                {
                    continue;
                }

                if (offset >= (ulong)(segmentEnd - segmentStart)
                    || await HeaderAsync(seekable, segmentStart + (long)offset, segmentEnd, ct) is not { Size: not null } target
                    || target.Id != id)
                {
                    return null;
                }

                if (id != SeekHeadId)
                {
                    found.Add(id, target);
                }
                else if (await ContentAsync(seekable, target, MaximumMetadataBytes, ct) is not { } content || !ReadSeeks(content, seeks))
                {
                    return null;
                }
            }

            var scale = DefaultTimestampScale;
            if (found.TryGetValue(InfoId, out var info))
            {
                if (await ContentAsync(seekable, info, MaximumMetadataBytes, ct) is not { } content || ReadTimestampScale(content) is not { } read)
                {
                    return null;
                }

                scale = read;
            }

            if (!found.TryGetValue(TracksId, out var tracks) || await ContentAsync(seekable, tracks, MaximumMetadataBytes, ct) is not { } trackBytes
                || ReadVideoTrack(trackBytes) is not { } video
                || !found.TryGetValue(CuesId, out var cues) || await ContentAsync(seekable, cues, MaximumCueBytes, ct) is not { } cueBytes)
            {
                return null;
            }

            return ReadCues(cueBytes, video, scale);
        }

        private static async Task<Element?> HeaderAsync(Stream stream, long position, long end, CancellationToken ct)
        {
            if (position < 0 || position >= end)
            {
                return null;
            }

            var buffer = new byte[(int)Math.Min(HeaderBytes, end - position)];
            stream.Position = position;
            if (await stream.ReadAtLeastAsync(buffer, buffer.Length, false, ct) < buffer.Length || !TryHeader(buffer, out var id, out var size, out var used))
            {
                return null;
            }

            var dataStart = position + used;
            if (size is not { } known)
            {
                return new Element(id, dataStart, null);
            }

            return known <= (ulong)(end - dataStart) ? new Element(id, dataStart, (long)known) : null;
        }

        private static async Task<byte[]?> ContentAsync(Stream stream, Element element, int maximum, CancellationToken ct)
        {
            if (element.Size is not { } size || size > maximum)
            {
                return null;
            }

            var content = new byte[(int)size];
            stream.Position = element.DataStart;
            return await stream.ReadAtLeastAsync(content, content.Length, false, ct) < content.Length ? null : content;
        }

        private static bool ReadSeeks(ReadOnlySpan<byte> data, Dictionary<uint, ulong> seeks)
        {
            var budget = MaximumElements;
            var offset = 0;
            while (offset < data.Length)
            {
                if (!TryChild(data, ref offset, ref budget, out var id, out var seek))
                {
                    return false;
                }

                if (id != SeekId)
                {
                    continue;
                }

                ulong target = 0;
                ulong? position = null;
                var inner = 0;
                while (inner < seek.Length)
                {
                    if (!TryChild(seek, ref inner, ref budget, out var child, out var content) || !TryNumber(content, out var number))
                    {
                        return false;
                    }

                    if (child == SeekTargetId)
                    {
                        target = number;
                    }
                    else if (child == SeekPositionId)
                    {
                        position = number;
                    }
                }

                if (target is > 0 and <= uint.MaxValue && position is { } value)
                {
                    seeks.TryAdd((uint)target, value);
                }
            }

            return true;
        }

        private static ulong? ReadTimestampScale(ReadOnlySpan<byte> data)
        {
            var budget = MaximumElements;
            var offset = 0;
            var scale = DefaultTimestampScale;
            while (offset < data.Length)
            {
                if (!TryChild(data, ref offset, ref budget, out var id, out var content))
                {
                    return null;
                }

                if (id == TimestampScaleId && (!TryNumber(content, out scale) || scale is 0 or > MaximumTimestampScale))
                {
                    return null;
                }
            }

            return scale;
        }

        // The number of the first video track.
        private static ulong? ReadVideoTrack(ReadOnlySpan<byte> data)
        {
            var budget = MaximumElements;
            var offset = 0;
            while (offset < data.Length)
            {
                if (!TryChild(data, ref offset, ref budget, out var id, out var entry))
                {
                    return null;
                }

                if (id != TrackEntryId)
                {
                    continue;
                }

                ulong number = 0;
                ulong type = 0;
                var inner = 0;
                while (inner < entry.Length)
                {
                    if (!TryChild(entry, ref inner, ref budget, out var child, out var content)
                        || child == TrackNumberId && !TryNumber(content, out number)
                        || child == TrackTypeId && !TryNumber(content, out type))
                    {
                        return null;
                    }
                }

                if (type == VideoTrackType)
                {
                    return number == 0 ? null : number;
                }
            }

            return null;
        }

        private static IReadOnlyList<TimeSpan>? ReadCues(ReadOnlySpan<byte> data, ulong videoTrack, ulong scale)
        {
            var times = new SortedSet<TimeSpan>();
            var budget = MaximumElements;
            var points = 0;
            var offset = 0;
            while (offset < data.Length)
            {
                if (!TryChild(data, ref offset, ref budget, out var id, out var point))
                {
                    return null;
                }

                if (id != CuePointId)
                {
                    continue;
                }

                if (++points > MaximumCuePoints)
                {
                    return null;
                }

                ulong? time = null;
                var isVideo = false;
                var inner = 0;
                while (inner < point.Length)
                {
                    if (!TryChild(point, ref inner, ref budget, out var child, out var content))
                    {
                        return null;
                    }

                    if (child == CueTimeId)
                    {
                        if (!TryNumber(content, out var value))
                        {
                            return null;
                        }

                        time = value;
                    }
                    else if (child == CueTrackPositionsId)
                    {
                        var deepest = 0;
                        while (deepest < content.Length)
                        {
                            ulong track = 0;
                            if (!TryChild(content, ref deepest, ref budget, out var field, out var bytes) || field == CueTrackId && !TryNumber(bytes, out track))
                            {
                                return null;
                            }

                            isVideo |= field == CueTrackId && track == videoTrack;
                        }
                    }
                }

                if (time is not { } cueTime || cueTime > MaximumNanoseconds / scale)
                {
                    return null;
                }

                if (isVideo)
                {
                    times.Add(TimeSpan.FromTicks((long)(cueTime * scale / TimeSpan.NanosecondsPerTick)));
                }
            }

            return times.Count == 0 ? null : [.. times];
        }

        // The next child element of a parent held in memory.
        private static bool TryChild(ReadOnlySpan<byte> data, scoped ref int offset, scoped ref int budget, out uint id, out ReadOnlySpan<byte> content)
        {
            content = default;
            if (!TryHeader(data[offset..], out id, out var size, out var used) || --budget < 0 || size is not { } known || known > (ulong)(data.Length - offset - used))
            {
                return false;
            }

            content = data.Slice(offset + used, (int)known);
            offset += used + (int)known;
            return true;
        }

        // Id and size of an element; a size of all ones means unknown (null).
        private static bool TryHeader(ReadOnlySpan<byte> data, out uint id, out ulong? size, out int used)
        {
            id = 0;
            size = null;
            used = 0;
            if (data.IsEmpty || data[0] == 0)
            {
                return false;
            }

            var idLength = BitOperations.LeadingZeroCount((uint)data[0]) - 23;
            if (idLength > 4 || data.Length <= idLength || data[idLength] == 0)
            {
                return false;
            }

            for (var index = 0; index < idLength; index++)
            {
                id = id << 8 | data[index];
            }

            var sizeLength = BitOperations.LeadingZeroCount((uint)data[idLength]) - 23;
            if (data.Length < idLength + sizeLength)
            {
                return false;
            }

            ulong value = (ulong)(data[idLength] & 0xFF >> sizeLength);
            for (var index = 1; index < sizeLength; index++)
            {
                value = value << 8 | data[idLength + index];
            }

            size = value == (1UL << 7 * sizeLength) - 1 ? null : value;
            used = idLength + sizeLength;
            return true;
        }

        private static bool TryNumber(ReadOnlySpan<byte> data, out ulong value)
        {
            value = 0;
            if (data.Length > 8)
            {
                return false;
            }

            foreach (var item in data)
            {
                value = value << 8 | item;
            }

            return true;
        }
    }
}
