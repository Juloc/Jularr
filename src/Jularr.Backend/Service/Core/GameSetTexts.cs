using Jularr.Backend.Logic.Media;
using Jularr.Integrations.Data.Nas;
using Jularr.Integrations.Data.Storage;
using Jularr.Integrations.Logic.Storage;

namespace Jularr.Backend.Service.Core
{
    // The text of the small sheets and playlists of a folder, for GameFileSet. One that cannot be read is left out.
    internal static class GameSetTexts
    {
        public static async Task<IReadOnlyDictionary<string, string>> ReadAsync(StorageFiles storage, string directory, IEnumerable<StorageFile> files, CancellationToken ct)
        {
            var texts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var file in files.Where(file => file.SizeBytes <= GameFileSet.MaximumTextBytes && GameFileSet.HasText(file.RelativePath)))
            {
                try
                {
                    await using var stream = await storage.OpenReadAsync(StoragePath.Combine(directory, file.RelativePath), ct);
                    var bytes = new byte[GameFileSet.MaximumTextBytes];
                    var length = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, ct);
                    texts[file.RelativePath] = global::System.Text.Encoding.UTF8.GetString(bytes, 0, length);
                }
                catch (Exception exception) when (exception is NasMountException or IOException or UnauthorizedAccessException)
                {
                }
            }

            return texts;
        }
    }
}
