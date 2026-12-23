using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Enums.Sql;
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

    // Takes what rows showed, at most 200 of them. A row that cannot be taken is named and the others still are.
    [ServiceEndpoint("POST", "/api/v1/admin/library/unidentified/accept")]
    public sealed class AcceptUnidentifiedV1 : AdminService<AcceptUnidentifiedParametersV1, AcceptUnidentifiedDataV1>
    {
        private const int MaximumRows = 200;

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<AcceptUnidentifiedResultV1>()];
        protected override ModuleRequirement GetInstanceModules(AcceptUnidentifiedParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(AcceptUnidentifiedParametersV1 parameters, Type resultType) => new("media.manual.update");

        protected override async Task<IServiceOutput> OnExecute()
        {
            if (Data.Rows.Count is 0 or > MaximumRows)
            {
                throw new DataValidationException(nameof(AcceptUnidentifiedDataV1.Rows), "out_of_range");
            }

            // The rows are judged again, so that only what a row can show is taken: no other work, nothing of another library.
            var asked = Data.Rows.SelectMany(row => row.StoredFileIds).ToHashSet();
            var current = await Context.ExecuteBatchAsync((ctx, ct) => ctx.ReadUnidentifiedAsync(null, group => group.Files.Any(file => asked.Contains(file.Id)), ct), CancellationToken,
                mode: SqlAccessMode.ReadOnly);
            var accepted = 0;
            var failed = new List<UnidentifiedFailureV1>();
            foreach (var wanted in Data.Rows)
            {
                var found = current.FirstOrDefault(item => item.Row.StoredFileIds.Count == wanted.StoredFileIds.Length && !item.Row.StoredFileIds.Except(wanted.StoredFileIds).Any());
                if (found.Row is null)
                {
                    failed.Add(new UnidentifiedFailureV1(wanted.StoredFileIds, wanted.WorkId, "row_changed"));
                    continue;
                }

                if (found.Row.Suggestion?.WorkId != wanted.WorkId && found.Row.Alternatives.All(work => work.WorkId != wanted.WorkId))
                {
                    failed.Add(new UnidentifiedFailureV1(wanted.StoredFileIds, wanted.WorkId, "unknown_reference"));
                    continue;
                }

                try
                {
                    await Context.ExecuteBatchAsync(async (ctx, ct) =>
                    {
                        await ctx.AcceptUnidentifiedAsync(found.Group, wanted.WorkId, Auth.AccountId, ct);
                        return true;
                    }, CancellationToken);
                    accepted++;
                }
                catch (DataValidationException exception)
                {
                    failed.Add(new UnidentifiedFailureV1(wanted.StoredFileIds, wanted.WorkId, exception.Code));
                }
                catch (KeyNotFoundException)
                {
                    failed.Add(new UnidentifiedFailureV1(wanted.StoredFileIds, wanted.WorkId, "unknown_reference"));
                }
            }

            if (accepted > 0)
            {
                await Context.ExecuteBatchAsync((ctx, ct) => ctx.RequestLibraryRenamePlanAsync(ct), CancellationToken);
            }

            return new AcceptUnidentifiedResultV1(accepted, failed);
        }
    }
}
