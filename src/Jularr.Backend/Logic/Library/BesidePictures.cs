using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Storage;

namespace Jularr.Backend.Logic.Library
{
    internal sealed record BesidePicture(string Path, long Length, DateTime ModifiedAt);

    // The picture beside the files of an audiobook or album that carry none: cover, folder or front as JPEG, PNG or WebP in the file's folder, or in the folder above its
    // disc folders. Never in the library folder itself, and never through a link: the storage lists none and opens none.
    internal static class BesidePictures
    {
        private static readonly string[] Names = ["cover", "folder", "front"];
        private static readonly string[] Extensions = [".jpg", ".jpeg", ".png", ".webp"];

        // The candidates, best first; relativePath is one file of the audiobook or album inside its library folder.
        public static async Task<IReadOnlyList<BesidePicture>> FindAsync(StorageFiles files, string rootPath, string relativePath, CancellationToken ct)
        {
            var found = new List<BesidePicture>();
            foreach (var folder in new[] { StoragePath.Parent(relativePath), AudiobookFiles.FolderKey(relativePath).Folder }.Where(folder => folder.Length > 0).Distinct())
            {
                var directory = StoragePath.Combine(rootPath, folder);
                found.AddRange((await files.ListAsync(directory, ct))
                    .Where(entry => !entry.IsDirectory && entry.Length is > 0 and <= CoverClient.MaximumBytes && Rank(entry.Name) >= 0)
                    .OrderBy(entry => Rank(entry.Name)).ThenBy(entry => entry.Name, StringComparer.Ordinal)
                    .Select(entry => new BesidePicture(StoragePath.Combine(directory, entry.Name), entry.Length, entry.ModifiedAt)));
            }

            return found;
        }

        // The first candidate that really is a picture.
        public static async Task<(byte[] Bytes, string ContentType)?> ReadAsync(StorageFiles files, IReadOnlyList<BesidePicture> pictures, CancellationToken ct)
        {
            foreach (var picture in pictures)
            {
                try
                {
                    await using var stream = await files.OpenReadAsync(picture.Path, ct);
                    // One byte more than listed shows a file that grew meanwhile; nothing past it is read.
                    var bytes = new byte[picture.Length + 1];
                    var read = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, ct);
                    if (read <= picture.Length && CoverClient.Recognize(bytes.AsSpan(0, read)) is { } type)
                    {
                        return (bytes[..read], type);
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }

            return null;
        }

        // What changes when one of the candidates does.
        public static string Identity(IReadOnlyList<BesidePicture> pictures) =>
            string.Join('|', pictures.Select(picture => FormattableString.Invariant($"{picture.Path}:{picture.Length}:{picture.ModifiedAt.Ticks}")));

        private static int Rank(string name)
        {
            var stem = Array.IndexOf(Names, Path.GetFileNameWithoutExtension(name).ToLowerInvariant());
            var extension = Array.IndexOf(Extensions, Path.GetExtension(name).ToLowerInvariant());
            return stem < 0 || extension < 0 ? -1 : stem * Extensions.Length + extension;
        }
    }
}
