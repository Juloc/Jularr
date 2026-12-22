using System.Globalization;
using System.Text.RegularExpressions;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Logic.Acquisition;

namespace Jularr.Backend.Logic.Library
{
    // What an audio file says about itself: its path (which also identifies it), its length and, when tagged, disc, track, title and MusicBrainz recording.
    internal sealed record MusicFileClaim(string Path, int? Disc = null, int? Track = null, string? Title = null, string? RecordingId = null, long? DurationMs = null);

    // Binds the files of an album to its songs by what they say, never by their count alone, so an incomplete album and a larger edition bind what fits.
    internal static partial class MusicTrackMatching
    {
        // A song's disc and its number on that disc, by its unit number; units are numbered through all discs.
        public static IReadOnlyDictionary<int, (int Disc, int Track)> Positions(IReadOnlyList<MusicSongData> songs) =>
            songs.GroupBy(song => song.Disc ?? 1)
                .SelectMany(disc => disc.OrderBy(song => song.Number).Select((song, index) => (song.Number, Position: (disc.Key, index + 1))))
                .ToDictionary(song => song.Number, song => song.Position);

        // File path to unit number; a file that fits no song is absent. Files that say the same (two formats of a song) share it only where sharesSongs.
        public static IReadOnlyDictionary<string, int> Match(IReadOnlyList<MusicSongData> songs, IReadOnlyList<MusicFileClaim> files, bool sharesSongs)
        {
            var positions = Positions(songs);
            var exact = songs.ToLookup(song => TitleMatcher.Key(song.Title ?? ""), song => song.Number);
            var bare = songs.ToLookup(song => TitleMatcher.Key(Bare(song.Title ?? "")), song => song.Number);
            var claims = files.Select(Read).ToArray();
            var bound = new Dictionary<string, int>(StringComparer.Ordinal);
            var free = songs.Select(song => song.Number).ToHashSet();
            var lengths = songs.ToDictionary(song => song.Number, song => song.DurationMs);

            // The recording where one song of the album has it; then disc, track and title together, the title alone, and the number where no tag names a title.
            // A length only decides between songs of the same name, it never binds by itself.
            Bind(claim => claim.RecordingId is null ? [] : songs.Where(song => song.RecordingId == claim.RecordingId).Select(song => song.Number));
            Bind(claim => claim.Track is null || claim.Title is null ? [] : ByLength(claim, At(claim).Where(number => Named(claim.Title).Contains(number))));
            Bind(claim => ByLength(claim, Named(claim.Title ?? claim.NameTitle)));
            Bind(claim => claim.Track is null || claim.Title is not null ? []
                : At(claim).Where(number => Named(claim.NameTitle) is var named && (named.Length == 0 || named.Contains(number))));

            // Nothing says anything and every song has a file: the files are the songs in natural order.
            if (bound.Count == 0 && files.Count == songs.Count && claims.All(claim => claim.Track is null && claim.Disc is null && claim.Title is null && Named(claim.NameTitle).Length == 0))
            {
                var ordered = claims.OrderBy(claim => ImportPlacementLogic.NaturalKey(claim.Path), StringComparer.OrdinalIgnoreCase);
                foreach (var (claim, number) in ordered.Zip(songs.Select(song => song.Number).Order()))
                {
                    bound[claim.Path] = number;
                }
            }

            return bound;

            IEnumerable<int> At(Claim claim) => positions.Where(song => song.Value == (claim.Disc ?? 1, claim.Track!.Value)).Select(song => song.Key);

            // Among several free songs the one as long as the file, within three seconds, if only one is.
            IEnumerable<int> ByLength(Claim claim, IEnumerable<int> named)
            {
                var open = named.Where(free.Contains).ToArray();
                if (open.Length < 2 || claim.DurationMs is not { } length)
                {
                    return open;
                }

                var near = open.Where(number => lengths[number] is { } own && Math.Abs(own - length) <= 3000).ToArray();
                return near.Length == 1 ? near : open;
            }

            // The songs a title names: exactly, else with a bracketed addition on one of the two sides left out.
            int[] Named(string? title)
            {
                var key = TitleMatcher.Key(title ?? "");
                if (key.Length == 0)
                {
                    return [];
                }

                return exact.Contains(key) ? [.. exact[key]] : [.. bare[key].Union(exact[TitleMatcher.Key(Bare(title!))])];
            }

            // A rule binds where one free song is meant and nothing else claims it.
            void Bind(Func<Claim, IEnumerable<int>> rule)
            {
                var hits = claims.Where(claim => !bound.ContainsKey(claim.Path))
                    .Select(claim => (Claim: claim, Songs: rule(claim).Where(free.Contains).ToArray()))
                    .Where(hit => hit.Songs.Length == 1)
                    .GroupBy(hit => hit.Songs[0], hit => hit.Claim)
                    .ToArray();
                foreach (var song in hits)
                {
                    if (song.Count() == 1 || sharesSongs && song.Select(claim => (claim.Disc ?? 1, claim.Track, TitleMatcher.Key(claim.Title ?? claim.NameTitle ?? ""))).Distinct().Count() == 1)
                    {
                        foreach (var claim in song)
                        {
                            bound[claim.Path] = song.Key;
                        }

                        free.Remove(song.Key);
                    }
                }
            }

            // A file without any tag says it in its name: "07 - Title", "1-07 Title", "CD 2/07 Title".
            Claim Read(MusicFileClaim file)
            {
                if (file.Disc is not null || file.Track is not null || file.Title is not null)
                {
                    return new Claim(file.Path, file.Disc, file.Track, file.Title, null, file.RecordingId, file.DurationMs);
                }

                var parts = file.Path.Split('/');
                var stem = Path.GetFileNameWithoutExtension(parts[^1]);
                var numbered = LeadingNumber().Match(stem);

                // A song whose own title starts with a number is named whole.
                if (!numbered.Success || exact.Contains(TitleMatcher.Key(stem)))
                {
                    return new Claim(file.Path, null, null, null, stem, file.RecordingId, file.DurationMs);
                }

                var folder = parts.Length > 1 ? DiscFolder().Match(parts[^2]) : System.Text.RegularExpressions.Match.Empty;
                var disc = numbered.Groups["disc"].Success ? numbered.Groups["disc"] : folder.Success ? folder.Groups["disc"] : null;
                return new Claim(file.Path, disc is null ? null : int.Parse(disc.Value, CultureInfo.InvariantCulture),
                    int.Parse(numbered.Groups["track"].Value, CultureInfo.InvariantCulture), null, numbered.Groups["title"].Value,
                    file.RecordingId, file.DurationMs);
            }
        }

        private static string Bare(string title)
        {
            var bare = BracketedAddition().Replace(title, "");
            return bare.Length > 0 ? bare : title;
        }

        // Title comes from a tag, NameTitle from the file name of an untagged file.
        private sealed record Claim(string Path, int? Disc, int? Track, string? Title, string? NameTitle, string? RecordingId, long? DurationMs);

        [GeneratedRegex(@"(?:\s*(?:\([^()]*\)|\[[^\[\]]*\]))+\s*$")]
        private static partial Regex BracketedAddition();

        [GeneratedRegex(@"^\s*(?:(?<disc>\d{1,2})[-.](?=\d{2,3}(?!\d)))?(?<track>\d{1,3})(?![\d\p{L}])[\s._-]*(?<title>.*)$")]
        private static partial Regex LeadingNumber();

        [GeneratedRegex(@"^(?:cd|disc|disk)[\s._-]*(?<disc>\d{1,2})$", RegexOptions.IgnoreCase)]
        private static partial Regex DiscFolder();
    }
}
