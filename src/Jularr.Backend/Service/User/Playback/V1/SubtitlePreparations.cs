using System.Collections.Concurrent;

namespace Jularr.Backend.Service.User.Playback.V1
{
    public enum SubtitlePreparationKind
    {
        File,
        Work,
        NextEpisode
    }

    // What to prepare: a stored file, the video a work's Play button starts, or the episode after a played asset.
    public readonly record struct SubtitlePreparation(SubtitlePreparationKind Kind, long Id, long ProfileId = 0);

    // Videos whose subtitles and fonts should be in the playback cache before somebody presses play. Held in memory alone: a restart forgets it.
    // The newest request comes first, recently added files after every request. Asking touches no database or file and never fails.
    public sealed class SubtitlePreparations(TimeProvider time)
    {
        internal const int Capacity = 64;

        // Between two looks for recently added files and for what the cache has too much.
        private static readonly TimeSpan CalmInterval = TimeSpan.FromMinutes(15);
        private static readonly TimeSpan FailureKept = TimeSpan.FromDays(1);

        private readonly Lock _gate = new();
        private readonly List<(SubtitlePreparation Item, DateTimeOffset ReadyAt)> _items = [];
        private readonly ConcurrentDictionary<long, DateTimeOffset> _failed = new();
        private readonly ConcurrentDictionary<long, bool> _prepared = new();
        private DateTimeOffset _calmAt = time.GetUtcNow() + TimeSpan.FromMinutes(2);

        // Whether there is something to do now.
        public bool IsDue
        {
            get
            {
                var now = time.GetUtcNow();
                lock (_gate)
                {
                    return now >= _calmAt || _items.Exists(x => x.ReadyAt <= now);
                }
            }
        }

        internal void Ask(SubtitlePreparation item, TimeSpan delay = default)
        {
            var readyAt = time.GetUtcNow() + delay;
            lock (_gate)
            {
                _items.RemoveAll(x => x.Item == item);
                _items.Insert(0, (item, readyAt));
                if (_items.Count > Capacity)
                {
                    _items.RemoveAt(Capacity);
                }
            }
        }

        // Recently added files, the newest first; those already dealt with stay out.
        internal void AddRecent(IEnumerable<long> storedFileIds)
        {
            var now = time.GetUtcNow();
            lock (_gate)
            {
                foreach (var id in storedFileIds)
                {
                    var item = new SubtitlePreparation(SubtitlePreparationKind.File, id);
                    if (_items.Count < Capacity && !_prepared.ContainsKey(id) && !IsFailed(id) && !_items.Exists(x => x.Item == item))
                    {
                        _items.Add((item, now));
                    }
                }
            }
        }

        internal bool TryTake(out SubtitlePreparation item)
        {
            var now = time.GetUtcNow();
            lock (_gate)
            {
                var index = _items.FindIndex(x => x.ReadyAt <= now);
                item = index < 0 ? default : _items[index].Item;
                if (index >= 0)
                {
                    _items.RemoveAt(index);
                }

                return index >= 0;
            }
        }

        // True once per calm interval, and only while nothing waits.
        internal bool TakeCalm()
        {
            var now = time.GetUtcNow();
            lock (_gate)
            {
                if (now < _calmAt || _items.Count > 0 && _items.Exists(x => x.ReadyAt <= now))
                {
                    return false;
                }

                _calmAt = now + CalmInterval;
                return true;
            }
        }

        internal void Prepared(long storedFileId) => _prepared[storedFileId] = true;

        // A file that could not be read is left alone for a day.
        internal void Failed(long storedFileId) => _failed[storedFileId] = time.GetUtcNow();

        internal bool IsFailed(long storedFileId) => _failed.TryGetValue(storedFileId, out var at) && time.GetUtcNow() - at < FailureKept;
    }
}
