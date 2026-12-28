namespace Jularr.Backend.Service.User.Playback.V1
{
    // The subtitles and fonts of the playback cache have a budget of their own, apart from the conversions'. Over it the least recently used leave,
    // never one used within a day.
    internal static class SubtitleCache
    {
        public static readonly string[] Folders = ["subtitles", "fonts"];

        private static readonly TimeSpan Protected = TimeSpan.FromDays(1);

        // Serving a cached file marks its use in its write time.
        public static void Used(string path)
        {
            try
            {
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        public static void Trim(string cachePath, long maximumBytes, DateTime now)
        {
            var entries = new List<(FileSystemInfo Entry, long Bytes, DateTime UsedAt)>();
            try
            {
                // Each subtitle file alone; windows leave on their own and translations are too costly to make again.
                var subtitles = new DirectoryInfo(Path.Combine(cachePath, "subtitles"));
                if (subtitles.Exists)
                {
                    entries.AddRange(subtitles.EnumerateFiles().Select(x => ((FileSystemInfo)x, x.Length, x.LastWriteTimeUtc)));
                }

                // The fonts of one video stay or leave together, as its list names each of them.
                var fonts = new DirectoryInfo(Path.Combine(cachePath, "fonts"));
                foreach (var folder in fonts.Exists ? fonts.GetDirectories() : [])
                {
                    var files = folder.GetFiles();
                    entries.Add((folder, files.Sum(x => x.Length), files.Length == 0 ? folder.LastWriteTimeUtc : files.Max(x => x.LastWriteTimeUtc)));
                }
            }
            catch (IOException)
            {
                // Something left while it was counted; the next look sees the rest.
                return;
            }

            var total = entries.Sum(x => x.Bytes);
            foreach (var (entry, bytes, usedAt) in entries.OrderBy(x => x.UsedAt))
            {
                if (total <= maximumBytes || now - usedAt < Protected)
                {
                    return;
                }

                try
                {
                    if (entry is DirectoryInfo folder)
                    {
                        folder.Delete(true);
                    }
                    else
                    {
                        entry.Delete();
                    }

                    total -= bytes;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
