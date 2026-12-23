using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.Admin.Library.V1
{
    // Every recording of a book as one row, the parts in a row and the numbers that are missing between them.
    [ServiceEndpoint("GET", "/api/v1/admin/works/{workId:long}/audiobooks")]
    public sealed class ReadAdminWorkAudiobooksV1 : AdminService<WorkParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<AdminAudiobookV1>>()];
        protected override ModuleRequirement GetInstanceModules(WorkParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(WorkParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<IServiceOutput> OnRead()
        {
            var sql = new SqlStatement();
            sql.Statement = """SELECT work."Id" FROM "Works" AS work WHERE work."Id" = @WorkId AND work."MediaTypeId" = 3;""";
            sql.Parameters.Add(Parameters);
            _ = await Context.ReadSql.ReadOptionalAsync<AudiobookWorkRowData>(sql, CancellationToken) ?? throw new KeyNotFoundException("The book was not found.");
            return new BaseDataList<AdminAudiobookV1>((await Context.ReadWorkRecordingsAsync(Parameters.WorkId, CancellationToken)).Select(Row));
        }

        private static AdminAudiobookV1 Row(AudiobookRecording recording)
        {
            var asset = recording.Asset;
            var parts = recording.Files.Select((file, index) => (File: file, Number: file.PartNumber ?? index + 1)).ToArray();
            var present = parts.Where(part => !part.File.IsMissing).ToArray();
            // A number is missing only when the numbers the files have prove it.
            var missing = parts.Length == 0 ? [] : Enumerable.Range(1, parts.Max(part => part.Number)).Except(present.Select(part => part.Number)).ToArray();
            var duration = present.Length == 0 || present.Any(part => part.File.DurationMs is null) ? null : (long?)present.Sum(part => part.File.DurationMs!.Value);
            return new AdminAudiobookV1(asset.MediaAssetId, asset.EditionFormatId, [.. recording.Narrators.Select(narrator => new AdminAudiobookNarratorV1(narrator.Name, narrator.Credit))],
                asset.LanguageCode, asset.VolumeNumber, duration, present.Sum(part => part.File.SizeBytes), present.Select(part => part.File.QualityKey).FirstOrDefault(key => key is not null),
                [.. present.Select(part => new AdminAudiobookPartV1(part.Number, part.File.PartTitle, part.File.DurationMs, part.File.StoredFileId))], missing);
        }
    }

    // Book, volume, kind, narrators and language for all parts at once. What is set here stays through scans; listening places move along.
    [ServiceEndpoint("PUT", "/api/v1/admin/audiobooks/{mediaAssetId:long}")]
    public sealed class UpdateAdminAudiobookV1 : AdminService<MediaAssetParametersV1, UpdateAdminAudiobookDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<AssignLibraryFileResultV1>()];
        protected override ModuleRequirement GetInstanceModules(MediaAssetParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(MediaAssetParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            var recording = await Context.ReadRecordingAsync(Parameters.MediaAssetId, CancellationToken) ?? throw new KeyNotFoundException("The audiobook was not found.");
            var assetId = await Context.CorrectAudiobookAsync(recording, Data.WorkId, Data.VolumeNumber, Data.Kind, Data.LanguageCode,
                [.. Data.Narrators.Select(narrator => new AudiobookNarratorData(narrator.Name, narrator.Figure))], CancellationToken);
            await Context.RequestLibraryRenamePlanAsync(CancellationToken);
            return new AssignLibraryFileResultV1(assetId);
        }
    }
}
