using System.Globalization;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.User.Listening.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Storage;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Nas;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Storage;
using Microsoft.AspNetCore.Http;

namespace Jularr.Backend.Service.User.Listening.V1
{
    // The recordings of a book: the ones the profile started first, latest first, then by volume, language and name.
    [ServiceEndpoint("GET", "/api/v1/works/{workId:long}/audiobooks")]
    public sealed class ReadWorkAudiobooksV1 : UserService<WorkParametersV1>
    {
        private readonly StorageAccess _storage;

        internal ReadWorkAudiobooksV1(StorageAccess storage)
        {
            _storage = storage;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<AudiobookV1>>()];
        protected override ModuleRequirement GetInstanceModules(WorkParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(WorkParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = AudiobookReadLogic.Statement(new AudiobookQueryData(Auth.ProfileId!.Value, workId: Parameters.WorkId), """asset."WorkId" = @WorkId""",
                """
                place."UpdatedAt" DESC NULLS LAST,
                unit."Number" NULLS FIRST,
                edition."LanguageCode",
                edition."Name",
                asset."Id"
                LIMIT 1000
                """);
            var rows = await Context.ReadSql.ReadListAsync<AudiobookRowData>(sql, CancellationToken);
            return new BaseDataList<AudiobookV1>(await Context.ReadAudiobooksAsync(rows, _storage, CancellationToken));
        }
    }

    // One recording with its book, parts, chapters over the whole length and the place to go on.
    [ServiceEndpoint("GET", "/api/v1/audiobooks/{mediaAssetId:long}")]
    public sealed class ReadAudiobookV1 : UserService<MediaAssetParametersV1>
    {
        private readonly StorageAccess _storage;

