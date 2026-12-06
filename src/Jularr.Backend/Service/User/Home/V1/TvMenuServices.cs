using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Instance;
using Jularr.Backend.Data.User.Home.V1;
using Jularr.Backend.Logic.Instance;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Home.V1
{
    /// <summary>
    /// The TV's side menu: which entries, in which order. An entry whose module is off or whose permission the profile lacks is left out,
    /// so the menu changes with the server's switches and with a server release, with no app update.
    /// </summary>
    [ServiceEndpoint("GET", "/api/v1/tv/menu")]
    public sealed class ReadTvMenuV1 : UserService<TvMenuParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<TvMenuEntryV1>>()];
        protected override ModuleRequirement GetInstanceModules(TvMenuParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(TvMenuParametersV1 parameters, Type resultType) => new("instance.capabilities.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var modules = await Context.ReadModuleStatesAsync(new InstanceModuleParameters(["Library"]), CancellationToken);
            var permissions = ServiceGate.GetPermissions(Auth.AccountId, Auth.ProfileId, Auth.ProfileOwnerAccountId, Auth.AccountRoleTypeId, Auth.IsDevice);
            var library = modules.Any(module => module.Key == "Library" && module.IsEnabled) && permissions.Contains("profile.media.read");

            // The same rules the search, watchlist and profile pages' own routes check. Change the TV's menu here.
            var entries = new List<TvMenuEntryV1>();
            if (library)
                entries.Add(new TvMenuEntryV1("search", "main"));
            entries.Add(new TvMenuEntryV1("home", "main"));
            if (library)
                entries.Add(new TvMenuEntryV1("watchlist", "main"));
            if (permissions.Contains("session.profile.read"))
                entries.Add(new TvMenuEntryV1("profiles", "footer"));
            entries.Add(new TvMenuEntryV1("settings", "footer"));
            return new BaseDataList<TvMenuEntryV1>(entries);
        }
    }
}
