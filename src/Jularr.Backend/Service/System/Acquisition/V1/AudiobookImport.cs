using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Media;
using Jularr.Integrations.Data.Storage;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Storage;

namespace Jularr.Backend.Service.System.Acquisition.V1
{
    // How the audio files of one wished audiobook go into the library. Folder is the book's own, placements name their files inside it, and the parts of each recording are
    // numbered by the Group of their placement. IsDoubtful: the files are no one audiobook, a person decides.
    internal sealed record AudiobookImportPlan(string Folder, IReadOnlyList<ImportPlacementData> Placements, IReadOnlyList<Audiobook> Recordings, BesidePicture? Cover, bool IsDoubtful);

    // Plans the import of an audiobook the same way the library scan reads it (docs/plans/audiobooks.md, "Getting audiobooks, as built"). The Work is the wish's, never guessed.
    internal static class AudiobookImport
    {
        // A name no library folder can have, so disc folders below it fold into it as they do below a book's folder.
        private const string PlanFolder = "audiobook";

        public static async Task<AudiobookImportPlan> PlanAsync(StorageFiles source, string directory, IReadOnlyList<StorageFile> files, WantedTargetData target, NamingSet patterns,
            ICollection<UnplacedFile> unplaced, CancellationToken ct)
        {
            var folder = ImportPlacementLogic.BookFolder(target.MediaSubtypeId, target.CanonicalTitle, target.ReleaseYear, patterns, ImportPlacementLogic.KnownValues(target));
            var audio = files.Where(file => LibraryFileTypes.GetAssetType(file.RelativePath) == MediaAssetType.Audio).ToArray();
            var taken = audio.Where(file => !MediaPathParser.IsSample(file.RelativePath)).ToArray();

            // One whole M4B beside loose tracks is the same recording twice.
            if (taken.Any(file => LibraryFileTypes.Extension(file.RelativePath) == ".m4b"))
            {
                taken = [.. taken.Where(file => LibraryFileTypes.Extension(file.RelativePath) == ".m4b")];
            }

            foreach (var other in files.Except(taken))
            {
                unplaced.Add(new UnplacedFile(other.RelativePath, UnplacedFile.Extension));
            }

            var placements = new List<ImportPlacementData>();
            var sources = new List<AudiobookSourceFile>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var isDoubtful = false;
            foreach (var file in taken.OrderBy(file => ImportPlacementLogic.NaturalKey(file.RelativePath), StringComparer.OrdinalIgnoreCase))
            {
                // Names from the download never decide the place: each is cleaned, and of its folders only a disc folder stays.
                var segments = file.RelativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
                var stem = LibraryNaming.SafeName(Path.GetFileNameWithoutExtension(segments[^1]));
                stem = stem.Length == 0 ? "Part" : stem;
                if (segments.Length > 1 && AudiobookFiles.IsDiscFolder(segments[^2]))
                {
                    stem = LibraryNaming.SafeName(segments[^2]) + "/" + stem;
                }

                var extension = LibraryFileTypes.Extension(file.RelativePath);
                if (!names.Add(stem + extension) || !LibraryNaming.IsStorable(folder + "/" + stem + extension))
                {
                    unplaced.Add(new UnplacedFile(file.RelativePath, names.Contains(stem + extension) ? UnplacedFile.Ambiguous : UnplacedFile.NotStorable));
                    isDoubtful = true;
                    continue;
                }

                await using var stream = await source.OpenReadAsync(StoragePath.Combine(directory, file.RelativePath), ct);
                var tags = await Task.Run(() => AudioTagReader.ReadAudiobook(StoragePath.Name(file.RelativePath), stream), ct);
                sources.Add(new AudiobookSourceFile(placements.Count + 1, PlanFolder + "/" + stem + extension, tags, null, null));
                placements.Add(new ImportPlacementData(placements.Count, file.RelativePath, stem, extension, true, null, null, null, []));
            }

            var recordings = AudiobookFiles.Group(sources);

            // Several recordings are only one audiobook per volume.
            isDoubtful |= recordings.Count > 1 && (recordings.Any(book => book.VolumeNumber is null) || recordings.Select(book => book.VolumeNumber).Distinct().Count() != recordings.Count);
            if (isDoubtful)
            {
                foreach (var placement in placements)
                {
                    unplaced.Add(new UnplacedFile(placement.SourcePath, UnplacedFile.Ambiguous));
                }
            }

            var cover = placements.Count == 0 || isDoubtful ? null : await FindCoverAsync(source, directory, taken, audio, ct);
            return new AudiobookImportPlan(folder, placements, recordings, cover, isDoubtful);
        }

        // The book's folder, or "Folder (2)" when it holds audio already: parts of two releases never share a folder. An e-book there stays where it is.
        public static async Task<IReadOnlyList<ImportPlacementData>?> PlaceInFreeFolderAsync(StorageFiles library, string directory, AudiobookImportPlan plan, CancellationToken ct)
        {
            for (var attempt = 1; attempt <= 99; attempt++)
            {
                var folder = LibraryNaming.Alternative(plan.Folder, attempt);
                var path = StoragePath.Combine(directory, folder);
                var holdsAudio = false;
                if (await library.GetAsync(path, ct) is { IsDirectory: true })
                {
                    await foreach (var file in library.EnumerateFilesAsync(path, null, new StorageScanState(), ct))
                    {
                        holdsAudio |= LibraryFileTypes.GetAssetType(file.RelativePath) == MediaAssetType.Audio;
                    }
                }

                if (!holdsAudio)
                {
                    return [.. plan.Placements.Select(placement => new ImportPlacementData(placement.Group, placement.SourcePath, folder + "/" + placement.TargetStem, placement.Extension, true,
                        null, null, null, []))];
                }
            }

            return null;
        }

        // cover, folder or front beside the audio or above its disc folders, in a folder that holds no other audio, and really a picture.
        private static async Task<BesidePicture?> FindCoverAsync(StorageFiles source, string directory, StorageFile[] taken, StorageFile[] audio, CancellationToken ct)
        {
            var known = audio.Select(file => file.RelativePath).ToHashSet(StringComparer.Ordinal);
            var folders = taken.Select(file => StoragePath.Parent(file.RelativePath)).SelectMany(folder => new[] { folder, StoragePath.Parent(folder) }).Distinct(StringComparer.Ordinal);
            var found = new List<BesidePicture>();
            foreach (var folder in folders.OrderBy(folder => folder.Length))
            {
                var path = StoragePath.Combine(directory, folder);
                var entries = await source.ListAsync(path, ct);
                if (entries.Any(entry => !entry.IsDirectory && LibraryFileTypes.GetAssetType(entry.Name) == MediaAssetType.Audio && !known.Contains(StoragePath.Combine(folder, entry.Name))))
                {
                    continue;
                }

                found.AddRange(entries.Where(entry => !entry.IsDirectory && entry.Length is > 0 and <= CoverClient.MaximumBytes && BesidePictures.Rank(entry.Name) >= 0)
                    .OrderBy(entry => BesidePictures.Rank(entry.Name)).Select(entry => new BesidePicture(StoragePath.Combine(path, entry.Name), entry.Length, entry.ModifiedAt)));
            }

            foreach (var picture in found)
            {
                if (await BesidePictures.ReadAsync(source, [picture], ct) is not null)
                {
                    return picture;
                }
            }

            return null;
        }
    }
}
