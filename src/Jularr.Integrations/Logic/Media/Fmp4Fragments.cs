using System.Buffers;
using System.Buffers.Binary;

namespace Jularr.Integrations.Logic.Media
{
    // The video track of an init segment: its number and the units per second of its times.
    internal sealed record Fmp4VideoTrack(uint Id, uint Timescale);

    // What Jularr needs of the fragmented MP4 pieces FFmpeg writes. Streams must be seekable; cut off or lying sizes give null or false.
    internal static class Fmp4Fragments
    {
        private const uint Moov = 0x6D6F6F76;
        private const uint Trak = 0x7472616B;
        private const uint Tkhd = 0x746B6864;
        private const uint Mdia = 0x6D646961;
        private const uint Mdhd = 0x6D646864;
        private const uint Hdlr = 0x68646C72;
        private const uint Vide = 0x76696465;
        private const uint Moof = 0x6D6F6F66;
        private const uint Traf = 0x74726166;
        private const uint Tfhd = 0x74666864;
        private const uint Tfdt = 0x74666474;
        private const uint Mdat = 0x6D646174;

        // A header with a 64-bit size.
        private const int LongHeader = 16;
        private const int MaximumBoxes = 10_000;
        private const int MaximumMetadataBytes = 4 * 1024 * 1024;
        private const int CopyBytes = 81920;

        // ToEnd marks a size of 0: the box runs to the end of its file.
        private readonly record struct Box(uint Type, long Start, long DataStart, long End, bool ToEnd);

        public static async Task<Fmp4VideoTrack?> ReadVideoTrackAsync(Stream init, CancellationToken ct)
        {
            var length = init.Length;
            var position = 0L;
            for (var count = 0; position < length && count < MaximumBoxes; count++)
            {
                if (await BoxAsync(init, position, length, ct) is not { } box)
                {
                    return null;
                }

                if (box.Type == Moov)
                {
                    return await ContentAsync(init, box, ct) is { } movie ? VideoTrack(movie) : null;
                }

                position = box.End;
            }

            return null;
        }

        // The first decode time of the video track in a piece, in seconds.
        public static async Task<double?> ReadDecodeTimeAsync(Stream piece, Fmp4VideoTrack track, CancellationToken ct)
        {
            var length = piece.Length;
            var position = 0L;
            for (var count = 0; position < length && count < MaximumBoxes; count++)
            {
                if (await BoxAsync(piece, position, length, ct) is not { } box)
                {
                    return null;
                }

                if (box.Type == Moof)
                {
                    if (await ContentAsync(piece, box, ct) is not { } fragment)
                    {
                        return null;
                    }

                    if (DecodeTime(fragment, track.Id) is { } time)
                    {
                        return time / (double)track.Timescale;
                    }
                }

                position = box.End;
            }

            return null;
        }

        // Appends the moof and mdat boxes of a piece to the output. All boxes are checked first, so a damaged piece writes nothing.
        public static async Task<bool> CopyFragmentsAsync(Stream piece, Stream output, CancellationToken ct)
        {
            var length = piece.Length;
            var position = 0L;
            var kept = new List<Box>();
            for (var count = 0; position < length; count++)
            {
                if (count == MaximumBoxes || await BoxAsync(piece, position, length, ct) is not { } box)
                {
                    return false;
                }

                if (box.Type is Moof or Mdat)
                {
                    kept.Add(box);
                }

                position = box.End;
            }

            if (!kept.Exists(box => box.Type == Moof) || !kept.Exists(box => box.Type == Mdat))
            {
                return false;
            }

            var buffer = ArrayPool<byte>.Shared.Rent(CopyBytes);
            try
            {
                foreach (var box in kept)
                {
                    var from = box.Start;

                    // Joined to further pieces, "to the end" would swallow them: write the real size.
                    if (box.ToEnd)
                    {
                        await output.WriteAsync(Header(box.Type, box.End - box.DataStart), ct);
                        from = box.DataStart;
                    }

                    piece.Position = from;
                    for (var left = box.End - from; left > 0;)
                    {
                        var read = await piece.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, left)), ct);
                        if (read == 0)
                        {
                            return false;
                        }

                        await output.WriteAsync(buffer.AsMemory(0, read), ct);
                        left -= read;
                    }
                }

