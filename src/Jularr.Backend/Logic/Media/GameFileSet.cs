using System.Text.RegularExpressions;

namespace Jularr.Backend.Logic.Media
{
    // A game of several files: a playlist with its discs, a cue or gdi sheet with its tracks, or discs whose names differ only in the disc number.
    // Pure: the caller names the files and hands over the text of the small sheets and playlists it has read. What is unclear is no set.
    internal static partial class GameFileSet
    {
        public const int MaximumTextBytes = 64 * 1024;

        // Unassigned files that wait with their set have a part number from this one on; the start of the set has 1.
        public const int WaitingPart = 2;

        // Files that are never a game of their own: a scan takes them in only as part of a set.
        public static readonly IReadOnlySet<string> PartExtensions = new HashSet<string>([".bin", ".img", ".raw", ".wav", ".m3u", ".gdi"], StringComparer.OrdinalIgnoreCase);

        private static readonly IReadOnlySet<string> TrackExtensions = new HashSet<string>([".bin", ".img", ".raw", ".wav"], StringComparer.OrdinalIgnoreCase);

        // Disc images that form a set by their names; cartridge files never do.
        private static readonly IReadOnlySet<string> DiscExtensions = new HashSet<string>([".cue", ".gdi", ".chd", ".iso", ".gcm", ".rvz", ".wbfs"], StringComparer.OrdinalIgnoreCase);

        public static bool HasText(string path) => Path.GetExtension(path).ToLowerInvariant() is ".cue" or ".gdi" or ".m3u";

        public static IReadOnlyList<GameSet> Find(IReadOnlyCollection<string> paths, IReadOnlyDictionary<string, string>? texts = null)
        {
            var exact = paths.ToHashSet(StringComparer.Ordinal);
            var anyCase = paths.GroupBy(path => path, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() == 1)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            string? Find(string path) => exact.Contains(path) ? path : anyCase.GetValueOrDefault(path);

            // The tracks of every cue and gdi sheet: those it names, or without its text those whose names begin with its own.
            var sheets = paths.Where(path => Extension(path) is ".cue" or ".gdi").ToArray();
            var tracks = sheets.ToDictionary(sheet => sheet, _ => new List<string>(), StringComparer.Ordinal);
            var claims = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            void Claim(string file, string sheet)
            {
                var owners = claims.TryGetValue(file, out var list) ? list : claims[file] = [];
                if (!owners.Contains(sheet)) owners.Add(sheet);
            }

            var unread = new List<string>();
            foreach (var sheet in sheets)
            {
                if (texts is null || !texts.TryGetValue(sheet, out var text))
                {
                    unread.Add(sheet);
                    continue;
                }

                foreach (var name in Named(sheet, text))
                {
                    if (Find(name) is { } track && Extension(track) is not (".cue" or ".gdi" or ".m3u")) Claim(track, sheet);
                }
            }

            var byFolder = unread.ToLookup(Folder, StringComparer.Ordinal);
            foreach (var track in paths.Where(path => TrackExtensions.Contains(Extension(path))))
            {
                var stem = Path.GetFileNameWithoutExtension(track);
                var fitting = byFolder[Folder(track)].Where(sheet => Begins(stem, Path.GetFileNameWithoutExtension(sheet))).ToArray();
                if (fitting.Length == 0) continue;

                // The sheet with the longest name takes it: "Quest 2.bin" is of "Quest 2.cue", not of "Quest.cue".
                var longest = fitting.Max(sheet => Path.GetFileNameWithoutExtension(sheet).Length);
                foreach (var sheet in fitting.Where(sheet => Path.GetFileNameWithoutExtension(sheet).Length == longest)) Claim(track, sheet);
            }

            // A file two sheets name leaves both unclear.
            var unclear = claims.Values.Where(owners => owners.Count > 1).SelectMany(owners => owners).ToHashSet(StringComparer.Ordinal);
            foreach (var (track, owners) in claims.Where(claim => claim.Value.Count == 1 && !unclear.Contains(claim.Value[0])))
            {
                tracks[owners[0]].Add(track);
            }

            var used = claims.Keys.Concat(unclear).ToHashSet(StringComparer.Ordinal);
            var sets = new List<GameSet>();

            // A playlist's discs in its order.
            var playlists = paths.Where(path => Extension(path) == ".m3u")
                .Select(path => (Path: path, Discs: texts is not null && texts.TryGetValue(path, out var text)
                    ? Named(path, text).Select(Find).OfType<string>().Where(disc => Extension(disc) != ".m3u").Distinct(StringComparer.Ordinal).ToArray() : []))
                .Where(playlist => playlist.Discs.Length > 0).ToArray();
            var shared = playlists.SelectMany(playlist => playlist.Discs).CountBy(disc => disc, StringComparer.Ordinal).Where(count => count.Value > 1)
                .Select(count => count.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var playlist in playlists)
            {
                if (playlist.Discs.Any(disc => shared.Contains(disc) || used.Contains(disc)))
                {
                    used.UnionWith(playlist.Discs);
                    continue;
                }

                var files = new List<GameSetFile> { new(playlist.Path, 1) };
                files.AddRange(playlist.Discs.Select((disc, index) => new GameSetFile(disc, index + 2)));
                files.AddRange(playlist.Discs.SelectMany(disc => tracks.GetValueOrDefault(disc) ?? []).Order(StringComparer.Ordinal).Select(track => new GameSetFile(track, null)));
                sets.Add(new GameSet(files));
                used.UnionWith(files.Select(file => file.Path));
            }

            // Discs without a playlist: the same folder, extension and name but for the disc mark.
            var discs = paths.Where(path => DiscExtensions.Contains(Extension(path)) && !used.Contains(path) && !unclear.Contains(path))
                .Select(path => (Path: path, Mark: DiscOf(path))).Where(disc => disc.Mark is not null)
                .GroupBy(disc => (Folder(disc.Path), Extension(disc.Path), disc.Mark!.Value.Name));
            foreach (var group in discs)
            {
                var ordered = group.OrderBy(disc => disc.Mark!.Value.Number).ToArray();
                if (ordered.Length < 2 || ordered.Select(disc => disc.Mark!.Value.Number).Distinct().Count() != ordered.Length) continue;

                var files = ordered.Select((disc, index) => new GameSetFile(disc.Path, index + 1)).ToList();
                files.AddRange(ordered.SelectMany(disc => tracks.GetValueOrDefault(disc.Path) ?? []).Order(StringComparer.Ordinal).Select(track => new GameSetFile(track, null)));
                sets.Add(new GameSet(files));
                used.UnionWith(files.Select(file => file.Path));
            }

            foreach (var (sheet, members) in tracks.Where(sheet => sheet.Value.Count > 0 && !used.Contains(sheet.Key)))
            {
                sets.Add(new GameSet([new(sheet, 1), .. members.Order(StringComparer.Ordinal).Select(track => new GameSetFile(track, null))]));
            }

            return sets;
        }

