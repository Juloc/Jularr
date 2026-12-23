using System.Text.RegularExpressions;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.System.Operation.V1;

namespace Jularr.Backend.Logic.Library
{
    // Unassigned audio files that belong together, in the natural order of their paths.
    internal sealed record UnidentifiedGroup(UnidentifiedKind Kind, string Name, string Folder, IReadOnlyList<UnidentifiedFileData> Files)
    {
        public long LibraryRootId => Files[0].LibraryRootId;
    }

    // A work of ours with the words of each of its titles.
    internal sealed record UnidentifiedCandidate(UnidentifiedWorkData Work, IReadOnlyList<HashSet<string>> Titles);

    // A candidate with what speaks for it: 3 the title exactly, 2 all its words, 1 half of them.
    internal sealed record UnidentifiedHit(UnidentifiedCandidate Candidate, int Title, bool CreatorNamed, int Words);

    // Says from the file names and lengths alone what a group of files may be. No file is opened and no provider asked.
    internal static partial class UnidentifiedMatching
    {
        private const int Alternatives = 3;

        public static IReadOnlyList<UnidentifiedGroup> Group(IEnumerable<UnidentifiedFileData> files) =>
            [.. files
                .Where(file => LibraryFileTypes.GetAssetType(file.RelativePath) == MediaAssetType.Audio)
                .GroupBy(file => (file.LibraryRootId, AudiobookFiles.FolderKey(file.RelativePath)))
                .Select(group =>
                {
                    var ordered = group.OrderBy(file => ImportPlacementLogic.NaturalKey(file.RelativePath), StringComparer.OrdinalIgnoreCase).ToArray();
                    var folder = group.Key.Item2.Folder;
                    var name = group.Key.Item2.Alone.Length > 0 || folder.Length == 0
                        ? Path.GetFileNameWithoutExtension(ordered[0].RelativePath.Split('/')[^1])
                        : folder.Split('/')[^1];
                    return new UnidentifiedGroup(ordered[0].MediaTypeId == MediaType.Music ? UnidentifiedKind.Music : UnidentifiedKind.Audiobook, name, folder, ordered);
                })];

        // The best candidates of a group, strongest first.
        public static IReadOnlyList<UnidentifiedHit> Find(UnidentifiedGroup group, IReadOnlyDictionary<string, List<UnidentifiedCandidate>> byWord)
        {
            var names = Names(group).Select(BookWorkMatching.BookWords).Where(words => words.Count > 0).ToArray();
            var all = names.SelectMany(words => words).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var type = group.Kind == UnidentifiedKind.Music ? MediaType.Music : MediaType.Book;
            return [.. all
                .SelectMany(word => byWord.GetValueOrDefault(word) ?? [])
                .Distinct()
                .Where(candidate => candidate.Work.MediaTypeId == type && (type == MediaType.Music || candidate.Work.MediaSubtypeId == group.Files[0].MediaSubtypeId))
                .Select(candidate => Hit(candidate, names, all))
                .Where(hit => hit.Title > 0)
                .OrderByDescending(hit => hit.Title)
                .ThenByDescending(hit => hit.CreatorNamed)
                .ThenByDescending(hit => hit.Words)
                .ThenBy(hit => hit.Candidate.Work.WorkId)
                .Take(Alternatives + 1)];
        }