        internal ReadAudiobookV1(StorageAccess storage)
        {
            _storage = storage;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<AudiobookDetailV1>()];
        protected override ModuleRequirement GetInstanceModules(MediaAssetParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MediaAssetParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = AudiobookReadLogic.Statement(new AudiobookQueryData(Auth.ProfileId!.Value, mediaAssetId: Parameters.MediaAssetId), """asset."Id" = @MediaAssetId""", """asset."Id" """);
            var row = await Context.ReadSql.ReadOptionalAsync<AudiobookRowData>(sql, CancellationToken) ?? throw new KeyNotFoundException("The audiobook was not found.");
            sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    ARRAY(
                        SELECT
                            person."Name"::text
                        FROM
                            "WorkPeople" AS credit
                            JOIN "People" AS person ON person."Id" = credit."PersonId"
                        WHERE
                            credit."WorkId" = work."Id" AND credit."WorkUnitId" IS NULL AND credit."WorkEditionId" IS NULL AND credit."PersonRoleId" = 7
                        ORDER BY
                            credit."Position"
                    ) AS "Authors",
                    franchise."Name" AS "SeriesName",
                    work."FranchisePosition" AS "SeriesPosition"
                FROM
                    "Works" AS work
                    LEFT JOIN "Franchises" AS franchise ON franchise."Id" = work."FranchiseId"
                WHERE
                    work."Id" = @WorkId;
                """;
            sql.Parameters.Add(new AudiobookQueryData(Auth.ProfileId!.Value, workId: row.WorkId));
            var book = await Context.ReadSql.ReadRequiredAsync<AudiobookBookRowData>(sql, CancellationToken);

            var (parts, chapters) = (await Context.ReadContentsAsync([row.MediaAssetId], CancellationToken))[row.MediaAssetId];
            var audiobook = (await Context.ReadAudiobooksAsync([row], _storage, CancellationToken))[0];
            var (index, position) = new AudiobookTimeline([.. parts.Select(part => part.DurationMs)]).Resume(row.PositionMs, row.IsCompleted);
            return new AudiobookDetailV1(audiobook, new AudiobookBookV1(row.WorkId, row.BookTitle, book.Authors, book.SeriesName, book.SeriesPosition), parts, chapters,
                new AudiobookResumeV1(parts[index].Number, position));
        }
    }

    // The picture inside the first part, else the one beside the parts, kept in the cover cache; with neither the book's poster.
    [ServiceEndpoint("GET", "/api/v1/audiobooks/{mediaAssetId:long}/cover")]
    public sealed class ReadAudiobookCoverV1 : UserService<AudiobookCoverParametersV1>
    {
        private readonly CoverStore _covers;
        private readonly StorageAccess _storage;
        private readonly IHttpContextAccessor _http;

        internal ReadAudiobookCoverV1(CoverStore covers, StorageAccess storage, IHttpContextAccessor http)
        {
            _covers = covers;
            _storage = storage;
            _http = http;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<WorkCoverFileV1>()];
        protected override ModuleRequirement GetInstanceModules(AudiobookCoverParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(AudiobookCoverParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            if (Parameters.W is { } wanted && !CoverPaths.ExternalWidths.Contains(wanted))
            {
                throw new KeyNotFoundException("The cover was not found.");
            }

            var profileId = Auth.ProfileId!.Value;
            var sql = AudiobookReadLogic.Statement(new AudiobookQueryData(profileId, mediaAssetId: Parameters.MediaAssetId), """asset."Id" = @MediaAssetId""", """asset."Id" """);
            var row = await Context.ReadSql.ReadOptionalAsync<AudiobookRowData>(sql, CancellationToken) ?? throw new KeyNotFoundException("The audiobook was not found.");

            sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    (SELECT fact."Value" FROM "WorkMetadataFacts" AS fact WHERE fact."WorkId" = work."Id" AND fact."FactKey" = 'Poster' ORDER BY fact."IsManual" DESC LIMIT 1) AS "PosterUrl",
                    cover."ContentType",
                    cover."Version"
                FROM
                    "Works" AS work
                    LEFT JOIN "WorkCovers" AS cover ON cover."WorkId" = work."Id" AND cover."CoverKindId" = 1 AND cover."WorkUnitId" IS NULL AND cover."StoredAt" IS NOT NULL
                WHERE
                    work."Id" = @WorkId;
                """;
            sql.Parameters.Add(new AudiobookQueryData(profileId, workId: row.WorkId));
            var poster = await Context.ReadSql.ReadRequiredAsync<AudiobookPosterRowData>(sql, CancellationToken);
            var mount = await Context.ReadStorageMountAsync(row.StorageMountId, CancellationToken);
            var settings = await Context.ReadCoverCacheSettingsAsync(CancellationToken);
            // The storage and the image server are asked after the read gives its connection back.
            await Context.EndReadAsync(CancellationToken);

            var accepts = CoverPaths.Accepts(_http.HttpContext?.Request.Headers.Accept.ToString());
            var keeps = settings.MaximumMegabytes > 0;
            var key = AudiobookReadLogic.CoverKey(row);
            var path = StoragePath.Combine(row.RootRelativePath, row.FirstRelativePath);
            ExternalCoverFile? found = null;
            var isCurrent = false;
            try
            {
                // The picture inside the first part; only a file without one is asked for a picture beside it.
                found = await _covers.ReadCachedAsync(key, token => ReadPictureAsync(mount, path, token), Parameters.W, accepts, settings.FormatId, keeps, CancellationToken);
                isCurrent = Parameters.V?.Split('-')[0] == key[..12];
                if (found is null)
                {
                    var files = _storage.Open(mount);
                    var pictures = await BesidePictures.FindAsync(files, row.RootRelativePath, row.FirstRelativePath, CancellationToken);
                    if (pictures.Count > 0)
                    {
                        found = await _covers.ReadCachedAsync(AudiobookReadLogic.BesideCoverKey(row, pictures), token => BesidePictures.ReadAsync(files, pictures, token), Parameters.W,
                            accepts, settings.FormatId, keeps, CancellationToken);
                        isCurrent = Parameters.V == AudiobookReadLogic.CoverVersion(row, pictures);
                    }
                }
            }
            catch (Exception exception) when (exception is NasMountException or ServiceUnavailableException or IOException)
            {
                // Storage out of reach says nothing about the file: it is asked again.
            }

            if (found is not null)
            {
                return Answer(found.Path, found.Bytes, found.ContentType, found.ETag, found.LastModified, isCurrent);
            }

            // The poster can change while the file does not, so the browser asks again each time.
            if (poster is { ContentType: { } contentType, Version: { } version } && !CoverClient.IsProviderAddress(poster.PosterUrl ?? ""))
            {
                var width = Parameters.W is { } size ? CoverPaths.Widths(CoverKind.Poster).FirstOrDefault(item => item >= size, CoverPaths.Widths(CoverKind.Poster)[^1]) : (int?)null;
                if (await _covers.FindAsync(row.WorkId, CoverKind.Poster, null, width, contentType, accepts, CancellationToken) is { } kept)
                {
                    var tag = "\"" + version + (width?.ToString(CultureInfo.InvariantCulture) ?? "o") + CoverPaths.ETagSuffix(kept.ContentType) + "\"";
                    return Answer(kept.Path, kept.Bytes, kept.ContentType, tag, kept.LastModified, false);
                }
            }

            if (poster.PosterUrl is { } url && CoverClient.IsProviderAddress(url))
            {
                var external = await _covers.ReadExternalAsync(url, Parameters.W, accepts, settings.FormatId, keeps, CancellationToken);
                return Answer(external.Path, external.Bytes, external.ContentType, external.ETag, external.LastModified, false);
            }

            throw new KeyNotFoundException("The cover was not found.");
        }

