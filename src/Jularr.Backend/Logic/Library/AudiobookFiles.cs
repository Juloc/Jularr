using System.Globalization;
using System.Text.RegularExpressions;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Media;
using Jularr.Integrations.Data.Media;

namespace Jularr.Backend.Logic.Library
{
    internal sealed record AudiobookSourceFile(long StoredFileId, string RelativePath, AudiobookTags? Tags, string? StreamLanguageCode, long? WorkId);

    internal sealed record AudiobookPart(long StoredFileId, int PartNumber, string PartTitle);

    // One whole recording of a book or of one of its volumes. FirstPartNarrators name the edition and stay when parts are added.
    internal sealed record Audiobook(string SearchTitle, string? Author, string Folder, decimal? VolumeNumber, bool IsAudioPlay, string? LanguageCode,
        IReadOnlyList<AudiobookNarrator> Narrators, IReadOnlyList<AudiobookNarrator> FirstPartNarrators, string? Publisher, int? Year, string? Isbn, int? AniListId,
        IReadOnlyList<long> WorkIds, IReadOnlyList<AudiobookPart> Parts);

    // Sorts a library's audio files into audiobooks and their parts in order (docs/plans/audiobooks.md, "Which files belong together").
    internal static partial class AudiobookFiles
    {
        public static IReadOnlyList<Audiobook> Group(IReadOnlyList<AudiobookSourceFile> files)
        {
            var audiobooks = new List<Audiobook>();

            // A file directly in the library is on its own.
            var folders = files.GroupBy(file => FolderKey(file.RelativePath));
            foreach (var folder in folders)
            {
                var albums = folder.Where(file => file.Tags?.Album is not null)
                    .GroupBy(file => WithoutDisc(file.Tags!.Album!), StringComparer.OrdinalIgnoreCase).Select(group => group.ToList()).ToList();
                var loose = folder.Where(file => file.Tags?.Album is null).ToArray();
                if (albums.Count == 1)
                {
                    albums[0].AddRange(loose);
                }
                else
                {
                    albums.AddRange(loose.GroupBy(file => file.Tags?.Volume ?? PathVolume(file.RelativePath)).Select(group => group.ToList()));
                }

                audiobooks.AddRange(albums.Select(group => Read(folder.Key.Folder, group)));
            }

            return [.. audiobooks.OrderBy(book => book.Folder, StringComparer.Ordinal).ThenBy(book => book.VolumeNumber)];
        }

        private static Audiobook Read(string folder, IReadOnlyList<AudiobookSourceFile> files)
        {
            var numbers = files.Where(file => file.Tags?.Track is not null).Select(file => (Disc: file.Tags!.Disc ?? 0, Track: file.Tags.Track!.Value)).Distinct().Count();
            var byPath = files.OrderBy(file => ImportPlacementLogic.NaturalKey(file.RelativePath), StringComparer.OrdinalIgnoreCase);
            var parts = numbers == files.Count
                ? byPath.OrderBy(file => file.Tags!.Disc ?? 0).ThenBy(file => file.Tags!.Track).ToArray()
                : byPath.ToArray();
            T? First<T>(Func<AudiobookSourceFile, T?> read) => parts.Select(read).FirstOrDefault(value => value is not null);

            var album = First(file => file.Tags?.Album) is { } named ? WithoutDisc(named) : null;
            var albumVolume = album is null ? null : AlbumVolume().Match(album) is { Success: true } match ? match : null;
            var volume = First(file => file.Tags?.Volume)
                ?? (albumVolume is null ? (decimal?)null : decimal.Parse(albumVolume.Groups["number"].Value, CultureInfo.InvariantCulture))
                ?? First(file => PathVolume(file.RelativePath));
            var title = albumVolume?.Groups["title"].Value ?? album ?? MediaPathParser.Parse(parts[0].RelativePath, MediaType.Book).Title;
            var narrators = parts.SelectMany(file => file.Tags?.Narrators ?? []).DistinctBy(narrator => narrator.Name, StringComparer.OrdinalIgnoreCase).ToArray();

            return new Audiobook(title, First(file => file.Tags?.Authors), folder, volume, parts.Any(file => file.Tags?.IsAudioPlay == true),
                First(file => LanguageCodes.ToTwoLetter(file.StreamLanguageCode) ?? LanguageCodes.ToTwoLetter(file.Tags?.Language)),
                narrators, parts[0].Tags?.Narrators ?? [], First(file => file.Tags?.Publisher), First(file => file.Tags?.Year),
                First(file => file.Tags?.Isbn is { } isbn ? MediaImportParser.Isbn(isbn) : null), First(file => file.Tags?.AniListId),
                [.. parts.Select(file => file.WorkId).OfType<long>().Distinct()],
                [.. parts.Select((file, index) => new AudiobookPart(file.StoredFileId, index + 1, PartTitle(file)))]);
        }

