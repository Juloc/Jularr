using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.Admin.Library.V1
{
    // The audio files no work has yet, as the administrator works through them: folder by folder, with what they may be.
    [ServiceEndpoint("GET", "/api/v1/admin/library/unidentified")]
    public sealed class ReadUnidentifiedV1 : AdminService<ReadUnidentifiedParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<UnidentifiedRowV1>>()];
        protected override ModuleRequirement GetInstanceModules(ReadUnidentifiedParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(ReadUnidentifiedParametersV1 parameters, Type resultType) => new("media.manual.update");
        protected override PageRequest GetPageRequest(ReadUnidentifiedParametersV1 parameters) => new(parameters.Page, parameters.PageSize);

        protected override async Task<IServiceOutput> OnRead()
        {
            var rows = (await Context.ReadUnidentifiedAsync(Parameters.Kind, null, CancellationToken)).Select(item => item.Row)
                .Where(row => Parameters.Level is null || row.Level == Parameters.Level);
            return new PageResult<UnidentifiedRowV1>([.. rows.Skip((Page.Page - 1) * Page.PageSize).Take(Page.PageSize)], Page);
        }
    }
}
