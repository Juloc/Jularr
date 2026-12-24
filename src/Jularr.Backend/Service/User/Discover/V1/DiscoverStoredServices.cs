using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Discover.V1
{
    // One filtered, sorted page of the titles Discover holds (kept lists and whole catalogs), with everything their cards show. It never asks a provider.
    [ServiceEndpoint("POST", "/api/v1/discover/stored")]
    public sealed class ReadDiscoverStoredV1 : UserService<DiscoverParametersV1, ReadDiscoverStoredDataV1>
    {
        private readonly TimeProvider _time;

        internal ReadDiscoverStoredV1(TimeProvider time)
        {
            _time = time;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PageResult<DiscoverStoredItemV1>>()];
        protected override ModuleRequirement GetInstanceModules(DiscoverParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(DiscoverParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnExecute()
        {
            return await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                var scopes = (await DiscoverQueries.ReadScopesAsync(ctx, Auth.ProfileId!.Value, ct)).Where(scope => Data.ScopeSlugs.Length == 0 || Data.ScopeSlugs.Contains(scope.Slug)).ToArray();
                return await ctx.ReadStoredDiscoverAsync(scopes, Data, Auth.ProfileId!.Value, DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime), ct);
            }, CancellationToken, mode: SqlAccessMode.ReadOnly);
        }
    }

    // The genres the stored titles of the scopes can be narrowed by.
    [ServiceEndpoint("POST", "/api/v1/discover/stored/options")]
    public sealed class ReadDiscoverStoredOptionsV1 : UserService<DiscoverParametersV1, ReadDiscoverStoredOptionsDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<DiscoverStoredOptionsV1>()];
        protected override ModuleRequirement GetInstanceModules(DiscoverParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(DiscoverParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnExecute()
        {
            return await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                var scopes = (await DiscoverQueries.ReadScopesAsync(ctx, Auth.ProfileId!.Value, ct)).Where(scope => Data.ScopeSlugs.Length == 0 || Data.ScopeSlugs.Contains(scope.Slug)).ToArray();
                return new DiscoverStoredOptionsV1(await ctx.ReadStoredDiscoverGenresAsync(scopes, ct));
            }, CancellationToken, mode: SqlAccessMode.ReadOnly);
        }
    }
}