        // "Title (CD 2)" and "Title, Disc 1" are discs of one recording.
        private static string WithoutDisc(string album) => AlbumDisc().Replace(album.Trim(), "");

        public static bool IsDiscFolder(string name) => DiscFolder().IsMatch(name);

        // The files that are sorted together: those of one folder; a file directly in the library is on its own.
        public static (string Folder, string Alone) FolderKey(string relativePath) => (Folder(relativePath), relativePath.Contains('/') ? "" : relativePath);

        // The file's folder; "CD 1", "Disc 2" or "Teil 3" below a folder belong to it.
        private static string Folder(string relativePath)
        {
            var folders = relativePath.Split('/')[..^1];
            var length = folders.Length;
            while (length > 1 && DiscFolder().IsMatch(folders[length - 1]))
            {
                length--;
            }

            return string.Join('/', folders[..length]);
        }

        // The volume the file's name or a folder above it names; a chapter number is none.
        private static decimal? PathVolume(string relativePath)
        {
            var segments = relativePath.Split('/');
            for (var index = segments.Length - 1; index >= 0; index--)
            {
                // The parser reads file names, so a folder gets an extension that it can cut off again.
                var parsed = MediaPathParser.Parse(index == segments.Length - 1 ? segments[index] : segments[index] + ".m4b", MediaType.Book);
                if ((parsed.WorkUnitTypeId == WorkUnitType.Volume ? parsed.UnitNumber : parsed.ParentUnitNumber) is { } volume)
                {
                    return volume;
                }
            }

            return null;
        }

        private static string PartTitle(AudiobookSourceFile file)
        {
            if (file.Tags?.Title is { } title)
            {
                return title;
            }

            var name = Path.GetFileNameWithoutExtension(file.RelativePath.Split('/')[^1]);
            var rest = LeadingNumber().Replace(name, "");
            return rest.Length == 0 ? name : rest;
        }

        [GeneratedRegex(@"^(cd|disc|disk|teil|part)\s*\d{1,3}$", RegexOptions.IgnoreCase)]
        private static partial Regex DiscFolder();

        [GeneratedRegex(@"[\s,:;(\[-]+(?:cd|disc|disk)\s*\d{1,3}[)\]]?$", RegexOptions.IgnoreCase)]
        private static partial Regex AlbumDisc();

        // "Title, Band 3", "Title Vol. 3", "Title (Volume 3)".
        [GeneratedRegex(@"^(?<title>.*?[^\s,:;(\[-])[\s,:;(\[-]+(?:band|volume|vol)\b\.?\s*(?<number>\d{1,4}(?:\.\d{1,3})?)[)\]]?\s*$", RegexOptions.IgnoreCase)]
        private static partial Regex AlbumVolume();

        [GeneratedRegex(@"^\s*\d{1,4}[\s._)-]+")]
        private static partial Regex LeadingNumber();
    }
}
