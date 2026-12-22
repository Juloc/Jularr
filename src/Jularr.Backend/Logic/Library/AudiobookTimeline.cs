namespace Jularr.Backend.Logic.Library
{
    // The parts of an audiobook one after the other: a place counted over the whole and the part and position it is in.
    internal sealed class AudiobookTimeline
    {
        public const long MarginMs = 60_000;
        private readonly IReadOnlyList<long?> _lengths;

        public AudiobookTimeline(IReadOnlyList<long?> lengths)
        {
            _lengths = lengths;
        }

        // Where the part starts; a part of unknown length counts as nothing.
        public long Offset(int index) => _lengths.Take(index).Sum(length => length ?? 0);

        public long KnownMs => Offset(_lengths.Count);

        public long? TotalMs => _lengths.All(length => length is not null) && KnownMs > 0 ? KnownMs : null;

        // A border belongs to the next part, a part of unknown length takes everything from its start, and past the end is the last part's start.
        public (int Index, long PositionMs) Locate(long position)
        {
            var offset = 0L;
            for (var index = 0; index < _lengths.Count; index++)
            {
                if (_lengths[index] is not { } length || position < offset + length)
                {
                    return (index, position - offset);
                }

                offset += length;
            }

            return (_lengths.Count - 1, 0);
        }

        // Parts were added after the end a completed audiobook was heard to.
        public static bool HasGrown(long knownMs, long position) => knownMs > position + MarginMs;

        // A completed audiobook starts over, unless it has grown.
        public (int Index, long PositionMs) Resume(long? position, bool isCompleted) =>
            position is not { } place || isCompleted && !HasGrown(KnownMs, place) ? (0, 0) : Locate(place);

        // What the account says after the player reported a position in a part.
        public (long PositionMs, bool IsCompleted) Place(int index, long position, bool isCompleted)
        {
            var whole = Offset(index) + Math.Min(position, _lengths[index] ?? position);
            if (!isCompleted)
            {
                return (whole, false);
            }

            return index == _lengths.Count - 1 ? (TotalMs ?? Math.Max(KnownMs, whole), true) : (Offset(index + 1), false);
        }

        // A completed audiobook stays completed while it is played within its first or last minute, so trying it again forgets nothing.
        public bool StaysCompleted(long position) => position <= MarginMs || position >= KnownMs - MarginMs;
    }
}