        private static WorkCoverFileV1 Answer(string? path, byte[]? bytes, string contentType, string tag, DateTimeOffset modified, bool isVersioned) =>
            new(path is null ? new MemoryStream(bytes!) : File.OpenRead(path), contentType, tag, modified, isVersioned);

        // No picture, and an unreadable file, are both "none"; storage out of reach throws.
        private async Task<(byte[] Bytes, string ContentType)?> ReadPictureAsync(Data.Logic.Storage.StorageMountData mount, string path, CancellationToken ct)
        {
            try
            {
                await using var file = await _storage.Open(mount).OpenReadAsync(path, ct);
                // The picture and the other tags around it: TagLib never gets more of the file than this.
                await using var limited = new ReadBudgetStream(file, CoverClient.MaximumBytes + 4 * 1024 * 1024);
                return await Task.Run(() => AudioTagReader.ReadCover(StoragePath.Name(path), limited), ct);
            }
            catch (Exception exception) when (exception is not (OperationCanceledException or NasMountException or ServiceUnavailableException))
            {
                return null;
            }
        }
    }

    // Reads of a seekable stream up to this many bytes in all, then it fails.
    internal sealed class ReadBudgetStream(Stream inner, long budget) : Stream
    {
        private long _left = budget;

        public override bool CanRead => true;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (count > _left)
            {
                throw new IOException("The file holds more than may be read.");
            }

            var read = inner.Read(buffer, offset, count);
            _left -= read;
            return read;
        }
    }

    // The started audiobooks, latest first; a completed one comes back when it got a new part.
    [ServiceEndpoint("GET", "/api/v1/listening/continue")]
    public sealed class ReadListeningContinueV1 : UserService<ReadListeningContinueParametersV1>
    {
        private readonly StorageAccess _storage;