        private static UnidentifiedHit Hit(UnidentifiedCandidate candidate, HashSet<string>[] names, HashSet<string> all)
        {
            var title = 0;
            var common = 0;
            foreach (var words in candidate.Titles)
            {
                var found = words.Count(all.Contains);
                var strength = names.Any(words.SetEquals) ? 3 : words.Count >= 2 && found == words.Count ? 2 : found * 2 >= words.Count && found > 0 ? 1 : 0;
                title = Math.Max(title, strength);
                common = Math.Max(common, found);
            }

            // One last name of the authors or the artist stands in the names.
            var named = (candidate.Work.Creator ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Any(name => TitleMatcher.SignificantWords(name).Count > 0 && all.Contains(name.Split(' ', StringSplitOptions.RemoveEmptyEntries)[^1]));
            return new UnidentifiedHit(candidate, title, named, common);
        }

        // The folders above the files, the name of a file on its own, and the two sides of "Artist - Title".
        private static IEnumerable<string> Names(UnidentifiedGroup group)
        {
            var names = group.Folder.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(name => !AudiobookFiles.IsDiscFolder(name)).ToList();
            if (group.Files.Count == 1)
            {
                names.Add(LeadingNumber().Replace(Path.GetFileNameWithoutExtension(group.Files[0].RelativePath.Split('/')[^1]), ""));
            }

            return names.SelectMany(name => name.Contains(" - ", StringComparison.Ordinal) ? [name, .. name.Split(" - ")] : new[] { name });
        }

        // The row as it is shown. The suggestion needs all words of the title; weaker candidates are alternatives only.
        public static UnidentifiedRowV1 Row(UnidentifiedGroup group, IReadOnlyList<UnidentifiedHit> hits, ILookup<long, UnidentifiedSongData> songs)
        {
            var suggestion = hits.Count > 0 && hits[0].Title >= 2 ? hits[0] : null;
            var reasons = new List<UnidentifiedReason>();
            var missingParts = group.Kind == UnidentifiedKind.Audiobook ? MissingParts(group) : [];
            int? missingSongs = null;
            if (suggestion is null)
            {
                reasons.Add(UnidentifiedReason.NoMatch);
            }
            else
            {
                reasons.Add(suggestion.Title == 3 ? UnidentifiedReason.TitleExact : UnidentifiedReason.TitleInName);
                if (suggestion.Candidate.Work.Creator is not null)
                {
                    reasons.Add(suggestion.CreatorNamed ? UnidentifiedReason.CreatorNamed : UnidentifiedReason.CreatorNotNamed);
                }

                if (hits.Skip(1).Any(hit => hit.Title >= suggestion.Title && hit.CreatorNamed == suggestion.CreatorNamed))
                {
                    reasons.Add(UnidentifiedReason.SeveralWorks);
                }

                if (group.Kind == UnidentifiedKind.Music)
                {
                    missingSongs = CompareSongs(group, [.. songs[suggestion.Candidate.Work.WorkId]], reasons);
                }
            }

            if (missingParts.Count > 0)
            {
                reasons.Add(UnidentifiedReason.PartsMissing);
            }

            var isSure = suggestion is { Title: 3, CreatorNamed: true } && !reasons.Any(reason => reason is UnidentifiedReason.SeveralWorks or UnidentifiedReason.PartsMissing
                or UnidentifiedReason.SongsMissing or UnidentifiedReason.SongsUnmatched or UnidentifiedReason.LengthDiffers);
            var level = suggestion is null ? UnidentifiedLevel.Unknown : isSure ? UnidentifiedLevel.Sure : UnidentifiedLevel.Check;
            long? duration = group.Files.Any(file => file.DurationMs is null) ? null : group.Files.Sum(file => file.DurationMs!.Value);
            return new UnidentifiedRowV1(group.LibraryRootId, group.Kind, group.Name, group.Folder, [.. group.Files.Select(file => file.Id)], duration, level,
                suggestion is null ? null : Work(suggestion.Candidate.Work),
                [.. hits.Where(hit => hit != suggestion).Take(Alternatives).Select(hit => Work(hit.Candidate.Work))], reasons, missingParts, missingSongs);
        }

        // The songs the files of an album fit, by the same rules as the scan. Returns how many songs of an album folder have no file.
        private static int? CompareSongs(UnidentifiedGroup group, UnidentifiedSongData[] songs, List<UnidentifiedReason> reasons)
        {
            var bound = MatchSongs(group.Files, songs);
            if (bound.Count < group.Files.Count)
            {
                reasons.Add(UnidentifiedReason.SongsUnmatched);
            }

            int? missing = group.Files.Count == 1 ? null : songs.Length - bound.Values.Distinct().Count();
            if (missing > 0)
            {
                reasons.Add(UnidentifiedReason.SongsMissing);
            }

            // Lengths are compared only when every file fits a song and both sides know theirs; three seconds a file may differ.
            var lengths = songs.ToDictionary(song => song.Number, song => song.DurationMs);
            if (bound.Count == group.Files.Count && group.Files.All(file => file.DurationMs is not null && lengths[bound[file.RelativePath]] is not null))
            {
                var differs = group.Files.Any(file => Math.Abs(file.DurationMs!.Value - lengths[bound[file.RelativePath]]!.Value) > 3000);
                reasons.Add(differs ? UnidentifiedReason.LengthDiffers : UnidentifiedReason.LengthMatches);
            }

            return missing;
        }

        public static IReadOnlyDictionary<string, int> MatchSongs(IReadOnlyList<UnidentifiedFileData> files, IReadOnlyList<UnidentifiedSongData> songs) =>
            MusicTrackMatching.Match([.. songs.Select(song => new MusicSongData(song.Number, song.Disc, song.Title, null, song.DurationMs))],
                [.. files.Select(file => new MusicFileClaim(file.RelativePath, DurationMs: file.DurationMs))], sharesSongs: true);

        // Only when every file of a folder is numbered: the numbers below the highest that no file has, on each disc.
        private static IReadOnlyList<int> MissingParts(UnidentifiedGroup group)
        {
            var missing = new SortedSet<int>();
            foreach (var disc in group.Files.GroupBy(file => file.RelativePath[..Math.Max(0, file.RelativePath.LastIndexOf('/'))]))
            {
                var numbers = disc.Select(file => PartNumber().Match(Path.GetFileNameWithoutExtension(file.RelativePath.Split('/')[^1])))
                    .Where(match => match.Success).Select(match => int.Parse(match.Groups["number"].Value)).ToArray();
                if (numbers.Length == disc.Count() && numbers.Length > 1)
                {
                    missing.UnionWith(Enumerable.Range(1, numbers.Max()).Except(numbers));
                }
            }

            return [.. missing];
        }

        private static UnidentifiedWorkV1 Work(UnidentifiedWorkData work) =>
            new(work.WorkId, work.CanonicalTitle, work.Creator, MusicQueueLogic.CoverAddress(work.CoverUrl));

        [GeneratedRegex(@"^\s*\d{1,4}[\s._)-]+")]
        private static partial Regex LeadingNumber();

        // "03 - Title", "03", "Title - Part 3", "Teil 03".
        [GeneratedRegex(@"^\s*(?<number>\d{1,3})(?![\d\p{L}])|(?:^|[\s._-])(?:part|teil|track|chapter|kapitel)[\s._-]*(?<number>\d{1,3})\s*$", RegexOptions.IgnoreCase)]
        private static partial Regex PartNumber();
    }
}
