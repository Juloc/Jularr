using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.Public.Localization.V1;
using Jularr.Backend.Data.User.Discover.V1;
using Jularr.Backend.Data.User.Home.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Localization.V1;
using Jularr.Backend.Service.User.Discover.V1;
using Jularr.Backend.Service.User.Localization.V1;

namespace Jularr.Backend.Service.User.Home.V1
{
    /// <summary>
    /// The TV's home page: which rows, in which order, with their titles in the profile's language. The TV loads each row's titles itself
    /// and skips kinds it does not know, so the rows change with a server release, with no app update.
    /// </summary>
    [ServiceEndpoint("GET", "/api/v1/tv/home")]
    public sealed class ReadTvHomeV1 : UserService<TvHomeParametersV1>
    {
        // The Discover rows of the TV's home, in this order, like the web's watch mode with anime added. A row whose type or list this server
        // lacks is left out. Change the TV's rows here.
        private static readonly (string Scope, DiscoverFeedType Feed)[] DiscoverRows =
        [
            ("movies", DiscoverFeedType.Trending), ("series", DiscoverFeedType.Trending), ("anime", DiscoverFeedType.Season),
            ("movies", DiscoverFeedType.New), ("series", DiscoverFeedType.New), ("anime", DiscoverFeedType.Trending),
            ("movies", DiscoverFeedType.Upcoming), ("series", DiscoverFeedType.Upcoming), ("movies", DiscoverFeedType.Top), ("series", DiscoverFeedType.Top)
        ];

        private readonly UiLocalizationCache _cache;

        internal ReadTvHomeV1(UiLocalizationCache cache)
        {
            _cache = cache;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<TvHomeRowV1>>()];
        protected override ModuleRequirement GetInstanceModules(TvHomeParametersV1 parameters) => ModuleRequirement.All("Library");
        protected override ServicePermission GetPermission(TvHomeParametersV1 parameters, Type resultType) => new("profile.media.read");

        protected override async Task<IServiceOutput> OnRead()
        {
            var profileId = Auth.ProfileId!.Value;
            var texts = await ReadCurrentUiTextsV1.ReadForProfileAsync(Context, _cache, profileId, CancellationToken);

            // The profile's own order and hidden shelves, as the web's home has them.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    type."Id" AS "HomeShelfTypeId",
                    coalesce(shelf."IsHidden", FALSE) AS "IsHidden"
                FROM
                    "HomeShelfTypes" AS type
                    LEFT JOIN "ProfileHomeShelves" AS shelf ON shelf."HomeShelfTypeId" = type."Id" AND shelf."ProfileId" = @ProfileId
                ORDER BY
                    shelf."Position" NULLS LAST,
                    type."Id";
                """;
            sql.Parameters.Add(new ProfileParameters(profileId));
            var layout = await Context.ReadSql.ReadListAsync<HomeShelfV1>(sql, CancellationToken);
            var scopes = await DiscoverQueries.ReadScopesAsync(Context, profileId, CancellationToken);

            var rows = new List<TvHomeRowV1>();
            foreach (var shelf in layout.Where(shelf => !shelf.IsHidden))
            {
                switch (shelf.HomeShelfTypeId)
                {
                    case HomeShelfType.ContinueWatching:
                        rows.Add(new TvHomeRowV1("continue", texts["discover.continueWatching"]));
                        break;
                    case HomeShelfType.RecentlyAdded:
                        rows.Add(new TvHomeRowV1("recent", texts["discover.recentlyAdded"]));
                        break;
                    case HomeShelfType.Recommendations:
                        rows.AddRange(DiscoverRows
                            .Select(row => (row.Feed, Scope: scopes.FirstOrDefault(scope => scope.Slug == row.Scope)))
                            .Where(row => row.Scope is not null && row.Scope.Feeds.Contains(row.Feed))
                            .Select(row => new TvHomeRowV1("discover", Title(texts, row.Scope!, row.Feed), row.Scope!.Slug, row.Feed)));
                        break;
                }
            }

            rows.Add(new TvHomeRowV1("series", texts["tv.home_row_series"]));
            rows.Add(new TvHomeRowV1("movies", texts["tv.home_row_movies"]));
            return new BaseDataList<TvHomeRowV1>(rows);
        }

        // The same heading the web's home gives a row of several types: the list's name, then the type.
        private static string Title(ReadUiTextsResultV1 texts, DiscoverScopeV1 scope, DiscoverFeedType feed)
        {
            var own = "discover.feed." + scope.Slug + "." + feed;
            var name = texts.Texts.ContainsKey(own) ? texts[own] : texts["discover.feed." + feed];
            return name + " · " + texts["discover.type." + scope.Slug];
        }
    }

    /// <summary>The lowest TV app version this server works with. Raise it when the server sends something older apps cannot show.</summary>
    [ServiceEndpoint("GET", "/api/v1/tv/app")]
    public sealed class ReadTvAppV1 : UserService<TvAppParametersV1>
    {
        public const string MinimumVersion = "0.3.0";

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<TvAppV1>()];
        protected override ModuleRequirement GetInstanceModules(TvAppParametersV1 parameters) => ModuleRequirement.None;
        protected override ServicePermission GetPermission(TvAppParametersV1 parameters, Type resultType) => new("instance.capabilities.read");

        protected override Task<IServiceOutput> OnRead() => Task.FromResult<IServiceOutput>(new TvAppV1(MinimumVersion));
    }
}