        internal ReadListeningContinueV1(StorageAccess storage)
        {
            _storage = storage;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<ListeningContinueItemV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadListeningContinueParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(ReadListeningContinueParametersV1 parameters, Type resultType) => new("profile.media.read");
        protected override PageRequest GetPageRequest(ReadListeningContinueParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            // One row per place: where two assets share it, the first one answers.
            var sql = AudiobookReadLogic.Statement(new AudiobookQueryData(Auth.ProfileId!.Value),
                $"""
                NOT visible."IsHidden"
                AND place."PositionMs" > 0
                AND (NOT place."IsCompleted" OR parts."KnownMs" > place."PositionMs" + {AudiobookTimeline.MarginMs})
                AND (place."ContinueHiddenAt" IS NULL OR place."UpdatedAt" > place."ContinueHiddenAt")
                AND NOT EXISTS (
                    SELECT
                        1
                    FROM
                        "MediaAssets" AS other
                        JOIN "WorkVersions" AS otherVersion ON otherVersion."Id" = other."WorkVersionId"
                    WHERE
                        other."WorkId" = asset."WorkId"
                        AND otherVersion."WorkEditionId" = version."WorkEditionId"
                        AND other."WorkUnitId" IS NOT DISTINCT FROM asset."WorkUnitId"
                        AND other."MediaAssetTypeId" = 2
                        AND other."Id" < asset."Id"
                        AND EXISTS (SELECT 1 FROM "StoredFiles" AS file WHERE file."MediaAssetId" = other."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle")
                )
                """,
                """
                place."UpdatedAt" DESC,
                place."Id" DESC
                LIMIT @PageSize
                OFFSET @Offset
                """);
            sql.Page = Page;
            var rows = (await Context.ReadSql.ReadPageAsync<AudiobookRowData>(sql, CancellationToken)).Items;
            var contents = await Context.ReadContentsAsync([.. rows.Select(row => row.MediaAssetId)], CancellationToken);
            var versions = await Context.ReadCoverVersionsAsync(rows, _storage, CancellationToken);
            return new PageResult<ListeningContinueItemV1>([.. rows.Select(row =>
            {
                // A border belongs to the next chapter.
                var chapters = contents[row.MediaAssetId].Chapters;
                var chapter = chapters.LastOrDefault(item => item.StartMs <= row.PositionMs) ?? chapters[0];
                return new ListeningContinueItemV1(row.MediaAssetId, row.WorkId, row.BookTitle, row.VolumeNumber, row.EditionName, chapter.Number, chapter.Title, row.PositionMs!.Value,
                    AudiobookReadLogic.TotalMs(row), row.UpdatedAt!.Value, AudiobookReadLogic.CoverUrl(row, versions[row.MediaAssetId]));
            })], Page);
        }
    }

    [ServiceEndpoint("DELETE", "/api/v1/listening/continue/{mediaAssetId:long}")]
    public sealed class HideListeningContinueV1 : UserService<MediaAssetParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(MediaAssetParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MediaAssetParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnDelete()
        {
            var parts = await Context.Sql.ReadListAsync<AudiobookPlaceRowData>(AudiobookPlaceLogic.PartsStatement(new PlaybackSourceParameters(Parameters.MediaAssetId, Auth.ProfileId!.Value)), CancellationToken);
            if (parts.Count == 0)
            {
                throw new KeyNotFoundException("The audiobook was not found.");
            }

            await Context.HideListeningAsync(Auth.ProfileId!.Value, parts[0], CancellationToken);
            return new UpdateResult(true);
        }
    }

    // Marks an audiobook heard, or starts it over.
    [ServiceEndpoint("PUT", "/api/v1/audiobooks/{mediaAssetId:long}/progress")]
    public sealed class UpdateAudiobookProgressV1 : UserService<MediaAssetParametersV1, UpdateAudiobookProgressDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(MediaAssetParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MediaAssetParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            var parts = await Context.Sql.ReadListAsync<AudiobookPlaceRowData>(AudiobookPlaceLogic.PartsStatement(new PlaybackSourceParameters(Parameters.MediaAssetId, Auth.ProfileId!.Value)), CancellationToken);
            if (parts.Count == 0)
            {
                throw new KeyNotFoundException("The audiobook was not found.");
            }

            await Context.SetListeningCompletedAsync(Auth.ProfileId!.Value, parts, Data.IsCompleted, CancellationToken);
            return new UpdateResult(true);
        }
    }
}
