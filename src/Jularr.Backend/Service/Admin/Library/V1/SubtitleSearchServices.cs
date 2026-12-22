using System.Globalization;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.Admin.Library.V1
{
    [ServiceEndpoint("GET", "/api/v1/admin/library/files/{storedFileId:long}/subtitles")]
    public sealed class ReadSubtitleFileV1 : AdminService<StoredFileParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<SubtitleFileV1>()];
        protected override ModuleRequirement GetInstanceModules(StoredFileParametersV1 parameters) => ModuleRequirement.All("Library", "Subtitles");
        protected override ServicePermission GetPermission(StoredFileParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<IServiceOutput> OnRead()
        {
            var source = await SubtitleFiles.ReadSourceAsync(Context, new SubtitleSourceParameters(Parameters.StoredFileId), CancellationToken)
                ?? throw new KeyNotFoundException("The video has no subtitle source.");
            return new SubtitleFileV1(source.Id, source.RelativePath, [.. SubtitleFiles.Present(source).Order(StringComparer.Ordinal)], await SubtitleFiles.ReadLanguagesAsync(Context, CancellationToken));
        }
    }

    [ServiceEndpoint("POST", "/api/v1/admin/library/files/{storedFileId:long}/subtitles/search")]
    public sealed class SearchSubtitlesV1 : AdminService<StoredFileParametersV1, SearchSubtitlesDataV1>
    {
        private readonly SubtitleHandSearch _search;

        internal SearchSubtitlesV1(SubtitleHandSearch search)
        {
            _search = search;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<SubtitleOfferV1>>()];
        protected override ModuleRequirement GetInstanceModules(StoredFileParametersV1 parameters) => ModuleRequirement.All("Library", "Subtitles");
        protected override ServicePermission GetPermission(StoredFileParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var found = await _search.SearchAsync(Context, Parameters.StoredFileId, Data.Language, CacheKey(Parameters.StoredFileId), CancellationToken);
            return new BaseDataList<SubtitleOfferV1>([.. found.Select(item => new SubtitleOfferV1(item.Id, item.ProviderName, item.Language,
                item.Offer.ReleaseName, item.Offer.IsHearingImpaired, item.Offer.Downloads))]);
        }

        internal static string CacheKey(long storedFileId) => "subtitles.offers." + storedFileId.ToString(CultureInfo.InvariantCulture);
    }

    [ServiceEndpoint("POST", "/api/v1/admin/library/files/{storedFileId:long}/subtitles")]
    public sealed class DownloadSubtitleV1 : AdminService<StoredFileParametersV1, DownloadSubtitleDataV1>
    {
        private readonly SubtitleHandSearch _search;

        internal DownloadSubtitleV1(SubtitleHandSearch search)
        {
            _search = search;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(StoredFileParametersV1 parameters) => ModuleRequirement.All("Library", "Subtitles");
        protected override ServicePermission GetPermission(StoredFileParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var chosen = _search.Find(SearchSubtitlesV1.CacheKey(Parameters.StoredFileId), Data.OfferId);
            var saved = await _search.DownloadAsync(Context, Parameters.StoredFileId, chosen, Auth.AccountId, CancellationToken);
            return new UpdateResult(saved.IsNew);
        }
    }
}
