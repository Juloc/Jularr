using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.System.Media.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Storage;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Nas;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Storage;
using Microsoft.Extensions.Options;

namespace Jularr.Backend.Service.System.Media.V1
{
    // Renders the seek thumbnails of one video file per call, only for videos played within the days below; returns whether there was work. Sheets of a video not
    // played for that long leave first, so the folder holds only what is watched (the owner's choice: on demand). They can always be made again.
    public sealed class GenerateTrickplayV1 : SystemService<TrickplayParametersV1, NoData>
    {
        private readonly MediaOptions _media;
        private readonly StorageAccess _storage;
        private readonly MediaTranscoder _transcoder;

        internal GenerateTrickplayV1(IOptions<MediaOptions> media, StorageAccess storage, MediaTranscoder transcoder)
        {
            _media = media.Value;
            _storage = storage;
            _transcoder = transcoder;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(TrickplayParametersV1 parameters) => ModuleRequirement.All("Library", "Playback", "Trickplay");
        protected override ServicePermission GetPermission(TrickplayParametersV1 parameters, Type resultType) => new("system.media");

        // A video's sheets are kept this long after it was last played.
        internal const int KeepDays = 90;

        protected override async Task<IServiceOutput> OnExecute()
        {
            var root = _media.TrickplayPath;
            if (await RemoveUnusedAsync(root) > 0)
            {
                return new UpdateResult(true);
            }

            if (!_transcoder.IsAvailable)
            {
                return new UpdateResult(false);
            }

            // Analysed videos played within the days, on storage that is not known to be offline; the latest played first; failed ones again after a day.
            var source = await Context.ExecuteBatchAsync((ctx, ct) =>
            {
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        file."Id",
                        file."SizeBytes",
                        file."ModifiedAt",
                        file."DurationMs",
                        file."RelativePath",
                        root."RelativePath" AS "RootRelativePath",
                        mount."Id" AS "StorageMountId",
                        video."Width",
                        video."Height"
                    FROM
                        "StoredFiles" AS file
                        JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId" AND asset."MediaAssetTypeId" = 1
                        JOIN "LibraryRoots" AS root ON root."Id" = file."LibraryRootId"
                        JOIN "StorageMounts" AS mount ON mount."Id" = root."StorageMountId"
                        LEFT JOIN "StorageMountStates" AS state ON state."StorageMountId" = mount."Id"
                        JOIN LATERAL (
                            SELECT
                                track."Width",
                                track."Height"
                            FROM
                                "MediaTracks" AS track
                            WHERE
                                track."StoredFileId" = file."Id"
                                AND track."MediaTrackTypeId" = 1
                                AND track."Width" > 0
                                AND track."Height" > 0
                            ORDER BY
                                track."StreamIndex"
                            LIMIT 1
                        ) AS video ON TRUE
                        LEFT JOIN LATERAL (
                            SELECT
                                max(session."StartedAt") AS "StartedAt"
                            FROM
                                "PlaybackSessions" AS session
                            WHERE
                                session."StoredFileId" = file."Id"
                                AND session."StartedAt" >= now() - make_interval(days => @KeepDays)
                        ) AS played ON TRUE
                    WHERE
                        file."TrickplayFrames" IS NULL
                        AND (file."TrickplayCheckedAt" IS NULL OR file."TrickplayCheckedAt" < now() - interval '1 day')
                        AND file."ProbedAt" IS NOT NULL
                        AND file."DurationMs" > 0
                        AND file."MissingSince" IS NULL
                        AND NOT file."IsSubtitle"
                        AND coalesce(state."StorageAvailabilityTypeId", 1) = 1
                        AND played."StartedAt" IS NOT NULL
                    ORDER BY
                        file."TrickplayCheckedAt" NULLS FIRST,
                        played."StartedAt" DESC,
                        file."Id"
                    LIMIT 1;
                    """;
                sql.Parameters.Add(new TrickplayKeepData(KeepDays));
                return ctx.ReadSql.ReadOptionalAsync<TrickplaySourceData>(sql, ct);
            }, CancellationToken);
            if (source is null)
            {
                return new UpdateResult(false);
            }

            StorageInput input;
            try
            {
                var mount = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadStorageMountAsync(source.StorageMountId, ct), CancellationToken);
                input = _storage.Input(_storage.Open(mount), StoragePath.Combine(source.RootRelativePath, source.RelativePath));
            }
            catch (NasMountException)
            {
                // Unreachable storage counts as an attempt, so other files go first.
                await SaveAsync(source, null);
                return new UpdateResult(true);
            }

            // Rendered aside, then swapped in whole; the old sheets leave only after the new ones are in place.
            var folder = Trickplay.Folder(root, source.Id);
            var pending = folder + ".partial";
            var replaced = folder + ".old";
            foreach (var leftover in (string[])[pending, replaced])
            {
                if (Directory.Exists(leftover)) Directory.Delete(leftover, true);
            }

            Directory.CreateDirectory(pending);
            int? frames = null;
            using var _ = input;
            if (await _transcoder.CreateTrickplayAsync(input.Location, pending, Trickplay.IntervalSeconds, Trickplay.TileWidth, Trickplay.TileHeight(source.Width, source.Height),
                    Trickplay.Columns, Trickplay.Rows, CancellationToken)
                && Directory.GetFiles(pending, "*.jpg").Length is var sheets and > 0)
            {
                if (Directory.Exists(folder)) Directory.Move(folder, replaced);
                Directory.Move(pending, folder);
                if (Directory.Exists(replaced)) Directory.Delete(replaced, true);
                var tiles = (int)Math.Ceiling(source.DurationMs / (Trickplay.IntervalSeconds * 1000d));
                frames = Math.Min(tiles, sheets * Trickplay.Columns * Trickplay.Rows);
            }
            else
            {
                Directory.Delete(pending, true);
            }

            await SaveAsync(source, frames);
            return new UpdateResult(true);
        }

        // The sheets of up to a pass of videos not played within the days: the folder leaves, then the file forgets its frames, so it is made again when played.
        private async Task<int> RemoveUnusedAsync(string root)
        {
            var unused = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadUnusedTrickplayAsync(new TrickplayKeepData(KeepDays), ct), CancellationToken);
            foreach (var fileId in unused)
            {
                var folder = Trickplay.Folder(root, fileId);
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }

            if (unused.Count > 0)
            {
                await Context.ExecuteBatchAsync(async (ctx, ct) =>
                {
                    await ctx.ForgetTrickplayAsync(new TrickplayForgetData([.. unused]), ct);
                    return true;
                }, CancellationToken);
            }

            return unused.Count;
        }

        private Task<bool> SaveAsync(TrickplaySourceData source, int? frames) =>
            Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                await ctx.SaveTrickplayAsync(new TrickplaySaveData(source.Id, source.SizeBytes, source.ModifiedAt, frames), ct);
                return true;
            }, CancellationToken);
    }
}