                return true;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        private static byte[] Header(uint type, long contentLength)
        {
            var isShort = contentLength + 8 <= uint.MaxValue;
            var header = new byte[isShort ? 8 : LongHeader];
            BinaryPrimitives.WriteUInt32BigEndian(header, isShort ? (uint)(contentLength + 8) : 1u);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), type);
            if (!isShort)
            {
                BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(8), (ulong)(contentLength + LongHeader));
            }

            return header;
        }

        private static async Task<Box?> BoxAsync(Stream stream, long position, long end, CancellationToken ct)
        {
            var buffer = new byte[(int)Math.Min(LongHeader, end - position)];
            stream.Position = position;
            if (await stream.ReadAtLeastAsync(buffer, buffer.Length, false, ct) < buffer.Length
                || !TryHeader(buffer, end - position, out var type, out var headerLength, out var size, out var toEnd))
            {
                return null;
            }

            return new Box(type, position, position + headerLength, position + size, toEnd);
        }

        private static async Task<byte[]?> ContentAsync(Stream stream, Box box, CancellationToken ct)
        {
            if (box.End - box.DataStart > MaximumMetadataBytes)
            {
                return null;
            }

            var content = new byte[(int)(box.End - box.DataStart)];
            stream.Position = box.DataStart;
            return await stream.ReadAtLeastAsync(content, content.Length, false, ct) < content.Length ? null : content;
        }

        // Type and sizes of a box; "remaining" is what is left of its parent, from the start of this header.
        private static bool TryHeader(ReadOnlySpan<byte> data, long remaining, out uint type, out int headerLength, out long size, out bool toEnd)
        {
            type = 0;
            headerLength = 8;
            size = 0;
            toEnd = false;
            if (data.Length < 8)
            {
                return false;
            }

            type = BinaryPrimitives.ReadUInt32BigEndian(data[4..]);
            var declared = BinaryPrimitives.ReadUInt32BigEndian(data);
            if (declared == 1)
            {
                if (data.Length < LongHeader)
                {
                    return false;
                }

                var large = BinaryPrimitives.ReadUInt64BigEndian(data[8..]);
                headerLength = LongHeader;
                size = large > long.MaxValue ? -1 : (long)large;
            }
            else
            {
                toEnd = declared == 0;
                size = toEnd ? remaining : declared;
            }

            return size >= headerLength && size <= remaining;
        }

        private static bool TryChild(ReadOnlySpan<byte> data, scoped ref int offset, out uint type, out ReadOnlySpan<byte> content)
        {
            content = default;
            if (!TryHeader(data[offset..], data.Length - offset, out type, out var headerLength, out var size, out _))
            {
                return false;
            }

            content = data.Slice(offset + headerLength, (int)size - headerLength);
            offset += (int)size;
            return true;
        }

        // The first child of one type; false when there is none or the boxes in front of it are damaged.
        private static bool TryFind(ReadOnlySpan<byte> data, uint wanted, out ReadOnlySpan<byte> content)
        {
            var offset = 0;
            while (offset < data.Length && TryChild(data, ref offset, out var type, out content))
            {
                if (type == wanted)
                {
                    return true;
                }
            }

            content = default;
            return false;
        }

        private static Fmp4VideoTrack? VideoTrack(ReadOnlySpan<byte> movie)
        {
            var offset = 0;
            while (offset < movie.Length)
            {
                if (!TryChild(movie, ref offset, out var type, out var track))
                {
                    return null;
                }

                // A handler box holds version and flags, four reserved bytes and then the kind of the track.
                if (type != Trak
                    || !TryFind(track, Mdia, out var media)
                    || !TryFind(media, Hdlr, out var handler) || handler.Length < 12 || BinaryPrimitives.ReadUInt32BigEndian(handler[8..]) != Vide)
                {
                    continue;
                }

                if (!TryFind(track, Tkhd, out var trackHeader) || AfterTimes(trackHeader) is not { } id
                    || !TryFind(media, Mdhd, out var mediaHeader) || AfterTimes(mediaHeader) is not { } timescale || timescale == 0)
                {
                    return null;
                }

                return new Fmp4VideoTrack(id, timescale);
            }

            return null;
        }

        // The number behind version, flags and the two times, which are 32 bits wide in version 0 and 64 in version 1.
        private static uint? AfterTimes(ReadOnlySpan<byte> header)
        {
            var offset = header.IsEmpty ? 0 : header[0] switch { 0 => 12, 1 => 20, _ => 0 };
            return offset == 0 || header.Length < offset + 4 ? null : BinaryPrimitives.ReadUInt32BigEndian(header[offset..]);
        }

        private static ulong? DecodeTime(ReadOnlySpan<byte> fragment, uint trackId)
        {
            var offset = 0;
            while (offset < fragment.Length && TryChild(fragment, ref offset, out var type, out var run))
            {
                if (type != Traf || !TryFind(run, Tfhd, out var header) || header.Length < 8 || BinaryPrimitives.ReadUInt32BigEndian(header[4..]) != trackId)
                {
                    continue;
                }

                if (!TryFind(run, Tfdt, out var time) || time.Length < 8)
                {
                    return null;
                }

                if (time[0] == 0)
                {
                    return BinaryPrimitives.ReadUInt32BigEndian(time[4..]);
                }

                return time[0] == 1 && time.Length >= 12 ? BinaryPrimitives.ReadUInt64BigEndian(time[4..]) : null;
            }

            return null;
        }
    }
}
