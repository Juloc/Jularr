using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Library;
using Jularr.Integrations.Data.Media;
using Jularr.Integrations.Data.Nas;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Storage;

namespace Jularr.Backend.Service.System.Operation.V1
{
    // Reads what a music file's stream is and takes its quality from that. I/O stays outside transactions.
    internal static class MusicFileFacts
    {
        // Further files follow on the next scan; a file is read once, so this comes to an end.
        public const int FilesPerScan = 200;

        public static async Task ReadAsync(LogicContext context, long libraryRootId, StorageFiles storage, string directory, CancellationToken ct)
        {
            var budget = FilesPerScan;
            for (var afterId = 0L; budget > 0;)
            {
                var files = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadUncheckedAudioFilesAsync(new StoredFileCursorData(libraryRootId, afterId), token), ct);
                if (files.Count == 0)
                {
                    return;
                }

                foreach (var file in files.Take(budget))
                {
                    afterId = file.Id;
                    budget--;
                    AudioTags? tags = null;
                    try
                    {
                        await using var stream = await storage.OpenReadAsync(StoragePath.Combine(directory, file.RelativePath), ct);
                        tags = await Task.Run(() => AudioTagReader.Read(StoragePath.Name(file.RelativePath), stream), ct);
                    }
                    catch (NasMountException)
                    {
                        // A storage that is gone says nothing about its files.
                        return;
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                    }

                    var data = Facts(file, tags);
                    await context.ExecuteBatchAsync(async (ctx, token) =>
                    {
                        await ctx.SaveMusicFileFactsAsync(data, token);
                        return true;
                    }, ct);
                }
            }
        }

        private static MusicFileFactsData Facts(MusicFileCandidateData file, AudioTags? tags)
        {
            var release = file.ReleaseName is null ? null : MusicReleaseJudge.Parse(file.ReleaseName).DocumentFormat;
            release = release == MusicReleaseJudge.UnknownFormat ? null : release;
            var path = ReleaseFacts.OfPath(file.RelativePath)?.QualityKey;
            var derived = MusicFileQuality.Of(tags, release ?? path) ?? file.QualityKey;

            // A quality that neither the file nor its names give was set by hand before that was recorded.
            var isChosen = tags?.Codec is not null && file.QualityKey is { } stored && stored != MusicReleaseJudge.UnknownFormat
                && stored != derived && stored != release && stored != path && stored != ReleaseFacts.Of(file.ReleaseName)?.QualityKey;
            return new MusicFileFactsData(file.Id, file.SizeBytes, file.ModifiedAt, tags?.Codec, tags?.BitDepth, tags?.SampleRate, tags?.BitRate, derived, isChosen);
        }
    }
}