        // The files a sheet or playlist names, as paths like the given ones; only its own folder and below, never ".." or an absolute path.
        private static IEnumerable<string> Named(string path, string text)
        {
            var extension = Extension(path);
            var names = extension == ".m3u"
                ? text.TrimStart('\uFEFF').Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0 && line[0] != '#')
                : (extension == ".cue" ? CueFile() : GdiTrack()).Matches(text.TrimStart('\uFEFF')).Select(match => match.Groups["name"].Value.Trim());
            var folder = Folder(path);
            foreach (var written in names)
            {
                var name = written.Replace('\\', '/');
                if (name.Length == 0 || name[0] == '/' || name.Contains(':')) continue;

                var parts = name.Split('/').Where(part => part.Length > 0 && part != ".").ToArray();
                if (parts.Length == 0 || parts.Contains("..")) continue;

                var relative = string.Join('/', parts);
                yield return folder.Length == 0 ? relative : folder + "/" + relative;
            }
        }

        // The name without its disc mark and the disc's number; null without exactly one mark.
        private static (string Name, int Number)? DiscOf(string path)
        {
            var stem = Path.GetFileNameWithoutExtension(path);
            var marks = DiscMark().Matches(stem);
            if (marks.Count != 1) return null;

            var written = marks[0].Groups["number"].Value;
            var number = char.IsAsciiDigit(written[0]) ? int.Parse(written, System.Globalization.CultureInfo.InvariantCulture) : char.ToUpperInvariant(written[0]) - 'A' + 1;
            var name = Spaces().Replace(stem.Remove(marks[0].Index, marks[0].Length), " ").Trim();
            return (name.ToLowerInvariant(), number);
        }

        private static bool Begins(string stem, string start) => stem.StartsWith(start, StringComparison.OrdinalIgnoreCase)
            && (stem.Length == start.Length || !char.IsLetterOrDigit(stem[start.Length]));

        private static string Extension(string path) => Path.GetExtension(path).ToLowerInvariant();

        private static string Folder(string path) => path.LastIndexOf('/') is var slash and >= 0 ? path[..slash] : "";

        // Bounded within one line: a sheet comes from a download, and a broken one must not keep the import busy.
        [GeneratedRegex(@"^[ \t]{0,32}FILE[ \t]{1,32}(?:""(?<name>[^""\r\n]{1,512})""|(?<name>[^""\r\n]{1,512}?))[ \t]{1,32}[A-Z0-9]{1,16}[ \t]{0,32}\r?$", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
        private static partial Regex CueFile();

        [GeneratedRegex(@"^[ \t]{0,32}\d{1,9}[ \t]{1,32}\d{1,9}[ \t]{1,32}\d{1,9}[ \t]{1,32}\d{1,9}[ \t]{1,32}(?:""(?<name>[^""\r\n]{1,512})""|(?<name>[^\s""]{1,512}))[ \t]{1,32}-?\d{1,9}[ \t]{0,32}\r?$", RegexOptions.Multiline)]
        private static partial Regex GdiTrack();

        [GeneratedRegex(@"\s*[\(\[](?:disc|disk|cd)\s*(?<number>\d{1,2}|[a-h])(?:\s*of\s*\d{1,2})?[\)\]]|[\s_-]+(?:disc|disk|cd)\s*(?<number>\d{1,2})\s*of\s*\d{1,2}", RegexOptions.IgnoreCase)]
        private static partial Regex DiscMark();

        [GeneratedRegex(@"\s+")]
        private static partial Regex Spaces();
    }

    // The files of one game in order; the first one is what is started.
    internal sealed record GameSet(IReadOnlyList<GameSetFile> Files)
    {
        public string Start => Files[0].Path;

        public bool Contains(string path) => Files.Any(file => file.Path == path);
    }

    // Discs have a number, the tracks that only belong to a disc none.
    internal sealed record GameSetFile(string Path, int? PartNumber);
}
